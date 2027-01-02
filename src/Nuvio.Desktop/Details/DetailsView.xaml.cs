using System.Globalization;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Details;
using Nuvio.Application.Library;
using Nuvio.Application.Localization;
using Nuvio.Desktop.Artwork;
using Nuvio.Desktop.Streams;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Settings;
using Nuvio.Windows.Artwork;
using global::Windows.System;
using global::Windows.UI.Core;

namespace Nuvio.Desktop.Details;

public sealed partial class DetailsView : UserControl, IBackTarget, ITitleBarSearch
{
    private readonly bool _local;
    private readonly bool editable;
    private readonly SolidColorBrush scrim = (SolidColorBrush)App.Current.Resources["BackdropScrim"];
    private long colorCallback;
    private int backdropVersion;
    internal int? BackdropAccent { get; private set; }
    internal event Action? BackdropAccentChanged;
    private string metadata = "";
    private bool _expanded;
    private bool needsProvider;
    private Button[] availableActions = [];
    private Button? SingleAction => availableActions is [var only] ? only : null;

    public event EventHandler? BackRequested;
    public event EventHandler? PlayRequested;
    public event EventHandler? SourcesRequested;
    public event EventHandler? SaveRequested;
    public event Action<bool>? WatchedRequested;
    public event Action<bool>? HiddenRequested;
    internal LibraryEntry Entry { get; private set; }
    internal ImageSource? TitleLogo => scrim.Color.A == 0 ? TitleArtwork.Picture : null;
    internal event Action<ImageSource?>? TitleLogoChanged;

    internal DetailsView(LibraryEntry entry, bool editable, DetailService? service = null, ProfileSettings? preferences = null)
    {
        InitializeComponent();
        Entry = entry;
        this.editable = editable;
        _local = entry.File != null;
        Backdrop.VideoPath = entry.File?.Path;
        this.service = service;
        this.preferences = preferences ?? new();
        ApplyLayoutPreset();
        if (entry.Title.CatalogType() == "series") TrackEpisodeHover();
        Backdrop.PictureChanged += RevealBackdrop;
        if (CanReadDetails)
        {
            UpdateSupplementGradient(false);
            Backdrop.PictureChanged += UpdateSupplementGradient;
        }
        TitleArtwork.LoadWith(this);
        TitleArtwork.PictureChanged += _ => UpdateArtworkVisibility();
        Synopsis.IsTextTrimmedChanged += (_, _) => RefreshExpandButton();
        ApplyTitle();
        Unloaded += (_, _) =>
        {
            scrim.UnregisterPropertyChangedCallback(SolidColorBrush.ColorProperty, colorCallback);
            StopLoading();
            StopMotion();
        };
    }

    private void ApplyTitle(LibraryTitle? details = null)
    {
        // Keep the catalog fallback in the view so it never enters the synced title or the details cache.
        var preview = Entry.Preview();
        var title = details?.FillPreview(preview) ?? preview;
        Heading.Text = title.Name;
        var landscape = new LandscapeArtwork(title.Background, title.Poster, Entry.CatalogBackdrop, Entry.CatalogPoster);
        if (Backdrop.Landscape != landscape) Backdrop.Landscape = landscape;
        TitleArtwork.SourcePath = _local ? null : ResolveLogo(title, preview, landscape);
        TitleArtwork.Visibility = Show(CanReadDetails || TitleArtwork.SourcePath != null || TitleArtwork.UserImage != null);
        string? year = title.ReleaseInfo?.Trim() is { Length: >= 4 } release ? release[..4] : null;
        Metadata.Text = string.Join("    ", new[] { year, title.Runtime }.Where(value => value != null));
        if (Metadata.Text.Length == 0)
        {
            Metadata.Text = title.CatalogType() switch
            {
                "movie" => UiStrings.Current[LabelKey.MediaMovie],
                "series" => UiStrings.Current[LabelKey.MediaSeries],
                _ => title.ContentType
            };
        }
        if (title.ImdbRating is > 0 and <= 10) ShowImdbRating(title.ImdbRating.Value);

        Genres.Text = string.Join(" • ", title.Genres.Where(g => !string.IsNullOrWhiteSpace(g)).Take(4));
        Genres.Visibility = Show(Genres.Text.Length > 0);
        Synopsis.Text = title.Description?.Trim() ?? "";
        Synopsis.Visibility = Show(Synopsis.Text.Length > 0);

        metadata = Metadata.Text;
        UpdateEntry(Entry);
    }

