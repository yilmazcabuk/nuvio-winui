using System.Text.Json;

namespace Nuvio.Infrastructure.Storage;

/// <summary>Serialize edits to each preview collection and atomically publish complete snapshots.</summary>
internal sealed class JsonProfileFile<T>(
    string previewDirectory, string collection, Action<IReadOnlyList<T>, int> validate,
    Func<int, CancellationToken, Task<IReadOnlyList<T>>>? initial = null)
{
    private static readonly SemaphoreSlim Writer = new(1, 1);
    private static readonly JsonSerializerOptions Json = new()
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };

    private readonly string directory = Path.GetFullPath(previewDirectory);

    private string FilePath(int profileId) =>
        Path.Combine(directory, FormattableString.Invariant($"{collection}-{profileId}.json"));

    public async Task<IReadOnlyList<T>> ReadAsync(int profileId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            await using var file = new FileStream(FilePath(profileId), FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete, 4096, FileOptions.Asynchronous);
            var entries = await JsonSerializer.DeserializeAsync<T[]>(file, Json, cancellationToken)
                .ConfigureAwait(false) ?? throw new InvalidDataException($"Missing {collection} list.");
            validate(entries, profileId);
            return entries;
        }
        catch (IOException error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return initial == null ? [] : await initial(profileId, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException error)
        {
            throw new InvalidDataException($"Could not read the saved {collection} list.", error);
        }
    }

    // A complete replacement has no dependency on the previous snapshot.
    public Task ReplaceAsync(int profileId, T value, CancellationToken cancellationToken) =>
        WithLeaseAsync(profileId, async path =>
        {
            List<T> entries = [value];
            validate(entries, profileId);
            await SaveAsync(path, entries, cancellationToken).ConfigureAwait(false);
            return true;
        }, cancellationToken);

    public Task<TResult> EditAsync<TResult>(
        int profileId, Func<List<T>, TResult> edit, CancellationToken cancellationToken) =>
        WithLeaseAsync(profileId, async path =>
        {
            var original = await ReadAsync(profileId, cancellationToken).ConfigureAwait(false);
            var entries = original.ToList();
            var result = edit(entries);
            cancellationToken.ThrowIfCancellationRequested();
            if (!entries.SequenceEqual(original))
            {
                validate(entries, profileId);
                await SaveAsync(path, entries, cancellationToken).ConfigureAwait(false);
            }
            return result;
        }, cancellationToken);

    private async Task<TResult> WithLeaseAsync<TResult>(
        int profileId, Func<string, Task<TResult>> write, CancellationToken cancellationToken)
    {
        await Writer.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(directory);
            var path = FilePath(profileId);
            // Reject a competing process before reading a snapshot it could overwrite.
            using var lease = File.OpenHandle(path + ".lock", FileMode.OpenOrCreate, FileAccess.Write,
                FileShare.None, FileOptions.DeleteOnClose);
            return await write(path).ConfigureAwait(false);
        }
        finally
        {
            Writer.Release();
        }
    }

    private static async Task SaveAsync(string path, List<T> entries, CancellationToken cancellationToken)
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
