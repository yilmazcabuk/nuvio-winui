using Nuvio.Application.Profiles;
using Nuvio.Application.Streams;
using Nuvio.Domain.Streams;

namespace Nuvio.Application.Plugins;

public sealed record Scraper(string Id, string Name, string Code, string[] Types, bool Enabled, string Settings = "{}")
{
    public override string ToString() => Name;
}

public sealed record PluginRepository(string Address, string Name, string Version, Scraper[] Scripts)
{
    public override string ToString() => Name;
}

public sealed record ScriptQuery(int TmdbId, string Type, int? Season = null, int? Episode = null);

public interface IPluginRuntime
{
    Task<PluginRepository> ReadAsync(string url, CancellationToken ct);
    void ValidateSettings(string json);
    Task<IReadOnlyList<StreamOption>> RunAsync(Scraper script, ScriptQuery query, CancellationToken ct);
}

/// <summary>Installing a repository pins its code. No script discovery or updates in the background.</summary>
public sealed class ProfilePlugins(IProfileSnapshot<PluginRepository[]> store, IPluginRuntime runtime) : IDisposable
{
    private readonly SemaphoreSlim writer = new(1, 1);
    private readonly SemaphoreSlim workers = new(4, 4);
    private readonly Lock gate = new();
    private CancellationTokenSource changed = new();
    private volatile PluginRepository[] entries = [];
    private bool disposed;
    public IReadOnlyList<PluginRepository> Repositories => entries;

    public async Task LoadAsync(CancellationToken ct)
    {
        var saved = await store.LoadAsync(ct).ConfigureAwait(false) ?? [];
        if (saved.Length > 16 || saved.Any(r => r == null || r.Scripts.Any(s => s == null)))
            throw new InvalidDataException("Invalid plugin snapshot.");
        ct.ThrowIfCancellationRequested();
        Replace(saved);
    }

    public async Task InstallAsync(string url, CancellationToken ct)
    {
        var expected = entries;
        var repository = await runtime.ReadAsync(url, ct).ConfigureAwait(false);
        var existing = expected.FirstOrDefault(item => item.Address == repository.Address);
        if (existing != null)
            repository = repository with { Scripts = repository.Scripts.Select(s =>
                existing.Scripts.FirstOrDefault(old => old.Id == s.Id) is { } old
                    ? s with { Settings = old.Settings, Enabled = old.Enabled && s.Enabled } : s).ToArray() };
        var next = existing == null ? expected.Append(repository).ToArray() :
            expected.Select(item => item == existing ? repository : item).ToArray();
        if (next.Length > 16) throw new StreamDiscoveryException("Remove a plugin repository first.");
        await CommitAsync(expected, next, ct).ConfigureAwait(false);
    }

    public Task RemoveAsync(PluginRepository item, CancellationToken ct)
    {
        var snapshot = entries;
        if (!snapshot.Any(r => ReferenceEquals(r, item))) throw Changed();
        return CommitAsync(snapshot, snapshot.Where(r => !ReferenceEquals(r, item)).ToArray(), ct);
    }

    public Task ConfigureAsync(Scraper script, bool enabled, string settings, CancellationToken ct)
    {
        runtime.ValidateSettings(settings);
        var snapshot = entries;
        if (!snapshot.Any(r => r.Scripts.Any(s => ReferenceEquals(s, script)))) throw Changed();
        return CommitAsync(snapshot, snapshot.Select(r => r with
        {
            Scripts = r.Scripts.Select(s => ReferenceEquals(s, script) ? s with { Settings = settings, Enabled = enabled } : s).ToArray()
        }).ToArray(), ct);
    }

    public async Task<IReadOnlyList<StreamOption>> StreamsAsync(ScriptQuery query, CancellationToken ct)
    {
        CancellationTokenSource request;
        PluginRepository[] snapshot;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            snapshot = entries;
            request = CancellationTokenSource.CreateLinkedTokenSource(ct, changed.Token);
        }
        using (request)
        {
            try
            {
                var calls = snapshot.SelectMany(r => r.Scripts).Where(s => s.Enabled && s.Types.Contains(query.Type));
                var results = await Task.WhenAll(calls.Select(RunAsync)).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                if (request.IsCancellationRequested || entries != snapshot) return [];
                if (results.Length > 0 && results.All(r => r == null))
                    throw new StreamDiscoveryException("The selected plugins failed. Check their settings.");
                return results.SelectMany(r => r ?? []).DistinctBy(s => s.Url).ToArray();
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested && request.IsCancellationRequested)
            { return []; }
        }

        async Task<IReadOnlyList<StreamOption>?> RunAsync(Scraper script)
        {
            await workers.WaitAsync(request.Token).ConfigureAwait(false);
            try { return await runtime.RunAsync(script, query, request.Token).ConfigureAwait(false); }
            catch (StreamDiscoveryException) { return null; }
            finally { workers.Release(); }
        }
    }

    private async Task CommitAsync(PluginRepository[] expected, PluginRepository[] next, CancellationToken ct)
    {
        await writer.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (expected != entries) throw Changed();
            await store.SaveAsync(next, ct).ConfigureAwait(false);
            Replace(next);
        }
        finally { writer.Release(); }
    }

    private void Replace(PluginRepository[] next)
    {
        CancellationTokenSource prior;
        lock (gate)
        {
            prior = changed;
            changed = new();
            entries = disposed ? [] : next;
        }
        prior.Cancel();
        prior.Dispose();
    }

    public void Dispose()
    {
        lock (gate) disposed = true;
        Replace([]);
    }

    private static StreamDiscoveryException Changed() => new("The repository changed. Select it again.");
}
