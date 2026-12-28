using Nuvio.Application.Library;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Streams;

namespace Nuvio.Application.Streams;

public sealed record SubtitleChoice(AddonSubtitle Track, string Provider);
public sealed record SubtitleResults(IReadOnlyList<SubtitleChoice> Choices, bool Failed);

/// <summary>Only the current player owns the result URLs and any selected text files.</summary>
public sealed class PlaybackSubtitles : IAsyncDisposable
{
    private readonly ProfileCatalog catalog;
    private readonly IAddonSubtitleProvider provider;
    private readonly IAddonSubtitleFiles files;
    private readonly SubtitleRequest request;
    private IReadOnlyList<SavedCatalog>? snapshot;
    private SubtitleResults? results;
    public TrackLanguages Languages { get; }

    private PlaybackSubtitles(ProfileCatalog catalog, IAddonSubtitleProvider provider, IAddonSubtitleFiles files,
        SubtitleRequest request, TrackLanguages languages)
    {
        this.catalog = catalog;
        this.provider = provider;
        this.files = files;
        this.request = request;
        Languages = languages;
    }

    public static PlaybackSubtitles? ForSession(ProfileCatalog catalog, IAddonSubtitleProvider provider,
        Func<IAddonSubtitleFiles> createFiles, PlaybackSession session, StreamOption? stream, TrackLanguages languages)
    {
        if (!session.IsCatalog || string.IsNullOrWhiteSpace(session.VideoId) ||
            session.SeasonNumber.HasValue != session.EpisodeNumber.HasValue) return null;
        var request = new SubtitleRequest(session.EpisodeNumber.HasValue ? "series" : "movie", session.VideoId, stream);
        if (!catalog.Installed.Any(item => Candidate(item, request))) return null;
        return new(catalog, provider, createFiles(), request, languages);
    }

    private static bool Candidate(SavedCatalog item, SubtitleRequest request) =>
        item.Enabled && item.Subtitles?.Matches(request.Type, request.VideoId) != false;

    public async Task<SubtitleResults> LoadAsync(CancellationToken ct, bool refresh = false)
    {
        ct.ThrowIfCancellationRequested();
        var installed = catalog.Installed;
        if (!refresh && snapshot == installed && results is { Choices.Count: > 0 }) return results;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(12));
        var batches = await Task.WhenAll(installed.Where(item => Candidate(item, request))
            .Select(ReadAsync)).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (catalog.Installed != installed) return new([], true);
        snapshot = installed;
        return results = new(batches.SelectMany(batch => batch.Choices)
            .DistinctBy(choice => choice.Track.Url, StringComparer.Ordinal).ToArray(), batches.Any(batch => batch.Failed));

        async Task<SubtitleResults> ReadAsync(SavedCatalog item)
        {
            try
            {
                // Older snapshots contain no resource declarations. Check them before sharing a video ID.
                var capabilities = item.Subtitles ?? item.RememberSubtitles(await catalog.Streams
                    .SubtitleCapabilitiesAsync(item.Manifest, deadline.Token).ConfigureAwait(false));
                if (!capabilities.Matches(request.Type, request.VideoId)) return new([], false);
                if (installed != catalog.Installed) return new([], true);
                var tracks = await provider.SubtitlesAsync(item.Manifest, request, deadline.Token).ConfigureAwait(false);
                var name = new Uri(item.Manifest).Host;
                return new(tracks.Select(track => new SubtitleChoice(track, name)).ToArray(), false);
            }
            catch (StreamDiscoveryException) { return new([], true); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return new([], true); }
        }
    }

    public async Task<string> DownloadAsync(SubtitleChoice choice, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var installed = snapshot;
        if (installed != catalog.Installed || results?.Choices.Contains(choice) != true)
            throw new StreamDiscoveryException("The subtitle selection is no longer available.");
        var path = await files.DownloadAsync(choice.Track, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (installed != catalog.Installed) throw new StreamDiscoveryException("The subtitle source changed.");
        return path;
    }

    public ValueTask DisposeAsync() => files.DisposeAsync();
}
