using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Nuvio.Application.Library;
using Nuvio.Application.Streams;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Library;

namespace Nuvio.Desktop.Home;

internal sealed class TitleCard(LibraryEntry entry)
{
    public LibraryEntry Entry => entry;
    public string Name => entry.Title.Name;
    public string? VideoPath => entry.File?.Path;
    public string? Cover => entry.Title.Poster ?? entry.Title.Background;
    public string? Backdrop => entry.Title.Background ?? entry.Title.Poster;
    public string Description => entry.Title.Description ?? "";
    public string Rating => entry.Title.ImdbRating?.ToString("0.0", CultureInfo.InvariantCulture) ?? "";
    public Visibility HasRating => entry.Title.ImdbRating.HasValue ? Visibility.Visible : Visibility.Collapsed;
    public Visibility HasProgress => entry.CanResume ? Visibility.Visible : Visibility.Collapsed;
    public double Percent => entry.Progress is { DurationMs: > 0 } p ? 100d * p.LastPositionMs / p.DurationMs : 0;
    // Only the featured card needs a metadata line. Shelves can contain thousands of titles.
    public string Metadata => string.Join("  •  ", new[]
    {
        entry.Title.CatalogType() switch
        {
            "movie" => "Movie", "series" => "Series", _ => entry.File != null ? "Local video" : entry.Title.ContentType
        },
        entry.Title.Genres.FirstOrDefault(), entry.Title.Runtime, entry.Title.ReleaseInfo
    }.Where(value => !string.IsNullOrWhiteSpace(value)));
}

internal sealed class HomeViewModel(BrowseLibrary library, ProfileCatalog catalog, IReadOnlyList<LibraryTitle> titles,
    AccountProfile? profile, string shelfName) : ObservableObject
{
    private readonly CancellationTokenSource lifetime = new();
    private IReadOnlyList<LibraryEntry> entries = [];
    private string search = "";
    private string error = "";
    private bool searching;
    public CancellationToken Lifetime => lifetime.Token;
    public string ProviderLabel => catalog.Current == null ? "Connect an add-on" : "Manage add-on";

    public string ProfileName => string.IsNullOrWhiteSpace(profile?.Name) ? "Guest" : profile.Name;
    public string Initial => StringInfo.GetNextTextElement(ProfileName).ToUpperInvariant();
    public Visibility SignedIn => profile is null ? Visibility.Collapsed : Visibility.Visible;
    public string SignOutLabel => profile is null ? "Back to sign in" : "Sign Out";
    public string ShelfName => shelfName;
    public TitleCard? Featured { get; private set; }
    public int SelectedIndex { get; private set; }
    public IReadOnlyList<TitleCard> Shelf { get; private set; } = [];
    public IReadOnlyList<TitleCard> Saved { get; private set; } = [];
    public IReadOnlyList<TitleCard> Movies { get; private set; } = [];
    public IReadOnlyList<TitleCard> Series { get; private set; } = [];
    public IReadOnlyList<TitleCard> Recent { get; private set; } = [];
    public IReadOnlyList<TitleCard> Results { get; private set; } = [];
    public Visibility Populated => entries.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility Empty => entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility HasRecent => Recent.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility HasSaved => Saved.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility HasMovies => Movies.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility HasSeries => Series.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility NoResults => Results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    public string Error { get => error; set => SetProperty(ref error, value); }

    public void Cancel() => lifetime.Cancel();

    public void Select(int index)
    {
        if (index < 0 || index >= Shelf.Count) return;
        SelectedIndex = index;
        Featured = Shelf[index];
        OnPropertyChanged(nameof(Featured));
    }

    public async Task RestoreProviderAsync()
    {
        try { await catalog.RestoreAsync(lifetime.Token); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or StreamDiscoveryException)
        {
            Error = "The saved add-on could not be loaded. Reconnect it in Settings.";
        }
    }

    public async Task ReloadAsync()
    {
        var discovered = catalog.Discover(titles);
        var updated = await library.LoadAsync(titles, lifetime.Token, discovered);
        if (lifetime.IsCancellationRequested) return;
        entries = updated;
        Shelf = Cards(entries);
        Saved = discovered.Count == 0 ? Shelf : Shelf.Where(card => card.Entry.InLibrary).ToArray();
        Movies = DiscoveryRow("movie");
        Series = DiscoveryRow("series");
        Recent = Cards(LibraryQuery.ContinueWatching(entries));
        SelectedIndex = Math.Clamp(SelectedIndex, 0, Math.Min(7, Math.Max(0, entries.Count - 1)));
        Featured = Shelf.ElementAtOrDefault(SelectedIndex);
        Results = Filter();
        OnPropertyChanged(string.Empty);

        TitleCard[] DiscoveryRow(string type) => discovered.Count == 0 ? [] :
            Shelf.Where(card => !card.Entry.InLibrary && card.Entry.Title.CatalogType() == type).ToArray();
    }

    public async Task<LocalVideo> AddAsync(string path)
    {
        var video = await library.AddAsync(path, lifetime.Token);
        SelectedIndex = 0;
        await ReloadAsync();
        return video;
    }

    public async Task RemoveAsync(LocalVideo video)
    {
        await library.RemoveAsync(video, lifetime.Token);
        await ReloadAsync();
    }

    public void Search(string query, bool enabled)
    {
        if (query == search && enabled == searching) return;
        searching = enabled;
        search = query;
        Results = Filter();
        OnPropertyChanged(nameof(Results));
        OnPropertyChanged(nameof(NoResults));
    }

    private IReadOnlyList<TitleCard> Filter() => !searching ? Saved :
        string.IsNullOrWhiteSpace(search) ? Shelf : Cards(LibraryQuery.Search(entries, search));

    private static TitleCard[] Cards(IReadOnlyList<LibraryEntry> items) =>
        items.Select(item => new TitleCard(item)).ToArray();
}
