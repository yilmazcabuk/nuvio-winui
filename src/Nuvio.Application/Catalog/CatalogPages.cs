using Nuvio.Domain.Accounts;
using Nuvio.Domain.Streams;

namespace Nuvio.Application.Catalog;

public sealed record CatalogRequest(string Manifest, AddonCatalog Catalog, int Offset = 0, string Query = "")
{
    public override string ToString() => $"{Catalog.Type} page at {Offset}";
}

public interface ICatalogPages
{
    Task<IReadOnlyList<LibraryTitle>> ReadAsync(CatalogRequest request, CancellationToken ct);
}

/// <summary>Share only identical in-flight reads within one profile. A cancelled subscriber
/// relinquishes its lease immediately, even when the transport ignores cancellation.</summary>
public sealed class CatalogPages(ICatalogPages source)
{
    private readonly Dictionary<CatalogRequest, Read> pending = [];
    private readonly SemaphoreSlim slots = new(6);

    private sealed class Read(CancellationTokenSource lifetime, Task<IReadOnlyList<LibraryTitle>> task)
    {
        public CancellationTokenSource Lifetime => lifetime;
        public Task<IReadOnlyList<LibraryTitle>> Task => task;
        public int Readers;
    }

    public async Task<IReadOnlyList<LibraryTitle>> LoadAsync(CatalogRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Read read;
        lock (pending)
        {
            if (!pending.TryGetValue(request, out read!) || read.Task.IsCompleted)
            {
                var lifetime = new CancellationTokenSource();
                read = new(lifetime, FetchAsync(request, lifetime.Token));
                pending[request] = read;
            }
            read.Readers++;
        }
        try
        {
            var titles = await read.Task.WaitAsync(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            return titles;
        }
        finally
        {
            bool last;
            lock (pending)
            {
                last = --read.Readers == 0;
                if (last && pending.GetValueOrDefault(request) == read) pending.Remove(request);
            }
            if (last)
            {
                if (!read.Task.IsCompleted) await read.Lifetime.CancelAsync().ConfigureAwait(false);
                read.Lifetime.Dispose();
            }
        }
    }

    private async Task<IReadOnlyList<LibraryTitle>> FetchAsync(CatalogRequest request, CancellationToken ct)
    {
        await slots.WaitAsync(ct).ConfigureAwait(false);
        try { return await source.ReadAsync(request, ct).ConfigureAwait(false); }
        finally { slots.Release(); }
    }
}