    private void ShowImdbRating(float score)
    {
        RatingValue.Text = score.ToString("0.0", CultureInfo.InvariantCulture);
        ShowRating(Rating, true);
    }

    private static string? ResolveLogo(LibraryTitle title, LibraryTitle preview, LandscapeArtwork landscape)
    {
        if (!string.IsNullOrWhiteSpace(title.Logo)) return title.Logo;
        if (ReferenceEquals(title, preview)) return landscape.TitleLogo;
        if (title.CatalogKey() is not { } key || key != preview.CatalogKey())
            return new LandscapeArtwork(title.Background, title.Poster).TitleLogo;
        // FillPreview merges explicit logos but keeps the provider's poster and background unchanged.
        return landscape.TitleLogo ?? new LandscapeArtwork(preview.Background, preview.Poster).TitleLogo;
    }

    private async void UpdateSupplementGradient(bool ready)
    {
        // A metadata refresh can replace the backdrop while its thumbnail is being sampled.
        var version = ++backdropVersion;
        var palette = ready ? await Backdrop.SamplePaletteAsync() : null;
        if (version != backdropVersion) return;

        BackdropAccent = palette?.Primary;
        BackdropAccentChanged?.Invoke();
        var colors = palette ?? new ArtworkPalette(0x607EAC, 0x876BAC);
        PrimaryGlow.Background = ArtworkGlow.LightBrush(.85, .84, .78, .84, colors.Primary, 100);
        SecondaryGlow.Background = ArtworkGlow.LightBrush(.06, .9, .72, .9, colors.Secondary, 66);
    }

    private void UpdateArtworkVisibility()
    {
        SupplementGradient.Opacity = scrim.Color.A == 0 ? 1 : 0;
        // Keep the text as the accessible heading and measure both states so a late logo never moves the actions.
        var logo = TitleLogo;
        Heading.Opacity = logo == null ? 1 : 0;
        TitleArtwork.Opacity = logo == null ? 0 : 1;
        TitleLogoChanged?.Invoke(logo);
    }

