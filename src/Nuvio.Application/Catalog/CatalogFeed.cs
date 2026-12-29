using Nuvio.Application.Library;
using Nuvio.Application.Streams;
using Nuvio.Domain.Accounts;

namespace Nuvio.Application.Catalog;

/// <summary>One independently retryable shelf. Commit a cursor only after a successful page.</summary>
public sealed class CatalogRow(CatalogRequest request, IReadOnlyList<LibraryTitle> cached)
{
    private int reading;
    private int offset;
    private IReadOnlyList<LibraryTitle> previousCompletePage = [];
    public CatalogRequest Request => request;
    public IReadOnlyList<LibraryTitle> Titles { get; private set; } = cached;
    public IReadOnlyList<LibraryTitle> FirstPage { get; private set; } = cached;
    public bool Failed { get; private set; }
    public bool Finished { get; private set; } = request.Catalog.Id.Length == 0;
    public bool Loading => Volatile.Read(ref reading) == 1;

    public async Task LoadAsync(CatalogPages pages, CancellationToken ct)
    {
        if (Finished || Interlocked.Exchange(ref reading, 1) != 0) return;
        try
        {
            var result = await pages.LoadAsync(request with { Offset = offset }, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            var before = offset == 0 ? Array.Empty<LibraryTitle>() : Titles;
            var merged = before.Concat(result.Titles).DistinctBy(item => item.CatalogKey()).ToArray();
            // A nonempty page can contain only malformed or overlapping rows. Stop on a true
            // empty page or an exact repeat from a provider that ignores skip.
            var complete = result.Consumed == result.Titles.Count;
            var repeated = complete && previousCompletePage.Count == result.Consumed &&
                previousCompletePage.Select(item => item.CatalogKey()).SequenceEqual(result.Titles.Select(item => item.CatalogKey()));
            Finished = !request.Catalog.SupportsSkip || result.Consumed == 0 || repeated || offset + result.Consumed >= 5000;
            if (offset == 0) FirstPage = merged;
            offset += result.Consumed;
            previousCompletePage = complete ? result.Titles : [];
            Titles = merged;
            Failed = false;
        }
        catch (StreamDiscoveryException) { Failed = true; }
        finally { Volatile.Write(ref reading, 0); }
    }
}

/// <summary>Source order is fixed before any I/O. Selection is stable across unrelated completions.</summary>
public sealed class CatalogFeed
{
    private readonly CatalogPages pages;
    public IReadOnlyList<CatalogRow> Rows { get; }
    public LibraryTitle? Banner { get; private set; }

    public CatalogFeed(CatalogPages pages, IEnumerable<SavedCatalog> installed, string query = "")
    {
        this.pages = pages;
        var rows = new List<CatalogRow>();
        foreach (var addon in installed.Where(item => item.Enabled))
        {
            // Keep older profiles' offline shelves visible while their catalog IDs are being restored.
            if (addon.Catalogs.Count == 0 && query.Length == 0)
            {
                foreach (var type in addon.Titles.GroupBy(t => t.CatalogType()))
                    if (type.Key != null)
                        rows.Add(new(new(addon.Manifest, new(type.Key, "", false)), type.ToArray()));
                continue;
            }
            var seeded = new HashSet<string>();
            foreach (var entry in addon.Catalogs
                .Where(c => query.Length == 0 ? !c.RequiresExtras : c.SupportsSearch)
                .DistinctBy(c => (c.Type, c.Id)).Take(32))
            {
                var cache = query.Length == 0 ? addon.Seed(entry, seeded.Add(entry.Type)) : [];
                rows.Add(new(new(addon.Manifest, entry, Query: query), cache));
            }
        }
        Rows = rows;
        Banner = rows.SelectMany(r => r.Titles).FirstOrDefault();
    }

    public Task LoadAsync(Action<CatalogRow> publish, CancellationToken ct) =>
        Task.WhenAll(Rows.Select(async row =>
        {
            await row.LoadAsync(pages, ct);
            ct.ThrowIfCancellationRequested();
            lock (Rows) Banner ??= row.Titles.FirstOrDefault();
            publish(row);
        }));
}

/// <summary>Replace a search as one operation, suppressing late results even from uncooperative transports.</summary>
public sealed class CatalogSearch(CatalogPages pages, IReadOnlyList<SavedCatalog> installed)
{
    private readonly Lock selection = new();
    private CancellationTokenSource? pending;
    private IReadOnlyList<CatalogRow> rows = [];
    private IReadOnlyList<LibraryTitle> visible = [];

    // An imported provider can become searchable while this profile is open.
    public bool HasSources => installed.Any(item => item.Enabled && item.Catalogs.Any(row => row.SupportsSearch));
    public bool CanPage => CanLoad(retry: false);
    public bool CanRetry => CanLoad(retry: true);

    private bool CanLoad(bool retry)
    {
        lock (selection) return pending == null && Eligible(retry).Any();
    }

    private IEnumerable<CatalogRow> Eligible(bool retry) => rows.Where(row => !row.Finished &&
        (retry ? row.Failed : !row.Failed && row.Request.Catalog.SupportsSkip));

    public async Task SearchAsync(string query, Action<IReadOnlyList<LibraryTitle>, bool> publish,
        CancellationToken ct, TimeSpan debounce = default)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(ct);
        lock (selection)
        {
            var previous = pending;
            pending = request;
            rows = [];
            visible = [];
            previous?.Cancel();
        }
        try
        {
            query = query.Trim();
            if (query.Length == 0 || !HasSources) { Publish(request, [], publish); return; }
            if (debounce > TimeSpan.Zero) await Task.Delay(debounce, request.Token);
            var results = new CatalogFeed(pages, installed, query);
            await results.LoadAsync(_ => Publish(request, results.Rows, publish), request.Token);
            lock (selection)
                if (pending == request && !request.IsCancellationRequested) rows = results.Rows;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested && !ct.IsCancellationRequested) { }
        finally
        {
            lock (selection)
                if (pending == request) pending = null;
        }
    }

    public async Task LoadNextAsync(Action<IReadOnlyList<LibraryTitle>, bool> publish, CancellationToken ct,
        bool retry = false)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(ct);
        CatalogRow[] batch;
        lock (selection)
        {
            if (pending != null) return;
            batch = Eligible(retry).ToArray();
            if (batch.Length == 0) return;
            pending = request;
        }
        try
        {
            await Task.WhenAll(batch.Select(row => row.LoadAsync(pages, request.Token)));
            Publish(request, rows, publish, append: true);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested && !ct.IsCancellationRequested) { }
        finally
        {
            lock (selection)
                if (pending == request) pending = null;
        }
    }

    private void Publish(CancellationTokenSource request, IReadOnlyList<CatalogRow> sources,
        Action<IReadOnlyList<LibraryTitle>, bool> publish, bool append = false)
    {
        lock (selection)
        {
            if (pending != request || request.IsCancellationRequested) return;
            var titles = sources.SelectMany(row => row.Titles);
            // Page two of the first provider must not move page one of the other providers.
            if (append) titles = visible.Concat(titles);
            visible = titles.DistinctBy(title => title.CatalogKey()).ToArray();
            publish(visible, sources.Any(row => row.Failed));
        }
    }
}
