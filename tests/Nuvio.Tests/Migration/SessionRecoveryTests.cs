using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Nuvio.Application.Migration;
using Nuvio.Domain.Migration;
using Nuvio.Infrastructure.Migration;
using Nuvio.Windows.Accounts;
using Nuvio.Windows.Migration;

namespace Nuvio.Tests.Migration;

public sealed class SessionRecoveryTests : IDisposable
{
    private const string Backend = "https://fixture.invalid/v1/";
    private const string Name = "session-fd5565d8ea86bb752f5fe3c6da380b40a22fe8171f90a4f39fcdb9d49806f6ad";
    private const string Marker = "synthetic-recovery-marker";
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nuvio-offline-session-");
    private readonly MigrationWorkspace files = new(DpapiProtector.Protect, DpapiProtector.Unprotect, WindowsCopyGuard.VerifyInput);
    private readonly KotlinDataProtection protection = new();
    private string Source => root.CreateSubdirectory("input").FullName;
    private string Archive => Path.Combine(root.FullName, "archive");
    private string Destination => Path.Combine(root.FullName, "new-copy");
    private SessionRecovery Tool => new(files, protection);

    [Fact]
    public async Task ExplicitRecoveryProducesOnlyTheOriginalCiphertextWithoutTouchingGuestOrSource()
    {
        var original = protection.Protect(Encoding.UTF8.GetBytes(Marker));
        await File.WriteAllBytesAsync(Path.Combine(Source, Name), original);
        await File.WriteAllTextAsync(Path.Combine(Source, "session-" + new string('a', 64)), "other-backend");
        await File.WriteAllTextAsync(Path.Combine(Source, "nuvio_auth.properties"), "other-auth");
        const string library = "nuvio_library.properties";
        await File.WriteAllTextAsync(Path.Combine(Source, library), "library_1={}");
        var profile = new ProfileMigration(files, new KotlinProfileCodec(protection));
        var workspace = Path.Combine(root.FullName, "guest");
        await profile.ImportAsync(Source, 1, workspace);
        Assert.Equal([library], (await files.ReadBackupAsync(workspace, default)).Files.Keys);
        foreach (var copy in new[] { "returned", "rolled-back" })
        {
            var path = Path.Combine(root.FullName, copy);
            if (copy == "returned") await profile.ExportAsync(workspace, path);
            else await profile.RollbackAsync(workspace, path);
            Assert.Equal(library, Path.GetFileName(Assert.Single(Directory.GetFiles(path))));
        }

        await Tool.BackupAsync(Source, Backend, Archive);
        var archived = await File.ReadAllBytesAsync(Assert.Single(Directory.GetFiles(Archive)));
        Assert.NotEqual(original, archived);
        Assert.DoesNotContain(Marker, Encoding.UTF8.GetString(archived));
        Assert.Throws<CryptographicException>(() => protection.Unprotect(archived));
        Assert.Throws<CryptographicException>(() => DpapiProtector.Unprotect(archived));
        await Assert.ThrowsAsync<FileNotFoundException>(() => profile.InspectWorkspaceAsync(Archive));
        await Tool.RollbackAsync(Archive, Backend, Destination);
        var restored = Assert.Single(Directory.GetFiles(Destination));
        Assert.Equal(Name, Path.GetFileName(restored));
        Assert.Equal(original, await File.ReadAllBytesAsync(restored));
        Assert.Equal(original, await File.ReadAllBytesAsync(Path.Combine(Source, Name)));
    }

    [Fact]
    public async Task MissingOrCorruptSessionRequiresReauthenticationWithoutPublishingAnyCopy()
    {
        var missing = await Assert.ThrowsAsync<MigrationException>(() => Tool.BackupAsync(Source, Backend, Archive));
        Assert.Contains("Sign in again", missing.Message);
        var text = Encoding.UTF8.GetBytes(Marker);
        foreach (var bytes in new[] { text, DpapiProtector.Protect(text), Array.Empty<byte>() })
        {
            await File.WriteAllBytesAsync(Path.Combine(Source, Name), bytes);
            var error = await Assert.ThrowsAsync<MigrationException>(() => Tool.BackupAsync(Source, Backend, Archive));
            Assert.Contains("Sign in again", error.Message);
            Assert.DoesNotContain(Marker, error.ToString());
            Assert.DoesNotContain(Name, error.ToString());
        }
        Assert.False(Directory.Exists(Archive));
    }

