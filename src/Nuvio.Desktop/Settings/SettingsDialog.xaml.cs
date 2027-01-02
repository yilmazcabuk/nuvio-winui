using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Settings;
using Nuvio.Domain.Settings;
using Nuvio.Application.Localization;

namespace Nuvio.Desktop.Settings;

internal enum SettingsDestination { None, Addons, Plugins, Servers, Account, Sync, Install }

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
    private sealed record SectionEntry(string Label, string Glyph, string? Hint = null, bool Expanded = false)
    {
        public string Chevron => Expanded ? "\uE70E" : "\uE70D";
        public override string ToString() => Label;
    }

    private ContinueWatchingStyle style;
    private readonly ProfileSettingsService settings;
    private ProfileSettings savedProfile;
    private readonly WindowsSettingsPicker picker;
    private readonly CancellationToken lifetime;
    private readonly bool canSync;
    private bool? stacked;
    private bool transferring;
    private bool saving;
    private ProfileSettings? beforePreview;
    private Control? returnTo;
    private bool confirming;
    private bool ConfirmingShortcuts => confirming && ShortcutPrompt.Visibility == Visibility.Visible;
    private sealed record SettingsPage(ChoiceButton Link, TextBlock Heading, StackPanel Body, Func<Control> FirstControl);
    private readonly List<SettingsPage> pages = [];
    private bool paired;
    private ProfileSettings draftBase;
    private ChoiceButton[] sectionLinks = [];
    private ChoiceButton? currentSection;
    private bool updatingPicker;
    private static TitleBarLayout Caption => (TitleBarLayout)Microsoft.UI.Xaml.Application.Current.Resources["TitleBarLayout"];
    internal SettingsDestination Destination { get; private set; }
    internal bool ProfileSaved { get; private set; }
    private bool PreviewingChanges => beforePreview != null;

    internal SettingsDialog(ProfileSettingsService settings, WindowsSettingsPicker picker, string profileName, Visibility signedIn,
        bool animationsEnabled, CancellationToken lifetime, Nuvio.Application.Tracking.TrackingService? tracking,
        string providerLabel, string accountLabel, DeviceSettings? device = null, Integration.UpdatesPanel? updates = null)
    {
        this.settings = settings;
        draftBase = savedProfile = settings.Current;
        this.picker = picker;
        this.lifetime = lifetime;
        this.device = device;
        this.updates = updates;
        InitializeComponent();
        PrimaryButtonStyle = (Style)Resources["SettingsSaveAction"];
        SecondaryButtonStyle = CloseButtonStyle = (Style)Resources["SettingsAction"];
        if (UiStrings.Current.IsRightToLeft) FlowDirection = FlowDirection.RightToLeft;
        BuildPreviews();
        InitializeDevice();
        AddSection(AppearanceSection, AppearancePage, () => navigation.Current, "\uE790", "JumpAppearance");
        AddSection(HomeSection, HomePage, () => homeLayouts.Current, "\uE80F", "JumpHome");
        AddSection(PlaybackSection, PlaybackPage, () => Fullscreen, "\uE768", "JumpPlayback");
        AddSection(ConnectionsSection, ConnectionsPage, () => Provider, "\uE71B", "JumpConnections");
        AddSection(ProfileSection, ProfilePage, () => RememberSearches, "\uE77B", "JumpProfile");
        AddSection(DeviceSection, DevicePage, () => device != null ? icons.Current : UpdateOptions, "\uE7F8", "JumpDevice");
        if (tracking != null)
        {
            var panel = new Tracking.TrackingPanel(tracking, lifetime);
            panel.PlaceEditorBelowLists(ConnectionsPage);
            Tracker.Child = panel;
        }
        SetIconLabel(Provider, LabelKey.ComposeSettingsPageAddons, "\uE710");
        SetIconLabel(Plugins, LabelKey.ComposeSettingsPagePlugins, "\uE8A9");
        SetIconLabel(Servers, LabelKey.ComposeSettingsPageMediaServers, "\uE968");
        SetIconLabel(Sync, LabelKey.SettingsSimklSyncNow, "\uE895");
        SetIconLabel(ImportButton, LabelKey.SettingsImport, "\uE896");
        SetIconLabel(ExportButton, LabelKey.SettingsExport, "\uE898");
        AutomationProperties.SetHelpText(ResetButton, UiStrings.Current[LabelKey.SettingsResetHint]);
        WatchingAs.Text = profileName;
        ToolTipService.SetToolTip(WatchingAs, profileName);
        ToolTipService.SetToolTip(Provider, providerLabel);
        AutomationProperties.SetHelpText(Provider, providerLabel);
        Session.Content = accountLabel;
        canSync = signedIn == Visibility.Visible;
        Sync.Visibility = signedIn;
        ProfileStatus.Text = UiStrings.Current[canSync ? LabelKey.SettingsProfileSignedIn : LabelKey.SettingsProfileLocal];
        ProfileStatusIcon.Glyph = canSync ? "\uE73E" : "\uE7F8";
        AutomationProperties.SetName(ClearSearch, $"{UiStrings.Current[LabelKey.ActionClear]} · {UiStrings.Current[LabelKey.ComposeNavSearch]}");
        ReducedMotion.Visibility = animationsEnabled ? Visibility.Collapsed : Visibility.Visible;
        Interval.ItemsSource = ProfileSettings.RotationIntervals.Select(seconds =>
            UiStrings.Current.Format(LabelKey.SettingsPlaybackTimeoutSeconds, seconds)).ToArray();
        WatchOrder.ItemsSource = Orders.Select(choice => choice.Label).ToArray();
        WatchAction.ItemsSource = Actions.Select(choice => choice.Label).ToArray();
        AudioLanguage.ItemsSource = AudioChoices.Labels;
        SubtitleLanguage.ItemsSource = SubtitleChoices.Labels;
        SecondaryAudio.ItemsSource = SecondaryAudioChoices.Labels;
        SecondarySubtitle.ItemsSource = SecondarySubtitleChoices.Labels;
        Populate(savedProfile);
        foreach (var toggle in new[] { PureBlack, RememberSearches, Rotate, ContinueWatching, PreferFurthestEpisode,
            ShowUnairedNextUp, UseEpisodeThumbnails, ShowPremieres, BlurNextUp, ResumePromptOnLaunch, Fullscreen, ForcedCaptions })
            toggle.Toggled += (_, _) => UpdateDraftStatus();
        foreach (var choice in new[] { Interval, WatchOrder, WatchAction, AudioLanguage, SubtitleLanguage, SecondaryAudio, SecondarySubtitle })
            choice.SelectionChanged += (_, _) => UpdateDraftStatus();
        themes.Changed += _ => UpdateDraftStatus();
        navigation.Changed += _ => UpdateDraftStatus();
        homeLayouts.Changed += _ => UpdateDraftStatus();
        detailsLayouts.Changed += _ => UpdateDraftStatus();
    }

    private static void SetIconLabel(Button button, LabelKey key, string glyph)
    {
        var label = UiStrings.Current[key];
        button.Content = new SectionEntry(label, glyph);
        AutomationProperties.SetName(button, label);
    }

    private void AddSection(TextBlock heading, StackPanel body, Func<Control> first, string glyph, string id)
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
        pages.Add(new(link, heading, body, first));
    }

    private void SettingsOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        Destination = SettingsDestination.None;
        XamlRoot.Changed += Resize;
        Caption.PropertyChanged += CaptionChanged;
        SetUpSplitFooter();
        Resize(XamlRoot, null);
        ApplySearch(currentSection);
        if (AppearancePage.Visibility == Visibility.Visible) navigation.Current.Focus(FocusState.Programmatic);
    }

    private void SettingsClosed(ContentDialog sender, ContentDialogClosedEventArgs args)
    {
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
        Pane.Width = Math.Clamp(root.Size.Width - 52, 0, ConfirmingShortcuts ? 360 : confirming ? 480 : 1040);
        if (DialogPresentation.Part(this, "BackgroundElement") is { } surface)
            surface.Width = Math.Min(Pane.Width + 36, Math.Max(0, root.Size.Width - 16));
        // The shared dialog host reserves the native caption. Size the form below it, leaving
        // room for the dialog padding and footer even on a short, high-DPI display.
        Pane.MaxHeight = Math.Clamp(root.Size.Height - Caption.Inset.Top - 144, 0, 536);
        Pane.Height = confirming ? double.NaN : Pane.MaxHeight;
        ArrangeSplitFooter(compact);
        if (confirming) return;
        Sidebar.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
        foreach (var page in pages) page.Heading.Visibility = Show(wide);
        UpdateSectionHeader(wide, compact);
        var formWidth = Pane.Width - (wide ? Sidebar.Width : 0);
        CardHint.Visibility = WideHint.Visibility = PosterHint.Visibility =
            formWidth >= 640 ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetColumn(SettingsHeader, wide ? 0 : 1);
        Grid.SetRow(Preferences, wide ? 0 : 1);
        Grid.SetRowSpan(Preferences, wide ? 2 : 1);
        var contentWidth = formWidth - (compact ? 12 : 30);
        ArrangePreviews(contentWidth);
        ArrangeProfile(contentWidth);
        ArrangeDevice(contentWidth);
        var twoColumns = formWidth >= 648;
        if (stacked == compact && paired == twoColumns) return;
        stacked = compact;
        paired = twoColumns;
        ArrangeGroups();
        SettingsHeader.Margin = compact ? new Thickness(4, 0, 4, 8) : new Thickness(12, 6, 12, 16);
        Fields.Margin = compact ? new Thickness(4, 4, 8, 12) : new Thickness(16, 8, 14, 16);
        StackPicker(Interval, compact);
        StackPicker(WatchOrder, compact);
        StackPicker(WatchAction, compact);
    }

    private void ArrangeGroups()
    {
        ArrangeGrid(ConnectionGroups, paired);
        ArrangeGrid(LanguageChoicesGrid, paired);
        ArrangeGrid(ProfileActions, stacked == false);
    }

    private static void ArrangeGrid(Grid grid, bool twoColumns) => ArrangeGrid(grid, twoColumns ? 2 : 1);

    private static void ArrangeGrid(Grid grid, int maxColumns, bool centerLastRow = false)
    {
        // Repack only visible controls. Filtered results never reserve an empty column.
        var items = grid.Children.OfType<FrameworkElement>().Where(child => child.Visibility == Visibility.Visible).ToArray();
        var columns = Math.Clamp(items.Length, 1, maxColumns);
        var rows = (items.Length + columns - 1) / columns;
        // Half-width tracks center an incomplete row without changing the size of its buttons.
        var spare = rows * columns - items.Length;
        var span = centerLastRow && spare % 2 != 0 ? 2 : 1;
        var tracks = span * columns;
        while (grid.ColumnDefinitions.Count < tracks) grid.ColumnDefinitions.Add(new());
        while (grid.ColumnDefinitions.Count > tracks) grid.ColumnDefinitions.RemoveAt(tracks);
        while (grid.RowDefinitions.Count < rows) grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
        while (grid.RowDefinitions.Count > rows) grid.RowDefinitions.RemoveAt(rows);
        for (var i = 0; i < items.Length; i++)
        {
            var row = i / columns;
            var offset = centerLastRow && row == rows - 1 ? spare * span / 2 : 0;
            if (centerLastRow) Grid.SetColumnSpan(items[i], span);
            Grid.SetColumn(items[i], i % columns * span + offset);
            Grid.SetRow(items[i], row);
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

    private void RefreshSections(ChoiceButton? preferred)
    {
        sectionLinks = pages.Where(page => page.Link.Visibility == Visibility.Visible).Select(page => page.Link).ToArray();
        updatingPicker = true;
        SectionRail.Visibility = Show(sectionLinks.Length > 0);
        SectionPicker.ItemsSource = sectionLinks.Select(button => button.Content).ToArray();
        updatingPicker = false;
        if (stacked is bool compact) UpdateSectionHeader(Sidebar.Visibility == Visibility.Visible, compact);
        MarkSection(preferred != null && sectionLinks.Contains(preferred) ? preferred : sectionLinks.FirstOrDefault());
    }

    private void MarkSection(ChoiceButton? selected)
    {
        currentSection = selected;
        updatingPicker = true;
        SectionPicker.SelectedIndex = selected == null ? -1 : Array.IndexOf(sectionLinks, selected);
        updatingPicker = false;
        foreach (var page in pages)
        {
            var active = page.Link == selected;
            page.Body.Visibility = Show(active);
            page.Link.SetSelection(active, page.Heading.Text);
            page.Link.Style = (Style)Resources[active ? "SelectedSectionLink" : "SectionLink"];
        }
        ArrangeSplitFooter(stacked == true);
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

    private void Jump(ChoiceButton link, bool focus)
    {
        if (link.Visibility != Visibility.Visible) return;
        var page = pages.First(page => page.Link == link);
        var changed = link != currentSection;
        MarkSection(link);
        Preferences.UpdateLayout();
        Preferences.ChangeView(null, 0, null, true);
        if (changed) DesktopMotion.Reveal(page.Body);
        if (!focus) return;

        Control? target = page.FirstControl();
        if (searchTargets.TryGetValue(page.Heading.Name, out var match))
            target = match as Control ?? FocusManager.FindFirstFocusableElement(match) as Control;
        if (target?.Focus(FocusState.Keyboard) != true)
        {
            target = FocusManager.FindFirstFocusableElement(page.Body) as Control;
            target?.Focus(FocusState.Keyboard);
        }
        target?.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
    }

    private void Populate(ProfileSettings value)
    {
        // Preserve the library choices from the profile, imported file or reset preview.
        draftBase = value;
        themes.Select(value.ColorTheme);
        navigation.Select(value.DesktopNavigation);
        homeLayouts.Select(value.HomeLayout);
        detailsLayouts.Select(value.DetailsLayout);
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
        UpdateDraftStatus();

        void Mark(ChoiceButton button, Border check, ContinueWatchingStyle choice)
        {
            var label = UiStrings.Current[choice switch
            {
                ContinueWatchingStyle.Poster => LabelKey.SettingsContinueWatchingStylePoster,
                ContinueWatchingStyle.Wide => LabelKey.SettingsContinueWatchingStyleWide,
                _ => LabelKey.SettingsContinueWatchingStyleCard
            }];
            MarkChoice(button, check, label, selected == choice);
        }
    }

    private ProfileSettings Draft() => draftBase with
    {
        RotateFeatured = Rotate.IsOn,
        RotationSeconds = Interval.SelectedIndex >= 0 ? ProfileSettings.RotationIntervals[Interval.SelectedIndex] : savedProfile.RotationSeconds,
        ShowContinueWatching = ContinueWatching.IsOn,
        WatchStyle = style,
        WatchOrder = WatchOrder.SelectedIndex >= 0 ? Orders[WatchOrder.SelectedIndex].Value : savedProfile.WatchOrder,
        WatchAction = WatchAction.SelectedIndex >= 0 ? Actions[WatchAction.SelectedIndex].Value : savedProfile.WatchAction,
        PreferFurthestEpisode = PreferFurthestEpisode.IsOn,
        ShowUnairedNextUp = ShowUnairedNextUp.IsOn,
        UseEpisodeThumbnails = UseEpisodeThumbnails.IsOn,
        ShowPremieres = ShowPremieres.IsOn,
        BlurNextUp = BlurNextUp.IsOn,
        ResumePromptOnLaunch = ResumePromptOnLaunch.IsOn,
        StartFullscreen = Fullscreen.IsOn,
        UseForcedSubtitles = ForcedCaptions.IsOn,
        ColorTheme = themes.Value,
        DesktopNavigation = navigation.Value,
        HomeLayout = homeLayouts.Value,
        DetailsLayout = detailsLayouts.Value,
        Amoled = PureBlack.IsOn,
        RecentSearchesEnabled = RememberSearches.IsOn,
        PreferredAudioLanguage = AudioChoices.Selected(AudioLanguage, savedProfile.PreferredAudioLanguage),
        PreferredSubtitleLanguage = SubtitleChoices.Selected(SubtitleLanguage, savedProfile.PreferredSubtitleLanguage),
        SecondaryAudioLanguage = SecondaryAudioChoices.Selected(SecondaryAudio, savedProfile.SecondaryAudioLanguage),
        SecondarySubtitleLanguage = SecondarySubtitleChoices.Selected(SecondarySubtitle, savedProfile.SecondarySubtitleLanguage)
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
            TransferNotice.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = DesktopMotion.EffectsEnabled });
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
        Include(AppearanceSection, PreferenceFields.ColorTheme | PreferenceFields.Amoled | PreferenceFields.DesktopNavigation | PreferenceFields.DetailsLayout);
        Include(HomeSection, PreferenceFields.HomeLayout | PreferenceFields.RotateFeatured | PreferenceFields.RotationSeconds | PreferenceFields.ShowContinueWatching);
        Include(ContinueWatchingSection, PreferenceFields.WatchStyle | PreferenceFields.WatchOrder | PreferenceFields.WatchAction |
            PreferenceFields.PreferFurthestEpisode | PreferenceFields.ShowUnairedNextUp | PreferenceFields.UseEpisodeThumbnails |
            PreferenceFields.BlurNextUp | PreferenceFields.ShowPremieres | PreferenceFields.ResumePromptOnLaunch);
        if ((changed & (PreferenceFields.Sort | PreferenceFields.Filter)) != 0)
            groups.Add(UiStrings.Current[LabelKey.ComposeNavLibrary]);
        Include(PrivacySection, PreferenceFields.RecentSearchesEnabled);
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
        if (preview.Sort != beforePreview.Sort || preview.Filter != beforePreview.Filter)
        {
            var sort = LibraryOptions.SortChoices.First(choice => choice.Value == preview.Sort).Label;
            var filter = LibraryOptions.FilterChoices.First(choice => choice.Value == preview.Filter).Label;
            message += $"\n{UiStrings.Current[LabelKey.ComposeNavLibrary]} · {sort} · {filter}";
        }
        SaveHint.Text = message;
        SaveHint.Visibility = Visibility.Visible;
        SearchText = "";
        ApplySearch();
        SearchContextChanged?.Invoke();
        FormFeedback.Announce(SaveHint);
        navigation.Current.Focus(FocusState.Programmatic);
        SaveHint.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0, AnimationDesired = DesktopMotion.EffectsEnabled });
    }

    private void FinishPreview(bool restoreDraft)
    {
        if (restoreDraft) Populate(beforePreview!);
        beforePreview = null;
        PrimaryButtonText = UiStrings.Current[LabelKey.ActionSave];
        SaveHint.Visibility = Failure.Visibility = Visibility.Collapsed;
        SearchText = "";
        ApplySearch(pages.First(page => page.Body == ProfilePage).Link);
        SearchContextChanged?.Invoke();
        if (restoreDraft) RestoreActionFocus();
        else returnTo = null;
    }

    private void ChooseDestination(object sender, RoutedEventArgs args)
    {
        if (saving || transferring || PreviewingChanges || confirming) return;
        var trigger = (Button)sender;
        var destination = trigger.Name switch
        {
            nameof(Session) => SettingsDestination.Account,
            nameof(Sync) => SettingsDestination.Sync,
            nameof(Provider) => SettingsDestination.Addons,
            nameof(Plugins) => SettingsDestination.Plugins,
            nameof(Servers) => SettingsDestination.Servers,
            _ => throw new InvalidOperationException($"Unknown settings destination '{trigger.Name}'")
        };
        LeaveSettings(trigger, destination, trigger.Content.ToString() ?? "");
    }

    private void LeaveSettings(Button trigger, SettingsDestination destination, string action)
    {
        Destination = destination;
        if (!ConfirmDeparture(trigger, action)) Hide();
    }

    internal bool HandleOutsideClick()
    {
        if (lifetime.IsCancellationRequested) return false;
        if (saving || transferring) return true;
        if (!EditingPreferences)
        {
            // Closing a nested step returns to the editor without dismissing the dialog.
            Hide();
            return true;
        }
        return ConfirmDeparture(FocusManager.GetFocusedElement(XamlRoot) as Control, UiStrings.Current[LabelKey.SettingsUnsavedChanges]);
    }

    private bool ConfirmDeparture(Control? trigger, string action)
    {
        var profileChanged = Draft() != savedProfile;
        var deviceChanged = DeviceChanged;
        if (!profileChanged && !deviceChanged) return false;
        PendingAction.Text = action;
        var profile = UiStrings.Current[LabelKey.SettingsProfilePreferences];
        PendingScope.Text = !profileChanged ? DeviceSection.Text : deviceChanged ? $"{profile} · {DeviceSection.Text}" : profile;
        PendingProfile.Text = $"{UiStrings.Current[LabelKey.WindowsProfile]} · {WatchingAs.Text}";
        PendingProfile.Visibility = Show(profileChanged);
        ShowConfirmation(trigger);
        return true;
    }

    private void ShowConfirmation(Control? trigger, bool shortcuts = false)
    {
        confirming = true;
        returnTo = trigger;
        ShortcutPrompt.Visibility = Show(shortcuts);
        DeparturePrompt.Visibility = Show(!shortcuts);
        Sidebar.Visibility = SettingsHeader.Visibility = Preferences.Visibility = Visibility.Collapsed;
        Confirmation.Visibility = Visibility.Visible;
        PrimaryButtonText = UiStrings.Current[ConfirmingShortcuts ? LabelKey.ActionUpdate : LabelKey.CollectionsEditorSaveChanges];
        SecondaryButtonText = ConfirmingShortcuts ? "" : UiStrings.Current[LabelKey.UsenetRankingDiscard];
        Resize(XamlRoot, null);
        SearchContextChanged?.Invoke();
        DialogPresentation.Part(this, "CloseButton")?.Focus(FocusState.Keyboard);
    }

    private void RestoreEditor()
    {
        Destination = SettingsDestination.None;
        confirming = false;
        Confirmation.Visibility = Visibility.Collapsed;
        PrimaryButtonText = UiStrings.Current[Failure.Visibility == Visibility.Visible ? LabelKey.ActionRetry : LabelKey.ActionSave];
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
        DispatcherQueue.TryEnqueue(() =>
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
        // Updating existing shortcuts never saves the window icon or the profile draft.
        if (ConfirmingShortcuts)
        {
            args.Cancel = true;
            RestoreEditor();
            if (args.Result == ContentDialogResult.Primary) UpdateShortcuts();
            return;
        }
        if (args.Result != ContentDialogResult.Primary)
        {
            // Cancel, Escape, Back and light dismiss leave a nested step before leaving Settings.
            if (PreviewingChanges) { args.Cancel = true; FinishPreview(restoreDraft: true); }
            else if (confirming && args.Result != ContentDialogResult.Secondary)
            {
                args.Cancel = true;
                RestoreEditor();
            }
            return;
        }
        var draft = Draft();
        var saveProfile = PreviewingChanges || draft != savedProfile;
        if (!saveProfile && !DeviceChanged) return;
        if (!ValidateWindows())
        {
            args.Cancel = true;
            return;
        }

        // Finish saving this profile before the host can open a provider dialog, sync or sign out.
        var deferral = args.GetDeferral();
        saving = true;
        Preferences.IsEnabled = false;
        try
        {
            if (saveProfile)
            {
                await settings.SaveDraftAsync(PreviewingChanges ? null : savedProfile, draft, lifetime);
                // A later device write can fail. Compare the next edit with the profile we just committed.
                savedProfile = draft;
                ProfileSaved = true;
                if (PreviewingChanges && !lifetime.IsCancellationRequested) FinishPreview(restoreDraft: false);
            }
            if (lifetime.IsCancellationRequested) return;
            Failure.Visibility = Visibility.Collapsed;
            if (!SaveDevice())
            {
                args.Cancel = true;
                PrimaryButtonText = UiStrings.Current[DeviceChanged ? LabelKey.ActionRetry : LabelKey.ActionSave];
                UpdateDraftStatus();
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException
            or System.Runtime.InteropServices.COMException)
        {
            args.Cancel = true;
            if (confirming) RestoreEditor();
            if (!PreviewingChanges) PrimaryButtonText = UiStrings.Current[LabelKey.ActionRetry];
            Failure.Text = $"{UiStrings.Current[LabelKey.SettingsProfilePreferences]} · {UiStrings.Current[LabelKey.SettingsSaveFailed]}";
            Failure.Visibility = Visibility.Visible;
            FormFeedback.Announce(Failure);
            Failure.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
        }
        finally
        {
            Preferences.IsEnabled = true;
            saving = false;
            deferral.Complete();
        }
    }
}
