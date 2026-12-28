using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Settings;
using Nuvio.Domain.Settings;
using Nuvio.Application.Localization;

namespace Nuvio.Desktop.Settings;

internal sealed class ThemeChoice(ProfileTheme theme)
{
    public string Label => UiStrings.Current[theme switch
    {
        ProfileTheme.RoseGold => LabelKey.WindowsAppIconRoseGold,
        ProfileTheme.ArcticBlue => LabelKey.WindowsAppIconArcticBlue,
        ProfileTheme.Emerald => LabelKey.WindowsAppIconEmerald,
        ProfileTheme.Graphite => LabelKey.WindowsAppIconGraphite,
        ProfileTheme.Amber => LabelKey.ThemeAmber,
        ProfileTheme.Crimson => LabelKey.ThemeCrimson,
        ProfileTheme.Ocean => LabelKey.ThemeOcean,
        ProfileTheme.Rose => LabelKey.ThemeRose,
        ProfileTheme.Violet => LabelKey.ThemeViolet,
        ProfileTheme.Jade => LabelKey.ThemeJade,
        ProfileTheme.Gold => LabelKey.ThemeGold,
        _ => LabelKey.ThemeWhite
    }];
    public SolidColorBrush Swatch { get; } = new(ProfileAppearance.Swatch(theme));
    public override string ToString() => Label;
}

public sealed partial class SettingsDialog : ContentDialog, ITitleBarSearch
{
    private static string LanguageLabel(string code) => code switch
    {
        "device" => UiStrings.Current[LabelKey.SettingsPlaybackOptionDeviceLanguage],
        "original" => UiStrings.Current[LabelKey.SettingsPlaybackOptionOriginal],
        "forced" => UiStrings.Current[LabelKey.SettingsPlaybackOptionForced],
        "default" => UiStrings.Current[LabelKey.SettingsPlaybackOptionDefault],
        "none" => UiStrings.Current[LabelKey.SettingsPlaybackOptionNone],
        "zh-CN" => CultureInfo.GetCultureInfo("zh-Hans").DisplayName,
        "zh-TW" => CultureInfo.GetCultureInfo("zh-Hant").DisplayName,
        "tl" => CultureInfo.GetCultureInfo("fil").DisplayName,
        "pt" => CultureInfo.GetCultureInfo("pt-PT").DisplayName,
        _ => CultureInfo.GetCultureInfo(code).DisplayName
    };

    private sealed class LanguageChoices(IReadOnlyList<string> tags)
    {
        public string[] Labels { get; } = tags.Select(LanguageLabel).ToArray();
        public int Index(string code)
        {
            for (var i = 0; i < tags.Count; i++)
                if (tags[i] == code) return i;
            return -1;
        }

        public string Selected(ComboBox picker, string fallback) =>
            picker.SelectedIndex >= 0 ? tags[picker.SelectedIndex] : fallback;
    }

    private static readonly LanguageChoices AudioChoices = new(PlaybackLanguages.Audio);
    private static readonly LanguageChoices SubtitleChoices = new(PlaybackLanguages.Subtitles);
    private static readonly LanguageChoices SecondaryAudioChoices = new(PlaybackLanguages.SecondaryAudio);
    private static readonly LanguageChoices SecondarySubtitleChoices = new(PlaybackLanguages.SecondarySubtitles);

