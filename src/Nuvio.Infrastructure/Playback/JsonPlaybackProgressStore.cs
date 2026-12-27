using System.Text.Json;
using Nuvio.Application.Playback;
using Nuvio.Domain.Playback;

namespace Nuvio.Infrastructure.Playback;

/// <summary>Local preview checkpoints. Each profile owns a single, atomically replaced file.</summary>
public sealed class JsonPlaybackProgressStore(string previewDirectory) : IPlaybackProgressStore
{
    private static readonly SemaphoreSlim Writer = new(1, 1);
    private static readonly JsonSerializerOptions Json = new()
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };

    private readonly string directory = Path.GetFullPath(previewDirectory);

    private string FilePath(int profileId) =>
        Path.Combine(directory, FormattableString.Invariant($"playback-{profileId}.json"));

    public async Task<IReadOnlyList<PlaybackProgress>> ReadAsync(int profileId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            await using var file = new FileStream(FilePath(profileId), FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete, 4096, FileOptions.Asynchronous);
            var entries = await JsonSerializer.DeserializeAsync<PlaybackProgress[]>(file, Json, cancellationToken)
                .ConfigureAwait(false) ?? throw new InvalidDataException("Missing playback list.");
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in entries)
            {
                ValidateOwner(entry, profileId);
                if (!keys.Add(entry.ProgressKey)) throw new InvalidDataException("Duplicate playback key.");
            }
            return entries;
        }
        catch (FileNotFoundException) { return []; }
        catch (DirectoryNotFoundException) { return []; }
        catch (JsonException error)
        {
            throw new InvalidDataException("Could not read the saved playback list.", error);
        }
    }

    public async Task<PlaybackProgress> UpsertAsync(
        int profileId, Func<IReadOnlyList<PlaybackProgress>, PlaybackProgress> select,
        CancellationToken cancellationToken)
    {
        await Writer.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(directory);
            var path = FilePath(profileId);
            // Reject a competing process before reading a snapshot it could overwrite.
            using var lease = File.OpenHandle(path + ".lock", FileMode.OpenOrCreate, FileAccess.Write,
                FileShare.None, FileOptions.DeleteOnClose);
            var entries = (await ReadAsync(profileId, cancellationToken).ConfigureAwait(false)).ToList();
            var update = select(entries);
            ValidateOwner(update, profileId);
            var index = entries.FindIndex(entry => entry.ProgressKey == update.ProgressKey);
            if (index < 0) entries.Add(update);
            else if (entries[index].Session.IsSameItem(update.Session)) entries[index] = update;
            else throw new InvalidDataException("Playback key belongs to another title or episode.");

            await SaveAsync(path, entries, cancellationToken).ConfigureAwait(false);
            return update;
        }
        finally
        {
            Writer.Release();
        }
    }

    private static void ValidateOwner(PlaybackProgress entry, int profileId)
    {
        if (entry?.Session?.ProfileId != profileId || string.IsNullOrWhiteSpace(entry.ProgressKey) ||
            string.IsNullOrWhiteSpace(entry.Session.ParentMetaId) || string.IsNullOrWhiteSpace(entry.Session.VideoId))
            throw new InvalidDataException("Invalid playback identity for this profile.");
    }

    private static async Task SaveAsync(string path, List<PlaybackProgress> entries, CancellationToken cancellationToken)
    {
        var pending = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var file = new FileStream(pending, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 4096, FileOptions.Asynchronous))
            {
                await JsonSerializer.SerializeAsync(file, entries, Json, cancellationToken).ConfigureAwait(false);
                await file.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(pending, path, overwrite: true);
        }
        finally
        {
            File.Delete(pending);
        }
    }
}
