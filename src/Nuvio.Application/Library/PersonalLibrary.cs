using Nuvio.Application.Profiles;
using Nuvio.Domain.Library;

namespace Nuvio.Application.Library;

public sealed class PersonalLibrary(IProfileSnapshot<LibraryPersonalization>? store = null)
{
    private readonly SemaphoreSlim gate = new(1);
    public LibraryPersonalization Current { get; private set; } = LibraryPersonalization.Empty;

    public async Task LoadAsync(CancellationToken ct)
    {
        if (store == null) return;
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var value = await store.LoadAsync(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            Current = value?.Validate() ?? LibraryPersonalization.Empty;
        }
        finally { gate.Release(); }
    }

    public async Task EditAsync(Func<LibraryPersonalization, LibraryPersonalization> change, CancellationToken ct)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var value = change(Current).Validate();
            if (store != null) await store.SaveAsync(value, ct).ConfigureAwait(false);
            Current = value;
        }
        finally { gate.Release(); }
    }

    public TitleArtworkChoice? ArtworkFor(LibraryEntry entry) =>
        Current.Artwork.Count == 0 ? null : Current.Artwork.GetValueOrDefault(ArtworkKey(entry));

    public Task ChooseArtworkAsync(LibraryEntry entry, TitleArtworkChoice choice, CancellationToken ct) =>
        EditAsync(data => data.WithArtwork(ArtworkKey(entry), choice), ct);

    private static string ArtworkKey(LibraryEntry entry) => entry.File != null
        ? $"file:{entry.File.Path.ToUpperInvariant()}"
        : $"title:{entry.Title.CatalogType() ?? entry.Title.ContentType}:{entry.Title.ContentId}";
}