    internal void UpdateEntry(LibraryEntry entry)
    {
        var focused = IsLoaded ? FocusManager.GetFocusedElement(XamlRoot) as Button : null;
        var focusState = focused?.FocusState ?? FocusState.Unfocused;
        var hadActionFocus = focused != null && (focused == More || availableActions.Contains(focused));
        Entry = entry;
        Metadata.Text = metadata;
        var labels = new PlaybackLabels(entry);
        Save.Visibility = editable ? Visibility.Visible : Visibility.Collapsed;
        Watched.Visibility = labels.IsSeries ? Visibility.Collapsed : Visibility.Visible;
        var canHide = entry.CanToggleHistory || entry.HasNextUp;
        History.Visibility = canHide ? Visibility.Visible : Visibility.Collapsed;
        // Save stays directly reachable beside playback. The remaining actions expand after More.
        var visible = new[] { History, Watched, ChooseArtwork, Save }
            .Where(button => button.Visibility == Visibility.Visible).ToArray();
        ActionGroup.Visibility = Show(visible.Length > 0);
        More.Visibility = Show(visible.Length > 1);
        if (!availableActions.SequenceEqual(visible))
        {
            availableActions = visible;
            if (visible.Length <= 1) actionsOpen = false;
            StopActionMotion();
            UpdateMoreLabel();
        }
        SetAction(Watched, WatchIcon, entry.WasWatched, UiStrings.Current[LabelKey.HeroMarkWatched], UiStrings.Current[LabelKey.HeroMarkUnwatched], "\uECCA", "\uE930");
        SetAction(History, HistoryIcon, IsHidden, UiStrings.Current[LabelKey.WindowsHideHistory],
            UiStrings.Current[LabelKey.WindowsRestoreHistory], "\uED1A", "\uE7B3");
        SetAction(Save, SaveIcon, entry.InLibrary, UiStrings.Current[LabelKey.HeroAddToLibrary], UiStrings.Current[LabelKey.HeroRemoveFromLibrary],
            (string)App.Current.Resources["LibraryAddGlyph"], (string)App.Current.Resources["LibrarySavedGlyph"]);
        AutomationProperties.SetItemStatus(Save, entry.InLibrary ? UiStrings.Current[LabelKey.ActionSaved] : "");
        SaveText.Text = UiStrings.Current[entry.InLibrary ? LabelKey.ActionSaved : LabelKey.HeroAddToLibrary];
        Unavailable.Visibility = labels.CanOpen ? Visibility.Collapsed : Visibility.Visible;
        RemoveUnavailable.Visibility = Show(!labels.CanOpen && editable && entry.InLibrary);
        if (entry.File != null)
        {
            var extension = Path.GetExtension(entry.File.Path).TrimStart('.').ToUpperInvariant();
            Metadata.Text = $"{UiStrings.Current[LabelKey.WindowsLocalVideo]}    {extension}";
            if (entry.Progress is { DurationMs: > 0 } stored)
                Metadata.Text += $"    {PlaybackLabels.Clock(stored.DurationMs)}";
        }
        if (entry.WasWatched && !labels.IsSeries) Metadata.Text += "    " + UiStrings.Current[LabelKey.EpisodesCdWatched];
        UpdatePlayLabel(labels);
        if (hadActionFocus && focusState != FocusState.Unfocused && focused?.FocusState == FocusState.Unfocused)
            FocusSecondaryAction(focusState);
        PopulateEpisodes();
    }

    internal void SetNeedsProvider(bool needed)
    {
        needsProvider = needed;
        UpdatePlayLabel(new PlaybackLabels(Entry));
    }

    private void UpdatePlayLabel(PlaybackLabels labels)
    {
        // Episode cards open sources directly. Keep a setup route if there are no cards.
        var connect = needsProvider && !_local && labels.CanOpen &&
            (!labels.IsSeries || labels.ResumeEpisode == null && titleDetails is { Episodes.Length: 0 });
        PlayText.Text = connect ? UiStrings.Current[LabelKey.WindowsConnectToPlay] : labels.Action;
        Play.Visibility = Show(PlayText.Text.Length != 0);
        Actions.Visibility = Show(labels.CanOpen && (Play.Visibility == Visibility.Visible || availableActions.Length > 0));
        AutomationProperties.SetName(Play, PlayText.Text);
        ToolTipService.SetToolTip(Play, PlayText.Text);
        ArrangeActions();
    }

    internal void FocusPrimaryAction()
    {
        if (Actions.Visibility == Visibility.Visible && Play.Visibility == Visibility.Visible)
            Play.Focus(FocusState.Programmatic);
        else FocusSecondaryAction(FocusState.Programmatic);
    }

    private void FocusSecondaryAction(FocusState state)
    {
        if (Actions.Visibility == Visibility.Visible && availableActions.Length > 0)
            (SingleAction ?? More).Focus(state);
        else if (Actions.Visibility == Visibility.Visible) Play.Focus(state);
        else if (TrailerControls.Visibility == Visibility.Visible) TrailerToggle.Focus(state);
        else Focus(state);
    }

    private async void ViewLoaded(object sender, RoutedEventArgs args)
    {
        colorCallback = scrim.RegisterPropertyChangedCallback(SolidColorBrush.ColorProperty, (_, _) => UpdateArtworkVisibility());
        UpdateArtworkVisibility();
        FocusPrimaryAction();
        if (!metadataShown)
        {
            metadataShown = true;
            DesktopMotion.Reveal(Info);
        }
        await LoadDetailsAsync(false);
    }

    private bool Compact => preferences.DetailsLayout == DetailsLayout.Compact;
    private int EpisodeSummaryLines => Compact ? 1 : 3;