    private static readonly (LibrarySort Value, string Label)[] SortChoices =
    [
        (LibrarySort.Default, UiStrings.Current[LabelKey.SettingsContinueWatchingSortModeDefault]),
        (LibrarySort.AddedDescending, UiStrings.Current[LabelKey.LibrarySortAddedDesc]),
        (LibrarySort.AddedAscending, UiStrings.Current[LabelKey.LibrarySortAddedAsc]),
        (LibrarySort.TitleAscending, UiStrings.Current[LabelKey.LibrarySortTitleAsc]),
        (LibrarySort.TitleDescending, UiStrings.Current[LabelKey.LibrarySortTitleDesc])
    ];
    private static readonly (LibraryFilter Value, string Label)[] FilterChoices =
    [
        (LibraryFilter.All, UiStrings.Current[LabelKey.LibraryWatchedFilterAll]),
        (LibraryFilter.Watched, UiStrings.Current[LabelKey.LibraryWatchedFilterWatched]),
        (LibraryFilter.Unwatched, UiStrings.Current[LabelKey.LibraryWatchedFilterUnwatched])
    ];
    private static readonly (DesktopNavigationLayout Value, string Label)[] NavigationChoices =
    [
        (DesktopNavigationLayout.TopBar, UiStrings.Current[LabelKey.SettingsAppearanceDesktopNavigationTopBar]),
        (DesktopNavigationLayout.Sidebar, UiStrings.Current[LabelKey.SettingsAppearanceDesktopNavigationSidebar])
    ];
    private static readonly ProfileTheme[] Themes = Enum.GetValues<ProfileTheme>();
    private static readonly (ContinueWatchingOrder Value, string Label)[] Orders =
    [
        (ContinueWatchingOrder.Default, UiStrings.Current[LabelKey.SettingsContinueWatchingSortModeDefault]),
        (ContinueWatchingOrder.Streaming, UiStrings.Current[LabelKey.SettingsContinueWatchingSortModeStreaming]),
        (ContinueWatchingOrder.SplitUpcoming, UiStrings.Current[LabelKey.SettingsContinueWatchingSortModeSplitUpcoming])
    ];
    private static readonly (ContinueWatchingAction Value, string Label)[] Actions =
    [
        (ContinueWatchingAction.Stream, UiStrings.Current[LabelKey.SettingsContinueWatchingClickActionStream]),
        (ContinueWatchingAction.Details, UiStrings.Current[LabelKey.SettingsContinueWatchingClickActionDetails]),
        (ContinueWatchingAction.DetailsForUpcoming, UiStrings.Current[LabelKey.SettingsContinueWatchingClickActionDetailsUpcoming])
    ];
    private ContinueWatchingStyle style;
    private readonly ProfileSettingsService settings;
    private readonly ProfileSettings opened;
    private readonly WindowsSettingsPicker picker;
    private readonly CancellationToken lifetime;
    private string providerAction = "";
    private string sessionAction = "";
    private bool? stacked;
    private bool transferring;
    private bool saving;
    private bool discard;
    private ProfileSettings? beforeReset;
    private Button[] sectionLinks = [];
    private Button? currentSection;
    private bool updatingPicker;
    private static TitleBarLayout Caption => (TitleBarLayout)Microsoft.UI.Xaml.Application.Current.Resources["TitleBarLayout"];
    internal bool IsGuest { get; init; }
    internal bool SyncRequested { get; private set; }
    internal bool PreviewingChanges { get; private set; }

    internal SettingsDialog(ProfileSettingsService settings, WindowsSettingsPicker picker, string profileName, Visibility signedIn,
        bool animationsEnabled, CancellationToken lifetime, Nuvio.Application.Tracking.TrackingService? tracking)
    {
        this.settings = settings;
        opened = settings.Current;
        this.picker = picker;
        this.lifetime = lifetime;
        InitializeComponent();
        PrimaryButtonStyle = SecondaryButtonStyle = CloseButtonStyle = (Style)Resources["SettingsAction"];
        if (UiStrings.Current.IsRightToLeft) FlowDirection = FlowDirection.RightToLeft;
        if (tracking == null) TrackingLink.Visibility = TrackingArea.Visibility = Visibility.Collapsed;
        else Tracker.Child = new Tracking.TrackingPanel(tracking, lifetime);
        WatchingAs.Text = $"{UiStrings.Current[LabelKey.WindowsProfile]} · {profileName}";
        Sync.Visibility = signedIn;
        if (signedIn == Visibility.Visible)
            SaveHint.Text = UiStrings.Current[LabelKey.SettingsSaveAndSync];
        ReducedMotion.Visibility = animationsEnabled ? Visibility.Collapsed : Visibility.Visible;
        Interval.ItemsSource = ProfileSettings.RotationIntervals.Select(seconds =>
            UiStrings.Current.Format(LabelKey.SettingsPlaybackTimeoutSeconds, seconds)).ToArray();
        SortOrder.ItemsSource = SortChoices.Select(choice => choice.Label).ToArray();
        WatchFilter.ItemsSource = FilterChoices.Select(choice => choice.Label).ToArray();
        WatchOrder.ItemsSource = Orders.Select(choice => choice.Label).ToArray();
        WatchAction.ItemsSource = Actions.Select(choice => choice.Label).ToArray();
        AudioLanguage.ItemsSource = AudioChoices.Labels;
        SubtitleLanguage.ItemsSource = SubtitleChoices.Labels;
        SecondaryAudio.ItemsSource = SecondaryAudioChoices.Labels;
        SecondarySubtitle.ItemsSource = SecondarySubtitleChoices.Labels;
        ThemePicker.ItemsSource = Themes.Select(theme => new ThemeChoice(theme)).ToArray();
        NavigationPicker.ItemsSource = NavigationChoices.Select(choice => choice.Label).ToArray();
        Populate(opened);
    }

