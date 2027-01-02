using Nuvio.Application.Library;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Metadata;

namespace Nuvio.Application.Details;

public sealed record DetailResult(TitleDetails Data, DateTimeOffset? FetchedAt = null,
    bool Offline = false, bool TranslationFailed = false, bool SaveFailed = false)
{
    // Older snapshots don't identify which installed provider supplied their credits.
    public bool? PublicCredits { get; init; }
    // Name-only results can be complete. Refresh a pre-filmography snapshot once to recover discarded IDs.
    public bool CreditIdsParsed { get; init; }
    public long? WikipediaPageId { get; init; }
}

public sealed partial class DetailService(ProfileCatalog catalog, IMetadataProvider provider, IMetadataStore store,
    TimeProvider clock, Random random, ICreditPortraits? portraits = null, IPersonFilmography? filmography = null,
    IImdbRatings? ratings = null, ITomatometerSource? tomatoes = null)
{
    public DateTimeOffset Now => clock.GetUtcNow();
    public bool TranslationsEnabled => provider.Locale.Length > 0;

    private MetadataKey Key(LibraryTitle title) => new(catalog.Installed.Where(item => item.Enabled && !item.SubtitleOnly)
        .OrderByDescending(item => item.Titles.Any(t => t.CatalogKey() == title.CatalogKey()))
        .Select(item => item.Manifest).ToArray(), title.CatalogType() ?? "", title.ContentId, provider.Locale);

    private static bool Unavailable(Exception e) => e is IOException or InvalidDataException or UnauthorizedAccessException;

    private async Task<T?> ReadAsync<T>(MetadataKey key, string section, CancellationToken ct) where T : class
    {
        try { return await store.ReadAsync<T>(key, section, ct).ConfigureAwait(false); }
        catch (Exception e) when (Unavailable(e)) { return null; }
    }

    private async Task<bool> WriteAsync<T>(MetadataKey key, string section, T item, CancellationToken ct) where T : class
    {
        try
        {
            await store.WriteAsync(key, section, item, ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception e) when (Unavailable(e)) { return false; }
    }

    public async Task<int?> LookupTmdbAsync(LibraryTitle title, CancellationToken ct) =>
        (await LoadAsync(title, ct: ct).ConfigureAwait(false)).Data.TmdbId;

    public Task<DetailResult> LoadAsync(LibraryTitle title, bool refresh = false, CancellationToken ct = default) =>
        LoadAsync(title, Key(title), refresh, ct);

    // Only an open Details page retries. Background lookups keep their own request budgets.
    public Task<DetailResult> LoadForDisplayAsync(LibraryTitle title, CancellationToken ct) =>
        LoadAsync(title, Key(title), refresh: false, ct, retry: true);

    // Only visible titles need this fallback. Keep it out of library sync and provider snapshots.
    public Task<float?> MissingRatingAsync(DetailResult result, CancellationToken ct)
    {
        var title = result.Data.Title;
        if (ratings == null || result.PublicCredits != true || title.ImdbRating is > 0 and <= 10 ||
            result.Data.ImdbId is { Length: > 0 } id && id != title.ContentId)
            return Task.FromResult<float?>(null);
        return ratings.FindAsync(title.ContentId, ct);
    }

    public bool CanLoadTomatometer(LibraryTitle title) => tomatoes != null && portraits != null &&
        Key(title).Manifests.FirstOrDefault() is { } manifest && portraits.Supports(manifest, title.ContentId);

    private sealed record CriticSnapshot(DateTimeOffset At, Tomatometer? Score);

    public async Task<Tomatometer?> TomatometerAsync(DetailResult result, CancellationToken ct)
    {
        var title = result.Data.Title;
        if (tomatoes == null || result.PublicCredits != true || title.CatalogType() is not { } type ||
            result.Data.ImdbId is { Length: > 0 } id && id != title.ContentId) return null;

        var key = Key(title);
        var cached = await ReadAsync<CriticSnapshot>(key, "tomatometer", ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (result.Offline || cached != null && cached.At <= Now &&
            cached.At > (cached.Score == null ? Now.AddMinutes(-15) : Now.AddDays(-1))) return cached?.Score;

        var score = await tomatoes.FindTomatometerAsync(title.ContentId, type, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        await WriteAsync(key, "tomatometer", new CriticSnapshot(Now, score), ct).ConfigureAwait(false);
        return score;
    }

    // Called only by the visible Details page. Home previews and background jobs never look people up.
    public Task<string?> PortraitAsync(DetailResult result, string name, CancellationToken ct)
    {
        var data = result.Data;
        if (portraits == null || result.PublicCredits != true || result.Offline || data.Localized ||
            !(data.Cast.Contains(name) || data.Directors.Contains(name)) ||
            data.CreditProfiles.Any(p => p.Photo != null && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            return Task.FromResult<string?>(null);
        var person = data.CreditProfiles.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        return portraits.FindAsync(name, person?.ImdbId, ct);
    }

    private async Task<DetailResult> LoadAsync(LibraryTitle title, MetadataKey key, bool refresh, CancellationToken ct,
        bool retry = false)
    {
        var fallback = new TitleDetails(title, []);
        if (key.Type == "") return new(fallback);
        var installed = catalog.Installed;
        var cached = await ReadAsync<DetailResult>(key, "title", ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (cached != null)
        {
            if (cached.Data.Title.CatalogKey() != title.CatalogKey() ||
                cached.Data.Episodes.Any(row => row == null) || cached.FetchedAt > Now)
                cached = null;
            else
            {
                cached = cached with { Data = fallback.Overlay(cached.Data) };
                var needsProfiles = !cached.CreditIdsParsed &&
                    (cached.Data.Cast.Length > 0 || cached.Data.Directors.Length > 0);
                if (!refresh && !needsProfiles && !cached.TranslationFailed && cached.FetchedAt > Now.AddHours(-6)) return cached;
            }
        }

        TitleDetails? fetched = null;
        bool publicCredits = false;
        async Task FetchProvidersAsync()
        {
            foreach (var manifest in key.Manifests)
            {
                ct.ThrowIfCancellationRequested();
                var next = await provider.FetchAsync(manifest, title, ct).ConfigureAwait(false);
                if (next == null || next.Title.CatalogKey() != title.CatalogKey()) continue;
                fetched = next;
                publicCredits = portraits?.Supports(manifest, key.Id) == true;
                if (key.Type == "movie" || next.Episodes.Length > 0) break;
            }
        }

        await FetchProvidersAsync().ConfigureAwait(false);
        var data = fetched == null ? fallback : fallback.Overlay(fetched);
        var translated = TranslationsEnabled ? await provider.TranslateAsync(data, ct).ConfigureAwait(false) : null;
        var missingProvider = key.Manifests.Length != 0 && (key.Type == "series"
            ? data.Episodes.Length == 0 : fetched == null && translated == null);
        if (retry && (missingProvider || TranslationsEnabled && translated == null))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(500), clock, ct).ConfigureAwait(false);
            if (!ReferenceEquals(installed, catalog.Installed)) return new(fallback, Offline: true);
            if (missingProvider)
            {
                await FetchProvidersAsync().ConfigureAwait(false);
                if (fetched != null) data = fallback.Overlay(fetched);
            }
            if (TranslationsEnabled && translated == null)
                translated = await provider.TranslateAsync(data, ct).ConfigureAwait(false);
        }

        ct.ThrowIfCancellationRequested();
        if (!ReferenceEquals(installed, catalog.Installed)) return new(fallback, Offline: true);
        if (translated != null) data = data.Overlay(translated);
        var translationFailed = TranslationsEnabled && translated == null;
        // A transient missing/empty episode list must not evict a playable offline series.
        if (fetched == null && !data.Localized || key.Type == "series" && data.Episodes.Length == 0)
            return cached is not null ? cached with { Offline = true }
                : new(data, Offline: key.Manifests.Length != 0, TranslationFailed: translationFailed);
        if (translationFailed && cached is { Data.Localized: true })
            return new(data, TranslationFailed: true);
        var result = new DetailResult(data, Now, TranslationFailed: translationFailed)
        {
            PublicCredits = publicCredits, CreditIdsParsed = true
        };
        var saved = await WriteAsync(key, "title", result, ct).ConfigureAwait(false);
        return result with { SaveFailed = !saved };
    }

    public async Task<TitleDetails> SeasonAsync(TitleDetails details, int season, bool refresh, CancellationToken ct)
    {
        if (!TranslationsEnabled || !details.Localized || details.TmdbId is not { } id ||
            !details.Episodes.Any(row => row.Video.Season == season)) return details;
        var key = Key(details.Title);
        string section = $"season-{id}-{season}";
        var cached = await ReadAsync<SeasonTranslation>(key, section, ct).ConfigureAwait(false);
        if (cached?.Rows.Any(row => row == null) == true) cached = null;
        if (refresh || cached == null || cached.At <= Now.AddDays(-1))
        {
            var rows = await provider.TranslateSeasonAsync(id, season, ct).ConfigureAwait(false);
            if (rows is { Length: > 0 })
            {
                cached = new(Now, rows);
                await WriteAsync(key, section, cached, ct).ConfigureAwait(false);
            }
        }
        ct.ThrowIfCancellationRequested();
        return cached is null ? details : details.LocalizeEpisodes(cached.Rows);
    }

    private sealed record SeasonTranslation(DateTimeOffset At, EpisodeDetails[] Rows);
}
