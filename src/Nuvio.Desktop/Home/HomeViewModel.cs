using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Nuvio.Application.Accounts;
using Nuvio.Application.Collections;
using Nuvio.Application.Library;
using Nuvio.Application.Localization;
using Nuvio.Application.Playback;
using Nuvio.Application.Settings;
using Nuvio.Application.Streams;
using Nuvio.Application.Tracking;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Library;
using Nuvio.Desktop.Tracking;
using Nuvio.Windows.Artwork;

namespace Nuvio.Desktop.Home;

internal sealed record CollectionShelf(string Heading, TitleCard[] Items, string Id);

internal class TitleCard(LibraryEntry entry)
{
    public LibraryEntry Entry => entry;
    public string Name => entry.Title.Name;
    public bool ShowMediaType { get; init; } = true;
    public string? Character { get; init; }
    public Visibility CharacterLine { get; init; } = Visibility.Collapsed;
    // Reserve the same height on every card, with unused space after the date.
    public int CharacterRow => Character == null ? 4 : 2;
    public Visibility Watched => entry.WasWatched ? Visibility.Visible : Visibility.Collapsed;
    public string LibraryMetadata
    {
        get
        {
            if (!ShowMediaType) return entry.Title.ReleaseInfo ?? "";
            var kind = entry.Title.CatalogType() switch
            {
                "movie" => UiStrings.Current[LabelKey.MediaMovie],
                "series" => UiStrings.Current[LabelKey.MediaSeries],
                _ => entry.File != null ? UiStrings.Current[LabelKey.WindowsLocalVideo] : entry.Title.ContentType
            };
            return string.IsNullOrWhiteSpace(entry.Title.ReleaseInfo) ? kind : $"{entry.Title.ReleaseInfo}  ·  {kind}";
        }
    }
    public string LibraryLabel
    {
        get
        {
            var label = Character == null ? Name : $"{Name}, {Character}";
            if (LibraryMetadata is { Length: > 0 } metadata) label += $", {metadata}";
            return entry.WasWatched ? $"{label}, {UiStrings.Current[LabelKey.LibraryWatchedFilterWatched]}" : label;
        }
    }
    public string EpisodeLabel => entry.NextEpisode is { } next
        ? UiStrings.Current.Format(LabelKey.ComposePlayerEpisodeCodeFull, next.Season, next.Number)
        : entry.Progress?.Session is { SeasonNumber: int s, EpisodeNumber: int e }
            ? UiStrings.Current.Format(LabelKey.ComposePlayerEpisodeCodeFull, s, e) : "";
    public string ContinuationSubtitle => EpisodeLabel.Length != 0 ? EpisodeLabel :
        entry.File != null ? UiStrings.Current[LabelKey.WindowsLocalVideo] : UiStrings.Current[LabelKey.MediaMovie];
    public Visibility HasSuggestion => entry.NextEpisode == null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility HasEpisode => EpisodeLabel.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string ContinuationName => $"{Name} {EpisodeLabel} · {Badge}";
    public string ContinuationInfo => EpisodeLabel.Length > 0 ? $"{EpisodeLabel}  ·  {Badge}" : Badge;
    public string Badge
    {
        get
        {
            if (entry.IsPremiere && entry.NextEpisode?.Released is { } premiere)
            {
                if (!entry.IsUpcoming) return UiStrings.Current[LabelKey.CwPremiere];
                var days = (premiere.ToLocalTime().Date - DateTime.Today).Days;
                return days switch
                {
                    <= 0 => UiStrings.Current[LabelKey.CwPremiereToday],
                    1 => UiStrings.Current[LabelKey.CwPremiereTomorrow],
                    _ => UiStrings.Current.Count(CountKey.CwPremiereInDays, days)
                };
            }
            if (entry.IsUpcoming && entry.NextEpisode?.Released is { } release)
                return release.ToLocalTime().ToString("MMM d", CultureInfo.CurrentCulture);
            if (entry.NextEpisode != null) return UiStrings.Current[LabelKey.HomeContinueWatchingUpNext];
            if (entry.Progress is not { DurationMs: > 0 } saved) return UiStrings.Current[LabelKey.ActionResume];
            var minutes = Math.Max(1, (saved.DurationMs - saved.ResumePosition(0)) / 60000);
            var remaining = minutes < 60 ? $"{minutes}m" : $"{minutes / 60}h {minutes % 60}m";
            return UiStrings.Current.Format(LabelKey.ComposePlayerChapterRemaining, remaining);
        }
    }
    public string? VideoPath => entry.File?.Path;
    public string? Cover => entry.Title.Poster ?? entry.CatalogPoster ?? entry.Title.Background ?? entry.CatalogBackdrop;
    public LandscapeArtwork Backdrop
    {
        get => field ??= new(entry.Title.Background, entry.Title.Poster, entry.CatalogBackdrop, entry.CatalogPoster);
    }
    public Visibility HasProgress => entry.CanResume && Percent > 0 ? Visibility.Visible : Visibility.Collapsed;
    // Imported checkpoints may specify a percentage before a stream duration is known.
    public double Percent => entry.HasNextUp || entry.Progress == null ? 0 : entry.Progress switch
    {
        { ProgressPercent: float value } => Math.Clamp(value, 0f, 100f),
        { DurationMs: > 0 } p => 100f * ((float)p.LastPositionMs / p.DurationMs),
        _ => 0
    };
    // Shelves can contain thousands of titles. Only selected cards need a featured display projection.
    public FeaturedCard Feature => field ??= new(this);
}