    [Fact]
    public async Task WrongBackendAndCorruptedArchivesNeverProduceSessionFiles()
    {
        await File.WriteAllBytesAsync(Path.Combine(Source, Name), protection.Protect(Encoding.UTF8.GetBytes(Marker)));
        await Tool.BackupAsync(Source, Backend, Archive);
        foreach (var url in new[] { Backend.TrimEnd('/'), Backend.ToUpperInvariant(), "https://different.invalid/" })
            await Assert.ThrowsAsync<MigrationException>(() => Tool.RollbackAsync(Archive, url, Destination));
        var path = Assert.Single(Directory.GetFiles(Archive));
        await File.WriteAllBytesAsync(path, [1, 2, 3]);
        var failure = await Assert.ThrowsAsync<MigrationException>(() => Tool.RollbackAsync(Archive, Backend, Destination));
        Assert.Contains("Sign in again", failure.Message);
        Assert.False(Directory.Exists(Destination));
    }

    [Theory]
    [InlineData("http://fixture.invalid")]
    [InlineData("https://synthetic:marker@fixture.invalid")]
    [InlineData("https://fixture.invalid/?synthetic=marker")]
    [InlineData("https://fixture.invalid/#synthetic-marker")]
    [InlineData("https://fixture.invalid/\r\nsynthetic-marker")]
    [InlineData("file:///session")]
    public async Task UnsafeBackendIdentifiersAreRejectedBeforeReadingInput(string url)
    {
        var error = await Assert.ThrowsAsync<MigrationException>(() => Tool.BackupAsync("", url, Archive));
        Assert.DoesNotContain("synthetic", error.ToString());
        Assert.Empty(root.GetFileSystemInfos());
    }

    [Fact]
    public async Task SessionPathsAreBoundedAndNeverOverwriteOrNestInsideTheInput()
    {
        ISessionCopyStorage store = files;
        foreach (var name in new[] { "../" + Name, Name + ":stream", Name.ToUpperInvariant(), "original.bin" })
            await Assert.ThrowsAsync<MigrationException>(() => store.ReadCiphertextAsync(Source, name, default));
        var path = Path.Combine(Source, Name);
        await File.WriteAllBytesAsync(path, new byte[1024 * 1024 + 1]);
        await Assert.ThrowsAsync<MigrationException>(() => Tool.BackupAsync(Source, Backend, Archive));
        await File.WriteAllBytesAsync(path, protection.Protect(Encoding.UTF8.GetBytes(Marker)));
        await Assert.ThrowsAsync<MigrationException>(() => Tool.BackupAsync(Source, Backend, Path.Combine(Source, "nested")));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Tool.BackupAsync(Source, Backend, Archive, new CancellationToken(true)));
        Assert.False(Directory.Exists(Archive));
        await Tool.BackupAsync(Source, Backend, Archive);
        await Assert.ThrowsAsync<MigrationException>(() => Tool.BackupAsync(Source, Backend, Archive));
        await Assert.ThrowsAsync<MigrationException>(() => Tool.RollbackAsync(Archive, Backend, Source));
        Assert.Empty(root.GetDirectories(".nuvio-copy-*"));
    }

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateHardLinkW(string link, string existing, nint securityAttributes);

    [Fact]
    public async Task AHardLinkIsNotAnIndependentCopy()
    {
        var original = Path.Combine(root.FullName, "synthetic.bin");
        await File.WriteAllBytesAsync(original, protection.Protect(Encoding.UTF8.GetBytes(Marker)));
        Assert.True(CreateHardLinkW(Path.Combine(Source, Name), original, 0));
        await Assert.ThrowsAsync<MigrationException>(() => Tool.BackupAsync(Source, Backend, Archive));
        Assert.False(Directory.Exists(Archive));
    }

    [Theory]
    [InlineData("instance.lock")]
    [InlineData("instance.ipc")]
    public async Task CopiesWithRuntimeMarkersAreRejected(string marker)
    {
        await File.WriteAllBytesAsync(Path.Combine(Source, Name), protection.Protect(Encoding.UTF8.GetBytes(Marker)));
        await File.WriteAllTextAsync(Path.Combine(Source, marker), "");
        await Assert.ThrowsAsync<MigrationException>(() => Tool.BackupAsync(Source, Backend, Archive));
        Assert.False(Directory.Exists(Archive));
    }

    public void Dispose() => root.Delete(recursive: true);
}
