using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Settings;
using Nuvio.Domain.Settings;
using Nuvio.Application.Localization;
using static Nuvio.Desktop.LibraryOptions;

namespace Nuvio.Desktop.Settings;

internal enum SettingsDestination { None, Addons, Plugins, Servers, Account, Sync, Windows, Updates }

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
        _ => UiStrings.LanguageName(code)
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
    private sealed record SectionEntry(string Label, string Glyph)
    {
        public override string ToString() => Label;
    }

    private ContinueWatchingStyle style;
    private readonly ProfileSettingsService settings;
    private readonly ProfileSettings opened;
    private readonly WindowsSettingsPicker picker;
    private readonly CancellationToken lifetime;
    private readonly bool canSync;
    private bool? stacked;
    private bool transferring;
    private bool saving;
    private ProfileSettings? beforePreview;
    private Button? returnTo;
    private bool confirming;
    private readonly ChoiceButton TrackingLink;
    private ChoiceButton[] sectionLinks = [];
    private ChoiceButton? currentSection;
    private UIElement? sectionFocus;
    private bool updatingPicker;
    private static TitleBarLayout Caption => (TitleBarLayout)Microsoft.UI.Xaml.Application.Current.Resources["TitleBarLayout"];
    internal SettingsDestination Destination { get; private set; }
    private bool PreviewingChanges => beforePreview != null;

    internal SettingsDialog(ProfileSettingsService settings, WindowsSettingsPicker picker, string profileName, Visibility signedIn,
        bool animationsEnabled, CancellationToken lifetime, Nuvio.Application.Tracking.TrackingService? tracking,
        string providerLabel, string accountLabel)
    {
        this.settings = settings;
        opened = settings.Current;
        this.picker = picker;
        this.lifetime = lifetime;
        InitializeComponent();
        PrimaryButtonStyle = (Style)Resources["SettingsSaveAction"];
        SecondaryButtonStyle = CloseButtonStyle = (Style)Resources["SettingsAction"];
        if (UiStrings.Current.IsRightToLeft) FlowDirection = FlowDirection.RightToLeft;
        AddSection(AppearanceSection, "\uE790", "JumpAppearance");
        AddSection(HomeSection, "\uE80F", "JumpHome");
        AddSection(ContinueWatchingSection, "\uE81C", "JumpContinueWatching");
        AddSection(LibrarySection, "\uE8F1", "JumpLibrary");
        AddSection(SearchSection, "\uE721", "JumpSearch");
        AddSection(PlaybackSection, "\uE768", "JumpPlayback");
        AddSection(SourcesSection, "\uE71D", "JumpSources");
        TrackingLink = AddSection(TrackingSection, "\uE9D9", "JumpTracking");
        AddSection(ProfilePreferencesSection, "\uE77B", "JumpProfilePreferences");
        AddSection(DeviceSection, "\uE7F8", "JumpDevice");
        if (tracking == null) TrackingLink.Visibility = TrackingArea.Visibility = Visibility.Collapsed;
        else Tracker.Child = new Tracking.TrackingPanel(tracking, lifetime);
        WatchingAs.Text = $"{UiStrings.Current[LabelKey.WindowsProfile]} · {profileName}";
        ToolTipService.SetToolTip(Provider, providerLabel);
        AutomationProperties.SetHelpText(Provider, providerLabel);
        Session.Content = accountLabel;
        canSync = signedIn == Visibility.Visible;
        Sync.Visibility = signedIn;
        AutomationProperties.SetName(ClearSearch, $"{UiStrings.Current[LabelKey.ActionClear]} · {UiStrings.Current[LabelKey.ComposeNavSearch]}");
        ReducedMotion.Visibility = animationsEnabled ? Visibility.Collapsed : Visibility.Visible;
        Interval.ItemsSource = ProfileSettings.RotationIntervals.Select(seconds =>
            UiStrings.Current.Format(LabelKey.SettingsPlaybackTimeoutSeconds, seconds)).ToArray();
        SortOrder.ItemsSource = SortChoices.Select(choice => new SectionEntry(choice.Label, choice.Value switch
        {
            LibrarySort.AddedDescending or LibrarySort.AddedAscending => "\uE787",
            LibrarySort.TitleAscending => "\uE74A",
            LibrarySort.TitleDescending => "\uE74B",
            _ => "\uE8F1"
        })).ToArray();
        WatchFilter.ItemsSource = FilterChoices.Select(choice => new SectionEntry(choice.Label, choice.Value switch
        {
            LibraryFilter.Watched => "\uE7B3",
            LibraryFilter.Unwatched => "\uED1A",
            _ => "\uF0E2"
        })).ToArray();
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

    private ChoiceButton AddSection(TextBlock heading, string glyph, string id)
    {
        // Use the heading's localized text in both navigation layouts and for the automation name.
        var link = new ChoiceButton
        {
            Content = new SectionEntry(heading.Text, glyph),
            Tag = heading.Name,
            Style = (Style)Resources["SectionLink"]
        };
        AutomationProperties.SetAutomationId(link, id);
        link.Click += GoToSection;
        Links.Children.Add(link);
        return link;
    }

    private void SettingsOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        Destination = SettingsDestination.None;
        XamlRoot.Changed += Resize;
        Caption.PropertyChanged += CaptionChanged;
        if (DialogPresentation.Part(this, "CommandSpace") is { } footer) footer.MaxWidth = 520;
        Resize(XamlRoot, null);
        ApplySearch();
        Preferences.ViewChanged += TrackSection;
        if (returnTo != null)
        {
            ReducedMotion.Visibility = Show(!DesktopMotion.Enabled);
            RestoreActionFocus();
        }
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
        if (DialogPresentation.Part(this, "BackgroundElement") is { } surface)
            surface.Width = Math.Max(0, root.Size.Width - 16);
        Pane.Width = Math.Clamp(root.Size.Width - 52, 0, wide ? 1340 : 1060);
        // The shared dialog host reserves the native caption. Size the form below it, leaving
        // room for the dialog padding and footer even on a short, high-DPI display.
        Pane.Height = Math.Max(0, root.Size.Height - Caption.Inset.Top - 144);
        if (confirming) return;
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
        ArrangeProfileActions();
        SettingsHeader.Margin = compact ? new Thickness(4, 0, 4, 8) : new Thickness(12, 6, 12, 16);
        Fields.Margin = compact ? new Thickness(4, 4, 8, 12) : new Thickness(16, 8, 14, 16);
        StackPicker(ThemePicker, compact);
        StackPicker(NavigationPicker, compact);
        StackPicker(Interval, compact);
        StackPicker(WatchOrder, compact);
        StackPicker(WatchAction, compact);
        StackPicker(SortOrder, compact);
        StackPicker(WatchFilter, compact);
    }

    private void ArrangeProfileActions()
    {
        // Reclaim the space of actions hidden by guest mode or Settings search.
        ProfileActions.ColumnDefinitions.Clear();
        ProfileActions.RowDefinitions.Clear();
        foreach (var button in ProfileActions.Children.OfType<FrameworkElement>().Where(child => child.Visibility == Visibility.Visible))
        {
            Grid.SetColumn(button, ProfileActions.ColumnDefinitions.Count);
            Grid.SetRow(button, ProfileActions.RowDefinitions.Count);
            if (stacked == true) ProfileActions.RowDefinitions.Add(new() { Height = GridLength.Auto });
            else ProfileActions.ColumnDefinitions.Add(new());
        }
    }

    private static void StackPicker(ComboBox picker, bool compact)
    {
        picker.Margin = new Thickness(0, compact ? 6 : 0, 0, 0);
        Grid.SetColumn(picker, compact ? 0 : 1);
        Grid.SetColumnSpan(picker, compact ? 2 : 1);
        Grid.SetRow(picker, compact ? 1 : 0);
        picker.HorizontalAlignment = compact ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
        picker.MinWidth = compact ? 0 : 196;
        picker.MaxWidth = compact ? double.PositiveInfinity : 260;
    }

    private void UpdateSectionHeader(bool wide, bool compact)
    {
        SectionPicker.Visibility = Show(!wide && sectionLinks.Length > 0);
        SettingsTitle.Visibility = Show(!compact || sectionLinks.Length == 0);
    }

    private void RefreshSections()
    {
        sectionLinks = Links.Children.OfType<ChoiceButton>().Where(button => button.Visibility == Visibility.Visible).ToArray();
        updatingPicker = true;
        SectionPicker.ItemsSource = sectionLinks.Select(button => button.Content).ToArray();
        updatingPicker = false;
        if (stacked is bool compact) UpdateSectionHeader(Sidebar.Visibility == Visibility.Visible, compact);
        if (sectionLinks.Length != 0) MarkSection(sectionLinks[0]);
        else currentSection = null;
    }

    private void MarkSection(ChoiceButton selected)
    {
        currentSection = selected;
        updatingPicker = true;
        SectionPicker.SelectedIndex = Array.IndexOf(sectionLinks, selected);
        updatingPicker = false;
        foreach (var link in sectionLinks)
        {
            link.SetSelection(link == selected, ((SectionEntry)link.Content).Label);
            link.Style = (Style)Resources[link.Selected ? "SelectedSectionLink" : "SectionLink"];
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
        if (updatingPicker || SectionPicker.Visibility != Visibility.Visible || SectionPicker.SelectedIndex < 0) return;
        var link = sectionLinks[SectionPicker.SelectedIndex];
        DispatcherQueue.TryEnqueue(() =>
        {
            if (IsLoaded && SectionPicker.Visibility == Visibility.Visible && SectionPicker.SelectedItem == link.Content)
                Jump(link, focus: true);
        });
    }

    private void GoToSection(object sender, RoutedEventArgs args) => Jump((ChoiceButton)sender, focus: true);

    private void BringSettingIntoView(UIElement sender, BringIntoViewRequestedEventArgs args)
    {
        // WinUI queues the focus scroll before our aligned request. Applying both can
        // overshoot the heading. Leave ordinary Tab navigation and explicit requests alone.
        if (sectionFocus == null) return;
        if (double.IsNaN(args.VerticalAlignmentRatio))
        {
            if (args.TargetElement != sectionFocus) return;
            args.Handled = true;
        }
        sectionFocus = null;
    }

    private void Jump(ChoiceButton link, bool focus)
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
                nameof(SourcesSection) => Provider,
                nameof(TrackingSection) => FocusManager.FindFirstFocusableElement(Tracker) as UIElement,
                nameof(DeviceSection) => WindowsOptions,
                _ => ImportButton
            };
            sectionFocus = target;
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

        void Mark(ChoiceButton button, Border check, ContinueWatchingStyle choice)
        {
            var active = selected == choice;
            var resources = Microsoft.UI.Xaml.Application.Current.Resources;
            button.BorderBrush = (Brush)resources[active ? "Selection" : "FineBorder"];
            button.Background = (Brush)resources[active ? "SelectionTint" : "FieldSurface"];
            var reveal = active && check.Visibility == Visibility.Collapsed && IsLoaded;
            check.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            if (reveal) DesktopMotion.Reveal(check);
            var label = UiStrings.Current[choice switch
            {
                ContinueWatchingStyle.Poster => LabelKey.SettingsContinueWatchingStylePoster,
                ContinueWatchingStyle.Wide => LabelKey.SettingsContinueWatchingStyleWide,
                _ => LabelKey.SettingsContinueWatchingStyleCard
            }];
            button.SetSelection(active, label);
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
            FormFeedback.Announce(TransferNotice);
            TransferNotice.StartBringIntoView();
        }
    }

    private void Reset(object sender, RoutedEventArgs args)
    {
        if (transferring || saving || PreviewingChanges) return;
        var changed = ProfileSettingsState.Restore(Draft(), null).Pending |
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
        beforePreview = Draft();
        returnTo = apply == LabelKey.SettingsApplyDefaults ? ResetButton : ImportButton;
        Populate(preview);
        Failure.Visibility = Visibility.Collapsed;
        PrimaryButtonText = UiStrings.Current[apply];
        SaveHint.Text = message;
        SaveHint.Visibility = Visibility.Visible;
        SearchText = "";
        ApplySearch();
        SearchContextChanged?.Invoke();
        FormFeedback.Announce(SaveHint);
        ThemePicker.Focus(FocusState.Programmatic);
        SaveHint.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0, AnimationDesired = DesktopMotion.Enabled });
    }

    private void CancelPreview()
    {
        Populate(beforePreview!);
        beforePreview = null;
        PrimaryButtonText = UiStrings.Current[LabelKey.ActionSave];
        SaveHint.Visibility = Failure.Visibility = Visibility.Collapsed;
        SearchText = "";
        ApplySearch();
        SearchContextChanged?.Invoke();
        RestoreActionFocus();
    }

    private void ChooseDestination(object sender, RoutedEventArgs args)
    {
        if (saving || transferring || PreviewingChanges || confirming) return;
        var trigger = (Button)sender;
        Destination = trigger.Name switch
        {
            nameof(Session) => SettingsDestination.Account,
            nameof(Sync) => SettingsDestination.Sync,
            nameof(Provider) => SettingsDestination.Addons,
            nameof(Plugins) => SettingsDestination.Plugins,
            nameof(Servers) => SettingsDestination.Servers,
            nameof(WindowsOptions) => SettingsDestination.Windows,
            nameof(UpdateOptions) => SettingsDestination.Updates,
            _ => throw new InvalidOperationException($"Unknown settings destination '{trigger.Name}'")
        };
        returnTo = trigger;
        // Device dialogs return to this same editor. Leaving it with a draft needs a decision.
        if (Destination is SettingsDestination.Windows or SettingsDestination.Updates || Draft() == opened)
        {
            Hide();
            return;
        }
        confirming = true;
        PendingAction.Text = (string)trigger.Content;
        PendingProfile.Text = WatchingAs.Text;
        Sidebar.Visibility = SettingsHeader.Visibility = Preferences.Visibility = Visibility.Collapsed;
        Confirmation.Visibility = Visibility.Visible;
        PrimaryButtonText = UiStrings.Current[LabelKey.CollectionsEditorSaveChanges];
        SecondaryButtonText = UiStrings.Current[LabelKey.UsenetRankingDiscard];
        SearchContextChanged?.Invoke();
        DialogPresentation.Part(this, "CloseButton")?.Focus(FocusState.Keyboard);
    }

    private void CancelDestination()
    {
        Destination = SettingsDestination.None;
        confirming = false;
        Confirmation.Visibility = Visibility.Collapsed;
        PrimaryButtonText = UiStrings.Current[LabelKey.ActionSave];
        SecondaryButtonText = "";
        SettingsHeader.Visibility = Preferences.Visibility = Visibility.Visible;
        Resize(XamlRoot, null);
        SearchContextChanged?.Invoke();
        RestoreActionFocus();
    }

    private void RestoreActionFocus()
    {
        if (returnTo is not { } action) return;
        returnTo = null;
        // A reopened dialog can raise Opened before the link has rejoined the visual tree.
        if (action.IsLoaded) Restore();
        else action.Loaded += LoadedAction;

        void LoadedAction(object sender, RoutedEventArgs args)
        {
            action.Loaded -= LoadedAction;
            Restore();
        }

        void Restore() => DispatcherQueue.TryEnqueue(() =>
        {
            if (!action.IsLoaded) return;
            action.UpdateLayout();
            action.Focus(FocusState.Keyboard);
            action.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
        });
    }

    private async void SaveOnClose(ContentDialog sender, ContentDialogClosingEventArgs args)
    {
        if (lifetime.IsCancellationRequested) return;
        if (saving || transferring) { args.Cancel = true; return; }
        if (args.Result != ContentDialogResult.Primary)
        {
            // Cancel, Escape, Back and light dismiss leave a nested step before leaving Settings.
            if (PreviewingChanges) { args.Cancel = true; CancelPreview(); }
            else if (confirming && args.Result != ContentDialogResult.Secondary)
            {
                args.Cancel = true;
                CancelDestination();
            }
            return;
        }
        var draft = Draft();
        if (!PreviewingChanges && draft == opened) return;

        // Finish saving this profile before the host can open a provider dialog, sync or sign out.
        var deferral = args.GetDeferral();
        saving = true;
        Preferences.IsEnabled = false;
        try
        {
            await settings.SaveDraftAsync(PreviewingChanges ? null : opened, draft, lifetime);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            args.Cancel = true;
            if (confirming) CancelDestination();
            if (!PreviewingChanges) PrimaryButtonText = UiStrings.Current[LabelKey.ActionRetry];
            Failure.Visibility = Visibility.Visible;
            FormFeedback.Announce(Failure);
            Failure.StartBringIntoView();
        }
        finally
        {
            Preferences.IsEnabled = true;
            saving = false;
            deferral.Complete();
        }
    }
}
