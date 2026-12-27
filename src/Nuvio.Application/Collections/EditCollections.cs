using Nuvio.Application.Profiles;
using Nuvio.Domain.Collections;

namespace Nuvio.Application.Collections;

public sealed class EditCollections(IProfileSnapshot<CollectionBook> store)
{
    private readonly SemaphoreSlim write = new(1, 1);
    public CollectionBook Current { get; private set; } = CollectionBook.Empty;

    public async Task LoadAsync(CancellationToken ct)
    {
        var book = await store.LoadAsync(ct).ConfigureAwait(false) ?? CollectionBook.Empty;
        ct.ThrowIfCancellationRequested();
        Current = book.Validate();
    }

    public async Task ApplyAsync(CollectionBook expected, CollectionBook changed, CancellationToken ct)
    {
        await write.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!ReferenceEquals(expected, Current)) throw new InvalidDataException("The collection was edited elsewhere.");
            await store.SaveAsync(changed.Validate(), ct).ConfigureAwait(false);
            Current = changed;
        }
        finally { write.Release(); }
    }
}
