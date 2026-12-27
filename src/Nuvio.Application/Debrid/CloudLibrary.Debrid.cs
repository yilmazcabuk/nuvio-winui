using Nuvio.Domain.Cloud;
using Nuvio.Domain.Debrid;

namespace Nuvio.Application.Cloud;

public sealed partial class CloudLibrary
{
    private readonly Dictionary<string, (bool Available, DateTimeOffset Expires)> availability = [];
    private CloudFile[] cachedFiles = [];
    private Guid cachedConnection;

    public Task<bool> IsCachedAsync(string source, CancellationToken ct = default) =>
        UseAsync(token => CheckAsync(RequireHash(source), token), ct);

    private static string RequireHash(string source) => CachedVideo.Hash(source)
        ?? throw new CloudException("Enter a magnet or a 40-character torrent hash.");

    private async Task<bool> CheckAsync(string hash, CancellationToken ct)
    {
        var account = Current;
        if (!data!.ResolvingEnabled) throw new CloudException("Enable Resolve playable links in Connected services.");
        if (availability.TryGetValue(hash, out var match) && match.Expires > clock.GetUtcNow()) return match.Available;
        var cached = await remote.IsCachedAsync(account, hash, ct).ConfigureAwait(false);
        if (availability.Count >= 256) availability.Clear();
        availability[hash] = (cached, clock.GetUtcNow().AddSeconds(cached ? 90 : 15));
        return cached;
    }

    public Task<CloudFile[]> OpenCachedAsync(string source, CancellationToken ct = default) =>
        UseAsync(async token =>
        {
            var hash = RequireHash(source);
            var account = Current;
            if (!await CheckAsync(hash, token).ConfigureAwait(false))
                throw new CloudException("This video is not cached.");
            try
            {
                var files = await remote.CachedFilesAsync(account, hash, token).ConfigureAwait(false);
                if (files.Length == 0) throw new CloudException("No playable files were found.");
                cachedConnection = account.Connection;
                cachedFiles = files;
                return files;
            }
            catch (CloudException)
            {
                availability.Remove(hash);
                throw;
            }
        }, ct);
}
