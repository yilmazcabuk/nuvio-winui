using System.Text.Json;
using System.Text.Json.Serialization;
using Nuvio.Application.Settings;
using Nuvio.Domain.Settings;

namespace Nuvio.Infrastructure.Settings;

/// <summary>Local preferences only. The composition root provides the account and profile directory.</summary>
public sealed class JsonProfileSettingsStore(string profileDirectory) : IProfileSettingsStore
{
    private const int Version = 1;
    private sealed record Document(int Version, ProfileSettings Settings);

    private static readonly JsonSerializerOptions Json = new()
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Converters =
        {
            new JsonStringEnumConverter<LibrarySort>(allowIntegerValues: false),
            new JsonStringEnumConverter<LibraryFilter>(allowIntegerValues: false)
        }
    };

    private readonly string path = Path.Combine(Path.GetFullPath(profileDirectory), "settings.json");

    public async Task<ProfileSettings?> ReadAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                4096, FileOptions.Asynchronous);
            if (file.Length > 16 * 1024) throw new InvalidDataException("Saved settings are too large.");
            var data = await JsonSerializer.DeserializeAsync<Document>(file, Json, ct).ConfigureAwait(false);
            return data is { Version: Version } ? data.Settings :
                throw new InvalidDataException("Unsupported settings format.");
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        catch (JsonException e) { throw new InvalidDataException("Could not read profile settings.", e); }
    }

    public async Task WriteAsync(ProfileSettings value, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var pending = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var file = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                4096, FileOptions.Asynchronous))
            {
                await JsonSerializer.SerializeAsync(file, new Document(Version, value), Json, ct).ConfigureAwait(false);
                await file.FlushAsync(ct).ConfigureAwait(false);
            }
            ct.ThrowIfCancellationRequested();
            File.Move(pending, path, overwrite: true);
        }
        finally { File.Delete(pending); }
    }
}
