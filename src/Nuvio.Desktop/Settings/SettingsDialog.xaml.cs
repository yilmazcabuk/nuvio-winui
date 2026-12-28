using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Settings;
using Nuvio.Domain.Settings;
using Nuvio.Application.Localization;

namespace Nuvio.Desktop.Settings;

internal sealed class ThemeChoice(ProfileTheme theme)
{
    public string Label => theme switch
    {
        ProfileTheme.RoseGold => "Rose Gold",
        ProfileTheme.ArcticBlue => "Arctic Blue",
        _ => theme.ToString()
    };
    public SolidColorBrush Swatch { get; } = new(ProfileAppearance.Swatch(theme));
    public override string ToString() => Label;
}

public sealed partial class SettingsDialog : ContentDialog
{
    private static string LanguageLabel(string code) => code switch
    {
        "device" => UiStrings.Current[LabelKey.SettingsPlaybackOptionDeviceLanguage],
        "original" => UiStrings.Current[LabelKey.SettingsPlaybackOptionOriginal],
        "forced" => UiStrings.Current[LabelKey.SettingsPlaybackOptionForced],
        "default" => UiStrings.Current[LabelKey.SettingsPlaybackOptionDefault],
        "none" => UiStrings.Current[LabelKey.SettingsPlaybackOptionNone],
        "bn" => "Bengali",
        "zh-CN" => "Chinese (Simplified)",
        "zh-TW" => "Chinese (Traditional)",
        "tl" => "Filipino",
        "pt" => "Portuguese (Portugal)",
        "sw" => "Swahili",
        "zu" => "Zulu",
        _ => CultureInfo.GetCultureInfo(code).EnglishName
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
        (LibrarySort.Default, "Default order"),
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
    private bool reset;
    internal bool IsGuest { get; init; }
    internal bool SyncRequested { get; private set; }
    internal bool PreviewingImport { get; private set; }

    internal SettingsDialog(ProfileSettingsService settings, WindowsSettingsPicker picker, string profileName, Visibility signedIn,
        bool animationsEnabled, CancellationToken lifetime, Nuvio.Application.Tracking.TrackingService? tracking)
    {
        this.settings = settings;
        opened = settings.Current;
        this.picker = picker;
        this.lifetime = lifetime;
        InitializeComponent();
        if (tracking == null) TrackingLink.Visibility = TrackingArea.Visibility = Visibility.Collapsed;
        else Tracker.Child = new Tracking.TrackingPanel(tracking, lifetime);
        WatchingAs.Text = $"Watching as {profileName}";
        Sync.Visibility = signedIn;
        if (signedIn == Visibility.Visible)
            SaveHint.Text = "Changes are saved when you leave Settings and sync across WinUI devices for this profile.";
        ReducedMotion.Visibility = animationsEnabled ? Visibility.Collapsed : Visibility.Visible;
        Interval.ItemsSource = ProfileSettings.RotationIntervals.Select(seconds => $"{seconds} seconds").ToArray();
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
        Resize(XamlRoot, null);
    }

    private void SettingsClosed(ContentDialog sender, ContentDialogClosedEventArgs args) =>
        XamlRoot.Changed -= Resize;

    private void Resize(XamlRoot root, XamlRootChangedEventArgs? args)
    {
        // WinUI reports logical units. Applying the raster scale again would hide the sidebar on high-DPI screens.
        var wide = root.Size.Width >= 960;
        Pane.Width = Math.Clamp(root.Size.Width - 80, 264, 1700);
        Pane.Height = Math.Max(180, root.Size.Height - 144);
        Sidebar.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
        var formWidth = Pane.Width - (wide ? Sidebar.Width : 0);
        CardHint.Visibility = WideHint.Visibility = PosterHint.Visibility =
            formWidth >= 640 ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetColumn(SettingsTitle, wide ? 0 : 1);
        Grid.SetRow(Preferences, wide ? 0 : 1);
        Grid.SetRowSpan(Preferences, wide ? 2 : 1);
        var compact = root.Size.Width < 560;
        if (stacked == compact) return;
        stacked = compact;
        if (!PreviewingImport)
        {
            PrimaryButtonText = compact ? "Add-on" : providerAction;
            SecondaryButtonText = compact && IsGuest ? "Sign in" : sessionAction;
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

    private void GoToSection(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: string name } || FindName(name) is not FrameworkElement header) return;
        header.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0, AnimationDesired = DesktopMotion.Enabled });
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
        ThumbnailHint.Text = selected == ContinueWatchingStyle.Poster
            ? "Poster cards show title artwork. Switch to Card or Wide to see episode thumbnails."
            : "Use episode images when available for Card and Wide.";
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
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(button, active ? "Selected" : "");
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
                Populate(preview);
                PreviewingImport = true;
                Sync.Visibility = FilesLink.Visibility = FileActions.Visibility = Failure.Visibility = Visibility.Collapsed;
                PrimaryButtonText = "Apply import";
                SecondaryButtonText = "";
                CloseButtonText = UiStrings.Current[LabelKey.ActionCancel];
                SaveHint.Text = "Review the imported preferences. Choose Apply import to save them or Cancel to keep your saved settings.";
                Rotate.Focus(FocusState.Programmatic);
                SaveHint.StartBringIntoView();
                return;
            }
            await settings.ExportAsync(path, Draft(), lifetime);
            TransferNotice.Text = "Preferences exported.";
        }
        catch (OperationCanceledException) { return; }
        catch (InvalidDataException)
        {
            TransferNotice.Text = import ? "Choose a compatible Nuvio WinUI preferences file." :
                "Choose a separate JSON file for this export.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or
            ArgumentException or System.Runtime.InteropServices.COMException)
        {
            TransferNotice.Text = "Couldn't access the settings file. Check permissions and try again.";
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
        reset = true;
        Populate(new ProfileSettings());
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
        if (discard || lifetime.IsCancellationRequested) return;
        if (saving || transferring) { args.Cancel = true; return; }
        if (PreviewingImport && args.Result != ContentDialogResult.Primary) return;
        var draft = Draft();
        if (!reset && !PreviewingImport && draft == opened) return;

        // Finish saving this profile before the host can open a provider dialog, sync or sign out.
        var deferral = args.GetDeferral();
        saving = true;
        Fields.IsHitTestVisible = false;
        try
        {
            await settings.SaveDraftAsync(reset || PreviewingImport ? null : opened, draft, lifetime);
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