internal sealed partial class HomeViewModel(BrowseLibrary library, ProfileCatalog catalog, SavedLibraryService saved,
    ProfileSettingsService settings, IProfileSync? sync, NextUpResolver nextUp, IReadOnlyList<LibraryTitle> fixtures, AccountProfile? profile,
    string shelfName, TrackingService? tracking, EditCollections collections) : ObservableObject
{
    private readonly CancellationTokenSource lifetime = new();
    private int generation;
    private ProfileSyncCoordinator? coordinator;
    public event Action? ProfileRetired;
    internal ProfileNotices Notices => field ??= new(() => RequestSync(reconcile: true));
    public Visibility CanSync => sync == null ? Visibility.Collapsed : Visibility.Visible;
    public ProfileSettingsService Settings => settings;
    public TrackingService? Tracking => tracking;
    public EditCollections Collections => collections;
    public CollectionShelf[] Folders { get; private set; } = [];
    public void ProjectCollections(bool refreshResults = true)
    {
        Folders = collections.Current.Collections.SelectMany(group => group.Folders.Select(folder =>
            new CollectionShelf($"{group.Name} · {folder.Name}", folder.Resolve(source => source.Provider switch
            {
                "addon" => Catalogs.Where(row => row.Row.Request.Manifest == source.Id &&
                    row.Row.Request.Catalog.Id == source.CatalogId).SelectMany(row => row.Row.Titles),
                "tracking" => Tracked.Select(c => c.Entry.Title),
                _ => []
            }).Select(t => new TitleCard(new(t, null, null) { InLibrary = false })).ToArray(), $"folder-{folder.Id:N}")))
            .Where(row => row.Items.Length > 0).ToArray();
        RefreshFeaturedSource();
        OnPropertyChanged(nameof(Folders));
        if (refreshResults) RefreshVisibleSearch();
        OnPropertyChanged(nameof(Featured));
        NotifyLoadState();
        OnPropertyChanged(nameof(Populated));
    }
    public IReadOnlyList<TitleCard> Tracked { get; private set; } = [];
    public Visibility HasTracked => Tracked.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    public string TrackingName => tracking?.Source?.DisplayName() ?? "";

    public async void UpdateTracking(bool refresh = false)
    {
        if (tracking == null || Lifetime.IsCancellationRequested) return;
        try
        {
            await tracking.InitializeAsync(Lifetime);
            ProjectTracked();
            if (refresh && tracking.Source != null)
            {
                await tracking.RefreshAsync(Lifetime);
                ProjectTracked();
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is TrackingException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            if (!Lifetime.IsCancellationRequested) Error = "Tracking is unavailable. Retry in Settings.";
        }

        void ProjectTracked()
        {
            if (Lifetime.IsCancellationRequested) return;
            Tracked = tracking.Library.Select(t => new TitleCard(new(t, null, null) { InLibrary = false })).ToArray();
            OnPropertyChanged(nameof(Tracked));
            OnPropertyChanged(nameof(HasTracked));
            OnPropertyChanged(nameof(TrackingName));
            RefreshVisibleSearch();
            NotifyLoadState();
            OnPropertyChanged(nameof(Populated));
            if (Shelf.Count == 0) OnPropertyChanged(nameof(Featured));
        }
    }
    private IReadOnlyList<LibraryEntry> entries = [];
    private string search = "";
    internal string SearchText => search;
    private string error = "";
    private bool searching;
    public CancellationToken Lifetime => lifetime.Token;
    public string ProviderLabel => catalog.Installed.Count == 0 ? UiStrings.Current[LabelKey.AddonsSectionAddAddon] : UiStrings.Current[LabelKey.AddonsConfigure];

    public string ProfileName => string.IsNullOrWhiteSpace(profile?.Name) ? UiStrings.Current[LabelKey.WindowsGuest] : profile.Name;
    public string ProfileMenuLabel => $"{UiStrings.Current[LabelKey.WindowsProfileMenu]} · {ProfileName}";
    public string Initial => StringInfo.GetNextTextElement(ProfileName).ToUpperInvariant();
    public Visibility SignedIn => profile is null ? Visibility.Collapsed : Visibility.Visible;
    public string SignOutLabel => profile is null ? UiStrings.Current[LabelKey.WindowsBackToSignIn] : UiStrings.Current[LabelKey.SettingsAccountSignOut];
    public string ShelfName => shelfName;
    public FeaturedCard? Featured => (FeaturedItems.ElementAtOrDefault(SelectedIndex) ?? Tracked.FirstOrDefault() ??
        Folders.FirstOrDefault()?.Items.FirstOrDefault())?.Feature;
    public IReadOnlyList<LibraryEntry> Entries => entries;
    public int SelectedIndex { get; private set; }
    public IReadOnlyList<TitleCard> Shelf { get; private set; } = [];
    public IReadOnlyList<TitleCard> Saved { get; private set; } = [];
    public ContinuationLayout Layout { get; } = new();
    public ObservableCollection<ContinuationCard> Recent { get; private set; } = [];
    public ObservableCollection<ContinuationCard> Upcoming { get; private set; } = [];
    public IReadOnlyList<TitleCard> Results { get; private set; } = [];
    private bool HasContent => Featured != null || DownloadShelf != null;
    public Visibility Populated => HasContent ? Visibility.Visible : Visibility.Collapsed;
    private bool loadingProfile, loadingCatalogs, profileFailed, catalogFailed;
    public bool WaitingForTitles => (loadingProfile || loadingCatalogs) && !HasContent;
    public bool RefreshingTitles => (loadingProfile || loadingCatalogs) && HasContent;
    public Visibility Loading => WaitingForTitles ? Visibility.Visible : Visibility.Collapsed;
    public Visibility Refreshing => RefreshingTitles ? Visibility.Visible : Visibility.Collapsed;
    public Visibility LoadFailure => !HasContent && !WaitingForTitles && (profileFailed || catalogFailed)
        ? Visibility.Visible : Visibility.Collapsed;
    public Visibility Empty => !HasContent && !WaitingForTitles && LoadFailure == Visibility.Collapsed
        ? Visibility.Visible : Visibility.Collapsed;

    internal void BeginProfileLoad()
    {
        if (Error == UiStrings.Current[LabelKey.WindowsLoadTitlesFailed]) Error = "";
        loadingProfile = true;
        profileFailed = false;
        NotifyLoadState();
    }

    internal void EndProfileLoad(bool failed)
    {
        loadingProfile = false;
        profileFailed |= failed;
        NotifyLoadState();
    }

    private void NotifyLoadState()
    {
        OnPropertyChanged(nameof(WaitingForTitles));
        OnPropertyChanged(nameof(RefreshingTitles));
        OnPropertyChanged(nameof(Loading));
        OnPropertyChanged(nameof(Refreshing));
        OnPropertyChanged(nameof(LoadFailure));
        OnPropertyChanged(nameof(Empty));
    }

    internal async Task RetryTitlesAsync()
    {
        if (loadingProfile || loadingCatalogs) return;
        var restore = profileFailed;
        BeginProfileLoad();
        var failed = true;
        try
        {
            if (restore) await RestoreAsync();
            providers = null;
            await ReloadAsync();
            failed = false;
        }
        finally { EndProfileLoad(failed); }
    }
    public Visibility HasRecent => Recent.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility HasUpcoming => Upcoming.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility HasSaved => Saved.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility NoResults => Results.Count == 0 && !SearchBusy && SearchNotice == Visibility.Collapsed
        ? Visibility.Visible : Visibility.Collapsed;
    public string Error { get => error; set => SetProperty(ref error, value); }

    public void Cancel() => lifetime.Cancel();

    public void Select(int index)
    {
        if (index < 0 || index >= FeaturedItems.Count) return;
        SelectedIndex = index;
        OnPropertyChanged(nameof(Featured));
    }

    public async Task RestoreAsync()
    {
        UpdateTracking(refresh: true);
        try { await settings.LoadAsync(lifetime.Token); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Error = "Settings could not be loaded. Using defaults for this session.";
        }
        try { await collections.LoadAsync(Lifetime); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Error = "Collections couldn't be loaded on this PC.";
        }
        await RestorePersonalLibraryAsync();
        try { await catalog.RestoreAsync(lifetime.Token); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or StreamDiscoveryException)
        {
            profileFailed = true;
            if (Featured != null) Error = UiStrings.Current[LabelKey.WindowsLoadTitlesFailed];
        }
    }

    public async Task ReloadAsync(bool preserveBanner = false)
    {
        var request = ++generation;
        var updated = await library.LoadProfileAsync(catalog, saved, fixtures, lifetime.Token);
        if (lifetime.IsCancellationRequested || generation != request) return;
        entries = updated;
        RefreshLibraryOptions();
        var cards = Cards(entries);
        if (preserveBanner && Featured is { } visible && visible.Entry.File == null)
        {
            var index = Array.FindIndex(cards, card => card.Entry.Title.CatalogKey() == visible.Entry.Title.CatalogKey());
            if (index >= 0 && index != SelectedIndex && SelectedIndex < cards.Length)
                (cards[index], cards[SelectedIndex]) = (cards[SelectedIndex], cards[index]);
        }
        Shelf = cards;
        resumes = LibraryQuery.ContinueWatching(entries);
        SelectedIndex = Math.Clamp(SelectedIndex, 0, Math.Min(7, Math.Max(0, entries.Count - 1)));
        RefreshCatalogs();
        ProjectCollections();
        ApplySettings();
    }

    public void ApplySettings()
    {
        ProjectSaved();
        RefreshFeaturedSource();
        RefreshDownloads();
        Results = Filter();
        RefreshNextUp();
        OnPropertyChanged(string.Empty);
    }

    public bool CanEdit(LibraryEntry entry) => !fixtures.Any(item => ReferenceEquals(item, entry.Title));

    public LibraryEntry? ResumeEntry(ResumeTarget target)
    {
        if (!Settings.Current.ResumePromptOnLaunch || Lifetime.IsCancellationRequested) return null;
        if (target.Identity.Season != null && suggestions.TryGetValue(target.Identity.ContentId, out var next))
            return target.Matches(next) ? next : null;
        return entries.FirstOrDefault(target.Matches);
    }

    public LibraryEntry? Find(LibraryEntry selected)
    {
        if (selected.File is { } file) return entries.FirstOrDefault(entry => entry.File?.Matches(file.Path) == true);
        var key = selected.Title.CatalogKey();
        if (key == null)
            return entries.FirstOrDefault(entry => entry.File == null && entry.Title.CatalogKey() == null &&
                entry.Title.ContentId == selected.Title.ContentId);
        if (key is ("series", _) && suggestions.TryGetValue(selected.Title.ContentId, out var next)) return next;
        return entries.FirstOrDefault(entry => entry.File == null && entry.Title.CatalogKey() == key);
    }

    public async Task SetSavedAsync(LibraryEntry entry, bool keep)
    {
        if (!CanEdit(entry)) return;
        if (keep) await saved.AddAsync(entry.Title, lifetime.Token);
        else await saved.RemoveAsync(entry.Title.ContentId, lifetime.Token);
        await ReloadAsync();
        RequestSync(ProfileResources.Library);
    }

    public Task WhenIdleAsync() => coordinator?.WhenIdleAsync() ?? Task.CompletedTask;

    public async void RequestSync(ProfileResources resources = ProfileResources.All, bool reconcile = false)
    {
        if (sync == null || lifetime.IsCancellationRequested || (reconcile && Notices.Syncing)) return;
        if (reconcile) Notices.BeginSync();
        try
        {
            coordinator ??= new(sync, lifetime.Token, TimeProvider.System);
            var result = reconcile ? await coordinator.RequestManualAsync(resources) : await coordinator.RequestAsync(resources);
            if (lifetime.IsCancellationRequested) return;
            if (result == null)
            {
                if (reconcile) Notices.CancelSync();
                return;
            }
            if (result.ProfileRetired)
            {
                if (reconcile) Notices.CancelSync();
                ProfileRetired?.Invoke();
                return;
            }
            Notices.EndSync(result.Failed, reconcile);
            if ((result.Changed & (ProfileResources.Library | ProfileResources.History)) != 0) await ReloadAsync();
            else if (result.Changed.HasFlag(ProfileResources.Preferences)) ApplySettings();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            if (!lifetime.IsCancellationRequested) Notices.EndSync(resources, reconcile);
        }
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
        var refreshProviders = searching || enabled;
        searching = enabled;
        search = query;
        if (refreshProviders) SearchProviders();
        FilterResults();
    }

    private IReadOnlyList<TitleCard> Filter()
    {
        if (!searching) return LibraryCards();
        var cards = HasQuery ? SearchCards() : DiscoverCards();
        return cards as ObservableCollection<TitleCard> ?? new ObservableCollection<TitleCard>(cards);
    }

    private void FilterResults()
    {
        Results = Filter();
        OnPropertyChanged(nameof(Results));
        OnPropertyChanged(nameof(NoResults));
        OnPropertyChanged(nameof(SearchScope));
        OnPropertyChanged(nameof(ShowSearchScope));
    }

    private static TitleCard[] Cards(IReadOnlyList<LibraryEntry> items) =>
        items.Select(item => new TitleCard(item)).ToArray();
}
