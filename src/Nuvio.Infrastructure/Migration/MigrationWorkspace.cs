using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using Nuvio.Application.Migration;
using Nuvio.Domain.Migration;
using Nuvio.Domain.Settings;
using Nuvio.Infrastructure.Library;
using Nuvio.Infrastructure.Playback;
using Nuvio.Infrastructure.Settings;

namespace Nuvio.Infrastructure.Migration;

public sealed partial class MigrationWorkspace(
    Func<byte[], byte[]> protect, Func<byte[], byte[]> unprotect,
    Action<SafeFileHandle>? verifyInput = null) : IMigrationWorkspace, ISessionCopyStorage
{
    private const int StoreLimit = 16 * 1024 * 1024;
    // Keep the existing peak input budget even when more optional files are present.
    private const int TotalLimit = 3 * StoreLimit;
    private const string Format = "nuvio-kotlin-copy-v1";
    private const string BackupName = "original.bin";
    private sealed record Backup(string Format, LegacyCopy Copy);
    private static readonly JsonSerializerOptions Json = new()
    {
        RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true, AllowDuplicateProperties = false
    };

    public async Task<LegacyCopy> ReadCopyAsync(string source, int slot, CancellationToken ct)
    {
        var directory = ExistingDirectory(source);
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var remaining = TotalLimit;
        foreach (var name in KotlinProfileCodec.Names)
        {
            var path = Path.Combine(directory, name);
            try
            {
                files[name] = await ReadAsync(path, Math.Min(remaining, StoreLimit), ct).ConfigureAwait(false);
                remaining -= files[name].Length;
            }
            catch (FileNotFoundException) { }
        }
        return Check(new LegacyCopy(slot, files));
    }

    public async Task<LegacyCopy> ReadBackupAsync(string workspace, CancellationToken ct)
    {
        var path = Path.Combine(ExistingDirectory(workspace), BackupName);
        var encrypted = await ReadAsync(path, 5 * StoreLimit, ct).ConfigureAwait(false);
        var plain = unprotect(encrypted);
        try
        {
            var backup = JsonSerializer.Deserialize<Backup>(plain, Json);
            if (backup?.Format != Format) throw new MigrationException("Unsupported backup format.");
            return Check(backup.Copy);
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    private static LegacyCopy Check(LegacyCopy copy)
    {
        if (copy.Slot is < 1 or > 6 || copy.Files.Count == 0 ||
            copy.Files.Any(pair => !KotlinProfileCodec.Names.Contains(pair.Key, StringComparer.Ordinal) ||
                pair.Value == null || pair.Value.Length > StoreLimit) ||
            copy.Files.Values.Sum(bytes => bytes.Length) > TotalLimit)
            throw new MigrationException("Choose a supported store copy and a profile slot from 1 to 6.");
        return copy;
    }

    public Task CreateAsync(string source, string workspace, LegacyCopy backup, GuestProfile guest, CancellationToken ct) =>
        PublishAsync(source, workspace, async stage =>
        {
            var plain = JsonSerializer.SerializeToUtf8Bytes(new Backup(Format, Check(backup)), Json);
            try { await File.WriteAllBytesAsync(Path.Combine(stage, BackupName), protect(plain), ct).ConfigureAwait(false); }
            finally { CryptographicOperations.ZeroMemory(plain); }

            var directory = Directory.CreateDirectory(Path.Combine(stage, "profile")).FullName;
            await new JsonProfileSettingsStore(directory)
                .WriteAsync(new ProfileSettingsState(guest.Settings), ct).ConfigureAwait(false);
            var library = new ProtectedLibraryStore(directory, protect, unprotect);
            var items = guest.Titles.ToDictionary(t => t.ContentId, StringComparer.Ordinal);
            await library.EditAsync(guest.Slot, state => state with { Items = items }, ct).ConfigureAwait(false);

            // Bulk-write the staged array once. Check it through the preview's own reader before publication.
            var path = Path.Combine(directory, FormattableString.Invariant($"playback-{guest.Slot}.json"));
            await using (var file = File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await JsonSerializer.SerializeAsync(file, guest.Progress, Json, ct).ConfigureAwait(false);
            var verified = await ReadGuestAsync(stage, guest.Slot, ct).ConfigureAwait(false);
            verified.Validate();
            if (verified.Settings != guest.Settings)
                throw new MigrationException("The guest copy did not preserve the selected preferences.");
            var recovered = await ReadBackupAsync(stage, ct).ConfigureAwait(false);
            if (recovered.Slot != guest.Slot || recovered.Files.Count != backup.Files.Count ||
                !backup.Files.All(pair => recovered.Files.TryGetValue(pair.Key, out var bytes) && bytes.SequenceEqual(pair.Value)))
                throw new MigrationException("The backup did not match the original copy.");
        }, ct);

    public async Task<GuestProfile> ReadGuestAsync(string workspace, int slot, CancellationToken ct)
    {
        var directory = ExistingDirectory(Path.Combine(ExistingDirectory(workspace), "profile"));
        CheckFile(Path.Combine(directory, "settings.json"), StoreLimit);
        CheckFile(Path.Combine(directory, FormattableString.Invariant($"saved-library-{slot}.bin")), 4 * StoreLimit);
        CheckFile(Path.Combine(directory, FormattableString.Invariant($"playback-{slot}.json")), 4 * StoreLimit);
        var settings = await new JsonProfileSettingsStore(directory).ReadAsync(ct).ConfigureAwait(false);
        var library = await new ProtectedLibraryStore(directory, protect, unprotect).ReadAsync(slot, ct).ConfigureAwait(false);
        if (settings == null || !settings.IsValid() || settings.Pending != PreferenceFields.None ||
            settings.NextUp.Pending.Count != 0 || library.Pending.Count != 0 || library.Cursor != null)
            throw new MigrationException("Use an offline guest copy without account sync data.");
        var progress = await new JsonPlaybackProgressStore(directory).ReadAsync(slot, ct).ConfigureAwait(false);
        return new GuestProfile(slot, settings.Value, library.Items.Values.ToArray(), progress);
    }

    public Task RestoreAsync(string workspace, string destination, LegacyCopy copy, CancellationToken ct) =>
        PublishAsync(workspace, destination, async stage =>
        {
            foreach (var (name, bytes) in Check(copy).Files)
                await File.WriteAllBytesAsync(Path.Combine(stage, name), bytes, ct).ConfigureAwait(false);
        }, ct);

    private async Task<byte[]> ReadAsync(string path, int limit, CancellationToken ct)
    {
        CheckFile(path, limit);
        await using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        verifyInput?.Invoke(file.SafeFileHandle);
        if (file.Length > limit) throw new MigrationException("Copied data exceeds the size limit.");
        var bytes = new byte[file.Length];
        await file.ReadExactlyAsync(bytes, ct).ConfigureAwait(false);
        return bytes;
    }

    private static void CheckFile(string path, int limit)
    {
        if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0 ||
            new FileInfo(path).Length > limit) throw new MigrationException("Expected a regular file within the size limit.");
    }

    private static string ExistingDirectory(string path)
    {
        var root = new DirectoryInfo(Path.GetFullPath(path));
        if (root.FullName.StartsWith(@"\\", StringComparison.Ordinal) ||
            new DriveInfo(root.Root.FullName).DriveType is not (DriveType.Fixed or DriveType.Removable))
            throw new MigrationException("Use an existing local directory.");
        var ancestors = new Stack<DirectoryInfo>();
        for (var dir = root; dir != null; dir = dir.Parent)
            ancestors.Push(dir);
        foreach (var dir in ancestors)
            if (!dir.Exists || dir.Attributes.HasFlag(FileAttributes.ReparsePoint) || IsLive(dir))
                throw new MigrationException("Use an independent copy outside live storage and linked directories.");
        if (File.Exists(Path.Combine(root.FullName, "instance.lock")) || File.Exists(Path.Combine(root.FullName, "instance.ipc")))
            throw new MigrationException("Use a separate offline copy without running application files.");
        return Path.TrimEndingDirectorySeparator(root.FullName);
    }

    private static bool IsLive(DirectoryInfo dir)
    {
        var parent = dir.Parent?.FullName;
        return dir.Name.StartsWith("Nuvio", StringComparison.OrdinalIgnoreCase) &&
            (string.Equals(parent, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                StringComparison.OrdinalIgnoreCase) ||
             string.Equals(parent, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                StringComparison.OrdinalIgnoreCase));
    }

    private static async Task PublishAsync(
        string input, string output, Func<string, Task> write, CancellationToken ct)
    {
        var source = ExistingDirectory(input);
        var destination = Path.TrimEndingDirectorySeparator(Path.GetFullPath(output));
        var parent = ExistingDirectory(Path.GetDirectoryName(destination) ?? throw new MigrationException("Invalid output."));
        if (File.Exists(destination) || Directory.Exists(destination) || IsLive(new DirectoryInfo(destination)) ||
            destination.StartsWith(Path.EndsInDirectorySeparator(source) ? source : source + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase))
            throw new MigrationException("Choose a new output directory outside the input copy.");

        var stage = Path.Combine(parent, $".nuvio-copy-{Guid.NewGuid():N}");
        Directory.CreateDirectory(stage);
        try
        {
            await write(stage).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            Directory.Move(stage, destination);
        }
        finally
        {
            if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true);
        }
    }
}