    private void SettingsOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        providerAction = PrimaryButtonText;
        sessionAction = SecondaryButtonText;
        XamlRoot.Changed += Resize;
        Caption.PropertyChanged += CaptionChanged;
        RefreshSections();
        Resize(XamlRoot, null);
        Preferences.ViewChanged += TrackSection;
    }

    private void SettingsClosed(ContentDialog sender, ContentDialogClosedEventArgs args)
    {
        Preferences.ViewChanged -= TrackSection;
        Caption.PropertyChanged -= CaptionChanged;
        XamlRoot.Changed -= Resize;
    }

    private void CaptionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(TitleBarLayout.Inset)) Resize(XamlRoot, null);
    }

    private void Resize(XamlRoot root, XamlRootChangedEventArgs? args)
    {
        // WinUI reports logical units. Applying the raster scale again would hide the sidebar on high-DPI screens.
        var wide = root.Size.Width >= 960;
        var compact = root.Size.Width < 560;
        var reflow = stacked != null && (stacked != compact || wide != (Sidebar.Visibility == Visibility.Visible));
        var anchor = reflow && Preferences.VerticalOffset > 0 ? currentSection : null;
        Pane.Width = Math.Clamp(root.Size.Width - 80, 264, 1700);
        // The shared dialog host reserves the native caption. Size the form below it, leaving
        // room for the dialog padding and footer even on a short, high-DPI display.
        Pane.Height = Math.Max(0, root.Size.Height - Caption.Inset.Top - 144);
        Sidebar.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
        UpdateSectionHeader(wide, compact);
        var formWidth = Pane.Width - (wide ? Sidebar.Width : 0);
        CardHint.Visibility = WideHint.Visibility = PosterHint.Visibility =
            formWidth >= 640 ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetColumn(SettingsHeader, wide ? 0 : 1);
        Grid.SetRow(Preferences, wide ? 0 : 1);
        Grid.SetRowSpan(Preferences, wide ? 2 : 1);
        if (anchor != null) DispatcherQueue.TryEnqueue(() =>
        {
            if (IsLoaded) Jump(anchor, focus: false);
        });
        if (stacked == compact) return;
        stacked = compact;
        if (!PreviewingChanges)
        {
            PrimaryButtonText = compact ? UiStrings.Current[LabelKey.ComposeSettingsPageAddons] : providerAction;
            SecondaryButtonText = compact && IsGuest ? UiStrings.Current[LabelKey.ComposeAuthSignIn] : sessionAction;
        }
        StackPicker(ThemePicker, compact);
        StackPicker(NavigationPicker, compact);
        StackPicker(Interval, compact);
        StackPicker(WatchOrder, compact);
        StackPicker(WatchAction, compact);
        StackPicker(SortOrder, compact);
        StackPicker(WatchFilter, compact);
    }

    private static void StackPicker(ComboBox picker, bool compact)
    {
        picker.Margin = new Thickness(0, compact ? 6 : 0, 0, 0);
        Grid.SetColumn(picker, compact ? 0 : 1);
        Grid.SetRow(picker, compact ? 1 : 0);
        picker.HorizontalAlignment = compact ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
    }

    private void UpdateSectionHeader(bool wide, bool compact)
    {
        SectionPicker.Visibility = Show(!wide && sectionLinks.Length > 0);
        SettingsTitle.Visibility = Show(!compact || sectionLinks.Length == 0);
    }

    private void RefreshSections()
    {
        sectionLinks = Links.Children.OfType<Button>().Where(button => button.Visibility == Visibility.Visible).ToArray();
        updatingPicker = true;
        SectionPicker.ItemsSource = sectionLinks.Select(button => (string)button.Content).ToArray();
        updatingPicker = false;
        if (stacked is bool compact) UpdateSectionHeader(Sidebar.Visibility == Visibility.Visible, compact);
        if (sectionLinks.Length != 0) MarkSection(sectionLinks[0]);
        else currentSection = null;
    }

    private void MarkSection(Button selected)
    {
        currentSection = selected;
        updatingPicker = true;
        SectionPicker.SelectedIndex = Array.IndexOf(sectionLinks, selected);
        updatingPicker = false;
        foreach (var link in sectionLinks)
        {
            if (link == selected) link.Background = (Brush)Microsoft.UI.Xaml.Application.Current.Resources["FineBorder"];
            else link.ClearValue(BackgroundProperty);
            var text = (string)link.Content;
            AutomationProperties.SetName(link, link == selected ? UiStrings.Current.Format(LabelKey.WindowsSelected, text) : text);
        }
    }

    private void TrackSection(object? sender, ScrollViewerViewChangedEventArgs args)
    {
        if (args.IsIntermediate || sectionLinks.Length == 0) return;
        var active = sectionLinks[0];
        foreach (var link in sectionLinks)
            if (FindName((string)link.Tag) is FrameworkElement header &&
                header.TransformToVisual(Preferences).TransformPoint(default).Y <= 12) active = link;
        if (Preferences.VerticalOffset > 0 && Preferences.ScrollableHeight - Preferences.VerticalOffset < 1)
        {
            // A tall window can show the whole Tracking panel and the last section together.
            // Keep a chosen section when there isn't enough content below it to align its top.
            if (currentSection != null && FindName((string)currentSection.Tag) is FrameworkElement chosen &&
                chosen.TransformToVisual(Preferences).TransformPoint(default).Y >= -1) return;
            active = sectionLinks[^1];
        }
        if (active != currentSection) MarkSection(active);
    }

    private void PickSection(object sender, SelectionChangedEventArgs args)
    {
        if (updatingPicker || SectionPicker.SelectedIndex < 0) return;
        var link = sectionLinks[SectionPicker.SelectedIndex];
        DispatcherQueue.TryEnqueue(() => { if (IsLoaded) Jump(link, focus: true); });
    }

    private void GoToSection(object sender, RoutedEventArgs args) => Jump((Button)sender, focus: true);

    private void Jump(Button link, bool focus)
    {
        if (link.Visibility != Visibility.Visible || FindName((string)link.Tag) is not TextBlock header) return;
        UIElement anchor = header;
        if (focus)
        {
            UIElement? target;
            if (searchTargets.TryGetValue(header.Name, out var match))
            {
                // A matching button may be several screens below the section heading.
                anchor = match;
                target = match is Button ? match : FocusManager.FindFirstFocusableElement(match) as UIElement;
            }
            else target = header.Name switch
            {
                nameof(AppearanceSection) => ThemePicker,
                nameof(HomeSection) => Rotate,
                nameof(ContinueWatchingSection) => StyleCard,
                nameof(LibrarySection) => SortOrder,
                nameof(SearchSection) => RememberSearches,
                nameof(PlaybackSection) => Fullscreen,
                nameof(TrackingSection) => FocusManager.FindFirstFocusableElement(Tracker) as UIElement,
                _ => ImportButton
            };
            target?.Focus(FocusState.Keyboard);
        }
        MarkSection(link);
        anchor.StartBringIntoView(new BringIntoViewOptions
        {
            VerticalAlignmentRatio = anchor == header ? 0 : .5, AnimationDesired = focus && DesktopMotion.Enabled
        });
    }

    private void Populate(ProfileSettings value)
    {
        ThemePicker.SelectedIndex = Array.IndexOf(Themes, value.ColorTheme);
        NavigationPicker.SelectedIndex = Array.FindIndex(NavigationChoices, choice => choice.Value == value.DesktopNavigation);
        PureBlack.IsOn = value.Amoled;
        RememberSearches.IsOn = value.RecentSearchesEnabled;
        Rotate.IsOn = value.RotateFeatured;
        Interval.IsEnabled = value.RotateFeatured;
        Interval.SelectedIndex = ProfileSettings.RotationIntervals.ToList().IndexOf(value.RotationSeconds);
        ContinueWatching.IsOn = value.ShowContinueWatching;
        SelectStyle(value.WatchStyle);
        WatchOrder.SelectedIndex = Array.FindIndex(Orders, choice => choice.Value == value.WatchOrder);
        WatchAction.SelectedIndex = Array.FindIndex(Actions, choice => choice.Value == value.WatchAction);
        PreferFurthestEpisode.IsOn = value.PreferFurthestEpisode;
        ShowUnairedNextUp.IsOn = value.ShowUnairedNextUp;
        UseEpisodeThumbnails.IsOn = value.UseEpisodeThumbnails;
        ShowPremieres.IsOn = value.ShowPremieres;
        BlurNextUp.IsOn = value.BlurNextUp;
        ResumePromptOnLaunch.IsOn = value.ResumePromptOnLaunch;
        Fullscreen.IsOn = value.StartFullscreen;
        ForcedCaptions.IsOn = value.UseForcedSubtitles;
        AudioLanguage.SelectedIndex = AudioChoices.Index(value.PreferredAudioLanguage);
        SubtitleLanguage.SelectedIndex = SubtitleChoices.Index(value.PreferredSubtitleLanguage);
        SecondaryAudio.SelectedIndex = SecondaryAudioChoices.Index(value.SecondaryAudioLanguage);
        SecondarySubtitle.SelectedIndex = SecondarySubtitleChoices.Index(value.SecondarySubtitleLanguage);
        SortOrder.SelectedIndex = Array.FindIndex(SortChoices, choice => choice.Value == value.Sort);
        WatchFilter.SelectedIndex = Array.FindIndex(FilterChoices, choice => choice.Value == value.Filter);
    }

    private void RotationChanged(object sender, RoutedEventArgs args) => Interval.IsEnabled = Rotate.IsOn;

    private void ChooseStyle(object sender, RoutedEventArgs args) =>
        SelectStyle(ReferenceEquals(sender, StyleWide) ? ContinueWatchingStyle.Wide :
            ReferenceEquals(sender, StylePoster) ? ContinueWatchingStyle.Poster : ContinueWatchingStyle.Card);

    private void SelectStyle(ContinueWatchingStyle selected)
    {
        style = selected;
        ThumbnailHint.Text = UiStrings.Current[selected == ContinueWatchingStyle.Poster
            ? LabelKey.SettingsPosterHint : LabelKey.SettingsContinueWatchingUseEpisodeThumbnailsDescription];
        Mark(StyleCard, SelectedCard, ContinueWatchingStyle.Card);
        Mark(StyleWide, SelectedWide, ContinueWatchingStyle.Wide);
        Mark(StylePoster, SelectedPoster, ContinueWatchingStyle.Poster);

        void Mark(Button button, Border check, ContinueWatchingStyle choice)
        {
            var active = selected == choice;
            var resources = Microsoft.UI.Xaml.Application.Current.Resources;
            var accent = (SolidColorBrush)resources["Accent"];
            button.Background = active ? new SolidColorBrush(accent.Color) { Opacity = 0.08 } : (Brush)resources["FieldSurface"];
            button.BorderThickness = new Thickness(0);
            var reveal = active && check.Visibility == Visibility.Collapsed && IsLoaded;
            check.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            if (reveal) DesktopMotion.Reveal(check);
            var label = UiStrings.Current[choice switch
            {
                ContinueWatchingStyle.Poster => LabelKey.SettingsContinueWatchingStylePoster,
                ContinueWatchingStyle.Wide => LabelKey.SettingsContinueWatchingStyleWide,
                _ => LabelKey.SettingsContinueWatchingStyleCard
            }];
            AutomationProperties.SetName(button, active ? UiStrings.Current.Format(LabelKey.WindowsSelected, label) : label);
        }
    }

    private ProfileSettings Draft() => opened with
    {
        RotateFeatured = Rotate.IsOn,
        RotationSeconds = Interval.SelectedIndex >= 0 ? ProfileSettings.RotationIntervals[Interval.SelectedIndex] : opened.RotationSeconds,
        ShowContinueWatching = ContinueWatching.IsOn,
        WatchStyle = style,
        WatchOrder = WatchOrder.SelectedIndex >= 0 ? Orders[WatchOrder.SelectedIndex].Value : opened.WatchOrder,
        WatchAction = WatchAction.SelectedIndex >= 0 ? Actions[WatchAction.SelectedIndex].Value : opened.WatchAction,
        PreferFurthestEpisode = PreferFurthestEpisode.IsOn,
        ShowUnairedNextUp = ShowUnairedNextUp.IsOn,
        UseEpisodeThumbnails = UseEpisodeThumbnails.IsOn,
        ShowPremieres = ShowPremieres.IsOn,
        BlurNextUp = BlurNextUp.IsOn,
        ResumePromptOnLaunch = ResumePromptOnLaunch.IsOn,
        StartFullscreen = Fullscreen.IsOn,
        UseForcedSubtitles = ForcedCaptions.IsOn,
        Sort = SortOrder.SelectedIndex >= 0 ? SortChoices[SortOrder.SelectedIndex].Value : opened.Sort,
        Filter = WatchFilter.SelectedIndex >= 0 ? FilterChoices[WatchFilter.SelectedIndex].Value : opened.Filter,
        ColorTheme = ThemePicker.SelectedIndex >= 0 ? Themes[ThemePicker.SelectedIndex] : opened.ColorTheme,
        DesktopNavigation = NavigationPicker.SelectedIndex >= 0
            ? NavigationChoices[NavigationPicker.SelectedIndex].Value : opened.DesktopNavigation,
        Amoled = PureBlack.IsOn,
        RecentSearchesEnabled = RememberSearches.IsOn,
        PreferredAudioLanguage = AudioChoices.Selected(AudioLanguage, opened.PreferredAudioLanguage),
        PreferredSubtitleLanguage = SubtitleChoices.Selected(SubtitleLanguage, opened.PreferredSubtitleLanguage),
        SecondaryAudioLanguage = SecondaryAudioChoices.Selected(SecondaryAudio, opened.SecondaryAudioLanguage),
        SecondarySubtitleLanguage = SecondarySubtitleChoices.Selected(SecondarySubtitle, opened.SecondarySubtitleLanguage)
    };

    private async void Import(object sender, RoutedEventArgs args) => await TransferAsync(import: true);
    private async void Export(object sender, RoutedEventArgs args) => await TransferAsync(import: false);

    private async Task TransferAsync(bool import)
    {
        if (transferring || saving || lifetime.IsCancellationRequested) return;
        transferring = true;
        Fields.IsHitTestVisible = IsPrimaryButtonEnabled = IsSecondaryButtonEnabled = false;
        TransferNotice.Visibility = Visibility.Collapsed;
        try
        {
            var path = import ? await picker.OpenAsync(lifetime) : await picker.SaveAsync(lifetime);
            if (string.IsNullOrEmpty(path) || lifetime.IsCancellationRequested) return;
            if (import)
            {
                var preview = await settings.PreviewImportAsync(path, Draft(), lifetime);
                if (lifetime.IsCancellationRequested) return;
                Preview(preview, LabelKey.SettingsApplyImport, UiStrings.Current[LabelKey.SettingsReviewImport]);
                return;
            }
            await settings.ExportAsync(path, Draft(), lifetime);
            TransferNotice.Text = UiStrings.Current[LabelKey.SettingsExported];
        }
        catch (OperationCanceledException) { return; }
        catch (InvalidDataException)
        {
            TransferNotice.Text = UiStrings.Current[import ? LabelKey.SettingsInvalidFile : LabelKey.SettingsFileFailed];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or
            ArgumentException or System.Runtime.InteropServices.COMException)
        {
            TransferNotice.Text = UiStrings.Current[LabelKey.SettingsFileFailed];
        }
        finally
        {
            transferring = false;
            Fields.IsHitTestVisible = IsPrimaryButtonEnabled = IsSecondaryButtonEnabled = true;
        }
        if (!lifetime.IsCancellationRequested)
        {
            TransferNotice.Visibility = Visibility.Visible;
            TransferNotice.StartBringIntoView();
        }
    }

    private void Reset(object sender, RoutedEventArgs args)
    {
        if (transferring || saving || PreviewingChanges) return;
        beforeReset = Draft();
        var changed = ProfileSettingsState.Restore(beforeReset, null).Pending |
                      ProfileSettingsState.Restore(settings.Current, null).Pending;
        if (changed == PreferenceFields.None) changed = PreferenceFields.All;
        var groups = new List<string>();
        void Include(TextBlock header, PreferenceFields mask)
        {
            if ((changed & mask) != 0) groups.Add(header.Text);
        }
        Include(AppearanceSection, PreferenceFields.ColorTheme | PreferenceFields.Amoled | PreferenceFields.DesktopNavigation);
        Include(HomeSection, PreferenceFields.RotateFeatured | PreferenceFields.RotationSeconds | PreferenceFields.ShowContinueWatching);
        Include(ContinueWatchingSection, PreferenceFields.WatchStyle | PreferenceFields.WatchOrder | PreferenceFields.WatchAction |
            PreferenceFields.PreferFurthestEpisode | PreferenceFields.ShowUnairedNextUp | PreferenceFields.UseEpisodeThumbnails |
            PreferenceFields.BlurNextUp | PreferenceFields.ShowPremieres | PreferenceFields.ResumePromptOnLaunch);
        Include(LibrarySection, PreferenceFields.Sort | PreferenceFields.Filter);
        Include(SearchSection, PreferenceFields.RecentSearchesEnabled);
        Include(PlaybackSection, PreferenceFields.StartFullscreen | PreferenceFields.PreferredAudioLanguage |
            PreferenceFields.SecondaryAudioLanguage | PreferenceFields.PreferredSubtitleLanguage |
            PreferenceFields.SecondarySubtitleLanguage | PreferenceFields.UseForcedSubtitles);
        Preview(new ProfileSettings(), LabelKey.SettingsApplyDefaults,
            UiStrings.Current[LabelKey.SettingsResetGroups] + "\n" + string.Join(" · ", groups));
    }

    private void Preview(ProfileSettings preview, LabelKey apply, string message)
    {
        if (SearchText.Length != 0)
        {
            Search("");
            SearchContextChanged?.Invoke();
        }
        PreviewingChanges = true;
        Populate(preview);
        // Tracking actions are immediate and outside the preferences snapshot.
        TrackingLink.Visibility = TrackingArea.Visibility = Sync.Visibility = FilesLink.Visibility =
            FileActions.Visibility = Failure.Visibility = Visibility.Collapsed;
        PrimaryButtonText = UiStrings.Current[apply];
        SecondaryButtonText = "";
        CloseButtonText = UiStrings.Current[LabelKey.ActionCancel];
        SaveHint.Text = message;
        RefreshSections();
        ThemePicker.Focus(FocusState.Programmatic);
        SaveHint.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0, AnimationDesired = DesktopMotion.Enabled });
    }

    private void Discard(object sender, RoutedEventArgs args)
    {
        discard = true;
        Hide();
    }

    private void SyncLibrary(object sender, RoutedEventArgs args)
    {
        SyncRequested = true;
        Hide();
    }

    private async void SaveOnClose(ContentDialog sender, ContentDialogClosingEventArgs args)
    {
        if (discard || lifetime.IsCancellationRequested || this.DismissedOutside()) return;
        if (saving || transferring) { args.Cancel = true; return; }
        var applying = PreviewingChanges && args.Result == ContentDialogResult.Primary;
        if (PreviewingChanges && !applying && beforeReset == null) return;
        // Cancel abandons the reset. Preserve the ordinary edits made before opening the preview.
        var draft = applying ? Draft() : beforeReset ?? Draft();
        if (!applying && draft == opened) return;

        // Finish saving this profile before the host can open a provider dialog, sync or sign out.
        var deferral = args.GetDeferral();
        saving = true;
        Fields.IsHitTestVisible = false;
        try
        {
            await settings.SaveDraftAsync(applying ? null : opened, draft, lifetime);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            args.Cancel = true;
            SyncRequested = false;
            Failure.Visibility = Visibility.Visible;
            Failure.StartBringIntoView();
        }
        finally
        {
            Fields.IsHitTestVisible = true;
            saving = false;
            deferral.Complete();
        }
    }
}
