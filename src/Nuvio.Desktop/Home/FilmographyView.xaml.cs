using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Details;
using Nuvio.Application.Localization;
using Nuvio.Desktop.Artwork;
using Nuvio.Desktop.Details;
using Nuvio.Domain.Accounts;
using global::Windows.System;

namespace Nuvio.Desktop.Home;

internal sealed record FilmographyGroup(string Label, TitleCard[] Items)
{
    public int Count => Items.Length;
}

public sealed partial class FilmographyView : UserControl, IBackTarget, ITitleBarSearch
{
    private readonly DetailService service;
    private readonly LibraryTitle origin;
    private readonly Task<DetailResult> identities;
    private readonly CreditItem person;
    private readonly CancellationTokenSource lifetime = new();
    private readonly CollectionViewSource sections = new()
    {
        IsSourceGrouped = true,
        ItemsPath = new PropertyPath(nameof(FilmographyGroup.Items))
    };
    private TitleCard[]? titles;
    private bool showCharacters;
    private ChoiceButton selected;

    internal FilmographyView(HomeView home, DetailService service, LibraryTitle origin,
        Task<DetailResult> identities, CreditItem person, int? accent)
    {
        InitializeComponent();
        this.service = service;
        this.origin = origin;
        this.identities = identities;
        this.person = person;
        Accent = accent;
        Glow.Background = ArtworkGlow.LightBrush(.08, 0, .88, .64, accent ?? 0x785EB4, 76);
        Identity.DataContext = person;
        UpdateContext();
        person.PropertyChanged += PersonChanged;
        selected = All;
        home.ConfigureFilmography(Titles);
        Titles.SizeChanged += (_, args) =>
        {
            if (args.NewSize.Width != args.PreviousSize.Width) SizeTitles();
        };
        AutomationProperties.SetName(Titles, person.Name);
        SetFilters();
    }

    internal int? Accent { get; }
    internal event Action? BackRequested;
    internal event Action<LibraryTitle>? TitleRequested;
    public string SearchText { get; private set; } = "";
    public string SearchPlaceholder => ITitleBarSearch.Placeholder(person.Name);