    internal void ApplyPreferences(ProfileSettings settings)
    {
        var previous = preferences;
        preferences = settings;
        if (previous.DetailsLayout != settings.DetailsLayout)
        {
            StopActionMotion();
            ApplyLayoutPreset();
            SizePage(ActualWidth, ActualHeight);
            SizeHero(PageScroll.ActualHeight);
        }
        if (previous.BlurNextUp != settings.BlurNextUp)
        {
            Reveal.Visibility = Show(settings.BlurNextUp);
            Reveal.IsChecked = false;
            PopulateEpisodes();
        }
    }

    private void ApplyLayoutPreset()
    {
        BottomShade.StartPoint = new(0, Compact ? 0 : .2);
        SupplementFade.EndPoint = new(0, Compact ? 280 : 160);
        PositionGradient();
        Play.Style = (Style)Resources[Compact ? "CompactPlay" : "CinematicPlay"];
        Facts.Margin = new Thickness(0, Compact ? 12 : 20, 0, 0);
        Genres.Margin = new Thickness(0, Compact ? 6 : 12, 0, 0);
        Synopsis.Margin = new Thickness(0, Compact ? 10 : 16, 0, 0);
        Supplement.Spacing = Compact ? DesignMetrics.Size("SpaceM") : DesignMetrics.Size("SpaceXL");
        EpisodeGrid.MinRowSpacing = Compact ? 14 : 20;
        foreach (var row in displayedRows) row.SummaryLines = EpisodeSummaryLines;
    }

    private void UpdateLayoutMetrics(object sender, SizeChangedEventArgs args) =>
        SizePage(args.NewSize.Width, args.NewSize.Height);

    private void SizePage(double width, double height)
    {
        var inset = DesignMetrics.PageGutter(width);
        double available = Math.Max(0, width - 2 * inset);
        Info.Margin = new Thickness(inset, 0, inset, Compact ? 12 : height < 500 || HasEpisodeSection ? 16 : 40);
        var infoLimit = Compact ? 760 - inset - 32 : Math.Clamp(width * .48, 560, 700);
        Info.Width = Math.Min(available, infoLimit);
        // Scale the shade with the copy on wide screens, keeping the far side of the artwork clear.
        SideShade.EndPoint = new(Compact || width == 0 ? 1 : Math.Clamp((Info.Width + inset) * 1.8 / width, .7, 1), 0);
        TitleArtwork.Width = Info.Width * .74;
        TitleArtwork.Height = Math.Min(height < 460 ? 56 : Compact ? 80 : 120, TitleArtwork.Width / 3);
        ArrangeActions();
        Heading.FontSize = Math.Clamp(width / 16, 32, DesignMetrics.MediaHeadingSize);
        Heading.LineHeight = Heading.FontSize * 52 / 48;
        Supplement.Padding = new Thickness(inset, Compact ? 8 : 14, inset, 40);
        Reveal.MaxWidth = available;
        SizeEpisodes(available);
    }

