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
    private bool logoReady;
    private string metadata = "";
    private bool _expanded;
    private bool needsProvider;
    private Button? hintedAction;

    public event EventHandler? BackRequested;
    public event EventHandler? PlayRequested;
    public event EventHandler? SourcesRequested;
    public event EventHandler? SaveRequested;
    public event Action<bool>? WatchedRequested;
    public event Action<bool>? HiddenRequested;
    internal LibraryEntry Entry { get; private set; }

    internal DetailsView(LibraryEntry entry, bool editable, DetailService? service = null, ProfileSettings? preferences = null)
    {
        InitializeComponent();
        Entry = entry;
        this.editable = editable;
        _local = entry.File != null;
        Backdrop.VideoPath = entry.File?.Path;
        this.service = service;
        this.preferences = preferences ?? new();
        Backdrop.PictureChanged += RevealBackdrop;
        if (CanReadDetails)
        {
            UpdateSupplementGradient(false);
            Backdrop.PictureChanged += UpdateSupplementGradient;
        }
        TitleArtwork.PictureChanged += ready =>
        {
            logoReady = ready;
            UpdateArtworkVisibility();
        };
        Synopsis.IsTextTrimmedChanged += (_, _) => RefreshExpandButton();
        foreach (Button action in SecondaryActions.Children)
        {
            action.GotFocus += (_, _) => DescribeAction(action);
            action.PointerEntered += (_, _) => DescribeAction(action);
        }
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
        TitleArtwork.Visibility = Show(CanReadDetails || TitleArtwork.SourcePath != null);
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
        if (title.ImdbRating is > 0 and <= 10)
        {
            RatingValue.Text = title.ImdbRating.Value.ToString("0.0", CultureInfo.InvariantCulture);
            ShowRating(Rating, true);
        }

        Genres.Text = string.Join(" • ", title.Genres.Where(g => !string.IsNullOrWhiteSpace(g)).Take(4));
        Genres.Visibility = Show(Genres.Text.Length > 0);
        Synopsis.Text = title.Description?.Trim() ?? "";
        Synopsis.Visibility = Show(Synopsis.Text.Length > 0);

        metadata = Metadata.Text;
        UpdateEntry(Entry);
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

        var colors = palette ?? new ArtworkPalette(0x607EAC, 0x876BAC);
        PrimaryGlow.Background = ArtworkGlow.LightBrush(.85, .84, .78, .84, colors.Primary, 100);
        SecondaryGlow.Background = ArtworkGlow.LightBrush(.06, .9, .72, .9, colors.Secondary, 66);
    }

    private void UpdateArtworkVisibility()
    {
        SupplementGradient.Opacity = scrim.Color.A == 0 ? 1 : 0;
        // Keep the text as the accessible heading and measure both states so a late logo never moves the actions.
        var useLogo = logoReady && scrim.Color.A == 0;
        Heading.Opacity = useLogo ? 0 : 1;
        TitleArtwork.Opacity = useLogo ? 1 : 0;
    }

    internal void UpdateEntry(LibraryEntry entry)
    {
        Entry = entry;
        Metadata.Text = metadata;
        var labels = new PlaybackLabels(entry);
        Save.Visibility = editable ? Visibility.Visible : Visibility.Collapsed;
        Watched.Visibility = labels.IsSeries ? Visibility.Collapsed : Visibility.Visible;
        var canHide = entry.CanToggleHistory || entry.HasNextUp;
        History.Visibility = canHide ? Visibility.Visible : Visibility.Collapsed;
        More.Visibility = editable || !labels.IsSeries || canHide ? Visibility.Visible : Visibility.Collapsed;
        SetAction(Watched, WatchIcon, entry.WasWatched, UiStrings.Current[LabelKey.HeroMarkWatched], UiStrings.Current[LabelKey.HeroMarkUnwatched], "\uECCA", "\uE930");
        SetAction(History, HistoryIcon, IsHidden, UiStrings.Current[LabelKey.WindowsHideHistory],
            UiStrings.Current[LabelKey.WindowsRestoreHistory], "\uED1A", "\uE7B3");
        SetAction(Save, SaveIcon, entry.InLibrary, UiStrings.Current[LabelKey.HeroAddToLibrary], UiStrings.Current[LabelKey.HeroRemoveFromLibrary], "\uE710", "\uE73E");
        Actions.Visibility = labels.CanOpen ? Visibility.Visible : Visibility.Collapsed;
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
        PopulateEpisodes();
    }

    internal void SetNeedsProvider(bool needed)
    {
        needsProvider = needed;
        UpdatePlayLabel(new PlaybackLabels(Entry));
    }

    private void UpdatePlayLabel(PlaybackLabels labels)
    {
        PlayText.Text = needsProvider && !_local && labels.CanOpen && !labels.IsSeries
            ? UiStrings.Current[LabelKey.WindowsConnectToPlay] : labels.Action;
        AutomationProperties.SetName(Play, PlayText.Text);
        ToolTipService.SetToolTip(Play, PlayText.Text);
    }

    internal void FocusPlay()
    {
        if (Actions.Visibility == Visibility.Visible) Play.Focus(FocusState.Programmatic);
        else Focus(FocusState.Programmatic);
    }

    private async void ViewLoaded(object sender, RoutedEventArgs args)
    {
        colorCallback = scrim.RegisterPropertyChangedCallback(SolidColorBrush.ColorProperty, (_, _) => UpdateArtworkVisibility());
        UpdateArtworkVisibility();
        FocusPlay();
        if (!metadataShown)
        {
            metadataShown = true;
            DesktopMotion.Reveal(Info);
        }
        await LoadDetailsAsync(false);
    }

    private void UpdateLayoutMetrics(object sender, SizeChangedEventArgs args)
    {
        var width = args.NewSize.Width;
        var inset = DesignMetrics.PageGutter(width);
        double available = Math.Max(0, width - 2 * inset);
        Info.Margin = new Thickness(inset, 0, inset, args.NewSize.Height >= 500 ? 40 : 16);
        Info.Width = Math.Min(available, 760 - inset - 32);
        TitleArtwork.Width = Info.Width * .74;
        TitleArtwork.Height = Math.Min(args.NewSize.Height < 460 ? 56 : 120, TitleArtwork.Width / 3);
        Actions.Width = Math.Min(520, Info.Width);
        bool compact = Actions.Width < 480;
        if (compact != (Grid.GetRow(SecondaryActions) == 1)) StopActionMotion();
        Grid.SetRow(SecondaryActions, compact ? 1 : 0);
        Grid.SetColumn(SecondaryActions, compact ? 0 : 1);
        Grid.SetColumnSpan(SecondaryActions, compact ? 3 : 1);
        SecondaryActions.Margin = compact ? new Thickness(-12, 12, 0, 0) : new Thickness();
        Heading.FontSize = Math.Clamp(width / 16, 32, DesignMetrics.MediaHeadingSize);
        Heading.LineHeight = Heading.FontSize * 52 / 48;
        Supplement.Padding = new Thickness(inset, 14, inset, 40);
        EpisodeOptions.Orientation = width < 430 ? Orientation.Vertical : Orientation.Horizontal;
    }

    private void ViewportChanged(object sender, SizeChangedEventArgs args) =>
        Hero.MinHeight = Math.Max(0, args.NewSize.Height - (CanReadDetails ? 82 : 0));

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

    private void MoreActions(object sender, RoutedEventArgs args)
    {
        actionsOpen = !actionsOpen;
        AnimateActions();
        SetAction(More, MoreIcon, actionsOpen, UiStrings.Current[LabelKey.DetailsActionsMenuLabel], UiStrings.Current[LabelKey.WindowsCloseActions], "\uE712", "\uE712");
        var first = SecondaryActions.Children.OfType<Button>().FirstOrDefault(button => button.Visibility == Visibility.Visible);
        ActionHint.Visibility = Show(actionsOpen && first != null);
        if (actionsOpen && first != null)
        {
            DescribeAction(first);
            if (More.FocusState == FocusState.Keyboard) first.Focus(FocusState.Keyboard);
        }
    }

    private void CloseActions()
    {
        More.Focus(FocusState.Keyboard);
        MoreActions(More, new());
    }

    private void DescribeAction(Button action)
    {
        hintedAction = action;
        ActionHint.Text = AutomationProperties.GetName(action);
    }

    private void SetAction(Button button, FontIcon icon, bool active, string label, string activeLabel,
        string glyph, string activeGlyph)
    {
        var name = active ? activeLabel : label;
        ToolTipService.SetToolTip(button, name);
        AutomationProperties.SetName(button, name);
        if (button == hintedAction) ActionHint.Text = name;
        var next = active ? activeGlyph : glyph;
        if (icon.Glyph != next && IsLoaded && actionsOpen && button.Visibility == Visibility.Visible)
            DesktopMotion.Reveal(icon);
        icon.Glyph = next;
        button.Foreground = (Microsoft.UI.Xaml.Media.Brush)global::Microsoft.UI.Xaml.Application.Current.Resources[
            active ? "SelectionForeground" : "PrimaryText"];
        if (active) button.Background = (Microsoft.UI.Xaml.Media.Brush)global::Microsoft.UI.Xaml.Application.Current.Resources["Selection"];
        else button.ClearValue(BackgroundProperty);
    }
}