    private void PersonChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(CreditItem.Role)) UpdateContext();
    }

    private void UpdateContext() => Context.Text = person.Role.Length == 0
        ? origin.Name : $"{person.Role}   ·   {origin.Name}";

    public void Search(string text)
    {
        SearchText = text;
        Filter();
    }

    public void SubmitSearch()
    {
        if (Titles.Items.Count > 0) Titles.Focus(FocusState.Keyboard);
    }

    private void Leave(object sender, RoutedEventArgs args)
    {
        person.PropertyChanged -= PersonChanged;
        lifetime.Cancel();
        lifetime.Dispose();
    }

    private async void Open(object sender, RoutedEventArgs args)
    {
        selected.Focus(FocusState.Programmatic);
        var ct = lifetime.Token;
        ShowStatus(UiStrings.Current[LabelKey.WindowsLoadingTitles], busy: true);
        try
        {
            // An early click shares the title's in-flight cast lookup, including any resolved namesakes.
            var credits = await identities.WaitAsync(ct);
            var results = await service.FilmographyAsync(credits, person.Name, ct);
            if (ct.IsCancellationRequested) return;
            if (results == null)
            {
                ShowStatus(UiStrings.Current[LabelKey.WindowsLoadTitlesFailed], retry: true);
                return;
            }
            Attribution.Inlines.Clear();
            Attribution.Text = results.FromTmdb ? "This product uses the TMDB API but is not endorsed or certified by TMDB." : "";
            Attribution.Visibility = results.FromTmdb ? Visibility.Visible : Visibility.Collapsed;
            if (results.Credits.FirstOrDefault(c => c.WikipediaPageId != null)?.WikipediaPageId is > 0 and var pageId)
                CreditAttribution.AppendWikipedia(Attribution, pageId);
            showCharacters = results.Credits.Any(credit => credit.Character != null);
            titles = results.Credits.Select(credit => new TitleCard(new(credit.Title, null, null) { InLibrary = false })
            {
                ShowMediaType = false,
                Character = credit.Character,
                CharacterLine = showCharacters ? Visibility.Visible : Visibility.Collapsed
            }).ToArray();
            Busy.IsActive = false;
            SetFilters();
            Filter();
            SizeTitles();
            if (titles.Length > 0) DesktopMotion.Reveal(Titles);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    // Switching between grouped and flat sources can replace the panel at the same width.
    private void PanelLoaded(object sender, RoutedEventArgs args) => SizeTitles();

    private void SizeTitles()
    {
        if (Titles.ItemsPanelRoot is ItemsWrapGrid panel) HomeView.SizePosters(Titles, panel, showCharacters);
    }

    private void SetFilters()
    {
        Set(All, LabelKey.LibraryWatchedFilterAll, titles?.Length);
        Set(Movies, LabelKey.MediaMovies, titles?.Count(card => card.Entry.Title.CatalogType() == "movie"));
        Set(Series, LabelKey.MediaSeries, titles?.Count(card => card.Entry.Title.CatalogType() == "series"));

        void Set(ChoiceButton button, LabelKey key, int? count)
        {
            var label = UiStrings.Current[key];
            if (count != null) label += $"  {count}";
            button.Content = label;
            button.SetSelection(button == selected, label);
            button.Background = (Brush)App.Current.Resources[button.Selected ? "CinematicAccent" : "FieldSurface"];
            button.Foreground = (Brush)App.Current.Resources[button.Selected ? "CinematicInk" : "PrimaryText"];
        }
    }

    private void Choose(object sender, RoutedEventArgs args)
    {
        if (ReferenceEquals(sender, selected)) return;
        selected = (ChoiceButton)sender;
        SetFilters();
        Filter();
    }

    private void Filter()
    {
        if (titles == null || Busy.IsActive) return;
        var type = selected == Movies ? "movie" : selected == Series ? "series" : null;
        var query = SearchText.Trim();
        var matches = titles.Where(card => (type == null || card.Entry.Title.CatalogType() == type) &&
            card.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        if (selected == All)
        {
            // The service orders credits newest first. Keep that order within each section.
            var byType = matches.ToLookup(card => card.Entry.Title.CatalogType());
            var groups = new List<FilmographyGroup>(2);
            if (byType.Contains("movie")) groups.Add(new(UiStrings.Current[LabelKey.MediaMovies], byType["movie"].ToArray()));
            if (byType.Contains("series")) groups.Add(new(UiStrings.Current[LabelKey.MediaSeries], byType["series"].ToArray()));
            sections.Source = groups;
            Titles.ItemsSource = sections.View;
        }
        else
        {
            Titles.ItemsSource = matches;
            if (matches.Length > 0) Titles.ScrollIntoView(matches[0], ScrollIntoViewAlignment.Leading);
        }
        ShowStatus(matches.Length > 0 ? "" : UiStrings.Current[LabelKey.CatalogEmptyTitle], retry: titles.Length == 0);
    }

    private void ShowStatus(string text, bool busy = false, bool retry = false)
    {
        Busy.IsActive = busy;
        Busy.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        Status.Text = text;
        Retry.Visibility = retry ? Visibility.Visible : Visibility.Collapsed;
        Message.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void OpenTitle(object sender, ItemClickEventArgs args)
    {
        if (Opening.IsIndeterminate || args.ClickedItem is not TitleCard card) return;
        var ct = lifetime.Token;
        Opening.IsIndeterminate = true;
        Opening.Visibility = Visibility.Visible;
        try
        {
            var title = await service.FilmographyTitleAsync(origin, card.Entry.Title, ct);
            if (!ct.IsCancellationRequested) TitleRequested?.Invoke(title);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally
        {
            Opening.IsIndeterminate = false;
            Opening.Visibility = Visibility.Collapsed;
        }
    }

    private void Resize(object sender, SizeChangedEventArgs args)
    {
        var gutter = DesignMetrics.PageGutter(args.NewSize.Width);
        var compact = args.NewSize.Width < 540 || args.NewSize.Height < 510;
        Layout.Padding = new Thickness(gutter, compact ? 10 : 24, gutter, 0);
        Portrait.Width = Portrait.Height = compact ? 60 : 96;
        PersonName.FontSize = DesignMetrics.Size(compact ? "CompactPageHeadingSize" : "CatalogHeadingSize");
        Layout.RowSpacing = compact ? 8 : 16;
    }

    public void GoBack() => BackRequested?.Invoke();

    private void Navigate(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key is not (VirtualKey.Escape or VirtualKey.Back or VirtualKey.GoBack or VirtualKey.GamepadB)) return;
        args.Handled = true;
        if (!args.KeyStatus.WasKeyDown) GoBack();
    }

    private void MouseBack(object sender, PointerRoutedEventArgs args)
    {
        if (!args.GetCurrentPoint(this).Properties.IsXButton1Pressed) return;
        args.Handled = true;
        GoBack();
    }
}