    private void ArrangeActions()
    {
        var noPlayback = Play.Visibility == Visibility.Collapsed;
        var libraryPill = noPlayback && SingleAction == Save;
        var hasTrailer = TrailerControls.Visibility == Visibility.Visible;
        var hasActions = Actions.Visibility == Visibility.Visible;
        CommandRow.Visibility = Show(hasActions || hasTrailer);
        var trailerWidth = 0d;
        if (hasTrailer)
        {
            TrailerToggle.MaxWidth = double.IsFinite(Info.Width)
                ? Math.Max(0, Info.Width - GroupInsets(TrailerControls)) : double.PositiveInfinity;
            TrailerControls.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            trailerWidth = Math.Ceiling(TrailerControls.DesiredSize.Width) + CommandRow.Spacing;
        }
        Actions.MinHeight = hasTrailer ? TrailerControls.DesiredSize.Height : 0;
        var remaining = Info.Width - trailerWidth;
        // Compact can share the facts row when there is room for either library label.
        // Cinematic always keeps the actions together below the synopsis.
        var inline = Compact && noPlayback && (!(libraryPill || hasTrailer) || remaining >= 340);
        Save.Style = libraryPill ? (Style)Resources[Compact ? "LibraryPill" : "LibraryHeroPill"] : More.Style;
        if (SaveText.Visibility != Show(libraryPill))
        {
            SaveText.Visibility = Show(libraryPill);
            SaveIcon.FontSize = libraryPill ? 16 : 20;
        }
        Save.MaxWidth = libraryPill && double.IsFinite(Info.Width)
            ? inline ? remaining / 2 - CommandRow.Spacing : Info.Width
            : double.PositiveInfinity;

        // Keep the main action at its intrinsic width. On narrow windows the extra
        // commands expand into a second line inside the same glass group.
        var budget = Math.Min(520, remaining >= 240 ? remaining : Info.Width);
        Actions.MaxWidth = !noPlayback && double.IsFinite(budget) ? budget : double.PositiveInfinity;
        var wrap = !noPlayback && More.Visibility == Visibility.Visible && budget < 480;
        if (wrap != (Grid.GetRow(SecondaryActions) == 1)) StopActionMotion();
        Grid.SetRow(SecondaryActions, wrap ? 1 : 0);
        Grid.SetColumn(SecondaryActions, wrap ? 0 : 2);
        Grid.SetColumnSpan(SecondaryActions, wrap ? 3 : 1);
        ActionGroup.Style = libraryPill ? null : DesignMetrics.Style("SplitControlGroup");
        ActionGroup.Margin = noPlayback ? default : new Thickness(CommandRow.Spacing, 0, 0, 0);

        // Measure the translated pill, or reserve all reachable icons so opening More
        // never reflows the title facts.
        var commands = availableActions.Length + (More.Visibility == Visibility.Visible ? 1 : 0);
        var actionWidth = commands == 0 ? 0 : commands * More.Width + GroupInsets(ActionGroup);
        if (inline && libraryPill)
        {
            Save.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            actionWidth = Save.DesiredSize.Width;
        }
        Facts.MaxWidth = Genres.MaxWidth = inline && double.IsFinite(Info.Width) && (commands > 0 || hasTrailer)
            ? Math.Max(0, remaining - actionWidth - CommandRow.Spacing) : double.PositiveInfinity;
        Grid.SetColumnSpan(Facts, inline ? 1 : 2);
        Grid.SetColumnSpan(Genres, inline ? 1 : 2);
        Grid.SetRow(CommandRow, inline ? 1 : 5);
        Grid.SetRowSpan(CommandRow, inline ? 2 : 1);
        Grid.SetColumn(CommandRow, inline ? 1 : 0);
        Grid.SetColumnSpan(CommandRow, inline ? 1 : 2);
        CommandRow.Margin = new Thickness(inline ? CommandRow.Spacing : 0,
            inline ? Facts.Margin.Top : Compact ? 12 : 28, 0, 0);

        static double GroupInsets(Border group) =>
            group.Padding.Left + group.Padding.Right + group.BorderThickness.Left + group.BorderThickness.Right;
    }

    private bool HasEpisodeSection => CanReadDetails && Entry.Title.CatalogType() == "series";

    private void ViewportChanged(object sender, SizeChangedEventArgs args) => SizeHero(args.NewSize.Height);

    // These are minimums. A translated title, larger type or an expanded synopsis can grow the hero.
    private void SizeHero(double height)
    {
        if (HasEpisodeSection)
        {
            // Leave room for the season picker and the first row, even on shorter displays.
            Hero.MinHeight = Compact ? Math.Min(320, height * .40)
                : Math.Clamp(height - 200, height * .50, height * .68);
        }
        else
        {
            Hero.MinHeight = Compact ? height * .60 : Math.Max(0, height - (CanReadDetails ? 82 : 0));
        }
    }

    private void RefreshExpandButton() =>
        Expand.Visibility = _expanded || Synopsis.IsTextTrimmed ? Visibility.Visible : Visibility.Collapsed;

    private void ToggleSynopsis(object sender, RoutedEventArgs args)
    {
        _expanded = !_expanded;
        ExpandText.Text = UiStrings.Current[_expanded ? LabelKey.DetailsShowLess : LabelKey.DetailsShowMore];
        AnimateSynopsis();
        RefreshExpandButton();
    }

    public void GoBack() => BackRequested?.Invoke(this, EventArgs.Empty);

    private void NavigateBack(object sender, KeyRoutedEventArgs args)
    {
        bool altLeft = args.Key == VirtualKey.Left &&
            InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu).HasFlag(CoreVirtualKeyStates.Down);
        if (!altLeft && args.Key is not (VirtualKey.Back or VirtualKey.GoBack or VirtualKey.Escape or VirtualKey.GamepadB))
            return;
        args.Handled = true;
        if (args.KeyStatus.WasKeyDown) return;
        if (args.Key == VirtualKey.Escape && actionsOpen) CloseActions();
        else GoBack();
    }

    private void HandleMouseButton(object sender, PointerRoutedEventArgs args)
    {
        if (!args.GetCurrentPoint(this).Properties.IsXButton1Pressed) return;
        args.Handled = true;
        GoBack();
    }

    private void StartPlayback(object sender, RoutedEventArgs args)
    {
        if (_local) PlayRequested?.Invoke(this, EventArgs.Empty);
        else SourcesRequested?.Invoke(this, EventArgs.Empty);
    }

    private void ToggleSaved(object sender, RoutedEventArgs args) => SaveRequested?.Invoke(this, EventArgs.Empty);
    private void ToggleWatched(object sender, RoutedEventArgs args) => WatchedRequested?.Invoke(!Entry.WasWatched);
    private bool IsHidden => Entry.HasNextUp ? Entry.NextUpHidden : Entry.Progress?.HistoryOnly == true;
    private void ToggleHistory(object sender, RoutedEventArgs args) => HiddenRequested?.Invoke(!IsHidden);

    internal void EnableArtwork(Action edit, Nuvio.Domain.Library.TitleArtworkChoice? current)
    {
        ChooseArtwork.Click += (_, _) => edit();
        ChooseArtwork.Visibility = Visibility.Visible;
        SetArtwork(current);
        UpdateEntry(Entry);
    }

    internal void SetArtwork(Nuvio.Domain.Library.TitleArtworkChoice? choice)
    {
        Backdrop.UserImage = choice?.Backdrop;
        TitleArtwork.UserImage = choice?.Logo;
        TitleArtwork.Visibility = Show(CanReadDetails || TitleArtwork.SourcePath != null || TitleArtwork.UserImage != null);
    }

    private void MoreActions(object sender, RoutedEventArgs args)
    {
        if (availableActions.Length < 2) return;
        actionsOpen = !actionsOpen;
        AnimateActions();
        UpdateMoreLabel();
        if (actionsOpen && More.FocusState == FocusState.Keyboard)
            availableActions[0].Focus(FocusState.Keyboard);
    }

    private void UpdateMoreLabel() => SetAction(More, MoreIcon, actionsOpen,
        UiStrings.Current[LabelKey.DetailsActionsMenuLabel], UiStrings.Current[LabelKey.WindowsCloseActions], "\uE712", "\uE712");

    private void CloseActions()
    {
        More.Focus(FocusState.Keyboard);
        MoreActions(More, new());
    }

    private void SetAction(Button button, FontIcon icon, bool active, string label, string activeLabel,
        string glyph, string activeGlyph)
    {
        var name = active ? activeLabel : label;
        ToolTipService.SetToolTip(button, name);
        AutomationProperties.SetName(button, name);
        var next = active ? activeGlyph : glyph;
        if (icon.Glyph != next && IsLoaded && actionsOpen && button.Visibility == Visibility.Visible)
            DesktopMotion.Reveal(icon);
        icon.Glyph = next;
        button.Foreground = (Microsoft.UI.Xaml.Media.Brush)global::Microsoft.UI.Xaml.Application.Current.Resources[
            active ? "AccentForeground" : "PrimaryText"];
        if (active) button.Background = (Microsoft.UI.Xaml.Media.Brush)global::Microsoft.UI.Xaml.Application.Current.Resources["Accent"];
        else button.ClearValue(BackgroundProperty);
    }
}
