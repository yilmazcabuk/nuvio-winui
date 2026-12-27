using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Accounts;
using Nuvio.Application.Settings;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Settings;

internal sealed class ThemeChoice(ProfileTheme theme)
{
    public ProfileTheme Value => theme;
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
        "device" => "Device language",
        "default" => "Default (media file)",
        "none" => "None",
        "bn" => "Bengali",
        "zh-CN" => "Chinese (Simplified)",
        "zh-TW" => "Chinese (Traditional)",
        "tl" => "Filipino",
        "pt" => "Portuguese (Portugal)",
        "sw" => "Swahili",
        "zu" => "Zulu",
        _ => CultureInfo.GetCultureInfo(code).EnglishName
    };

    private static readonly (LibrarySort Value, string Label)[] SortChoices =
    [
        (LibrarySort.Default, "Default order"),
        (LibrarySort.AddedDescending, "Newest added"),
        (LibrarySort.AddedAscending, "Oldest added"),
        (LibrarySort.TitleAscending, "Title A–Z"),
        (LibrarySort.TitleDescending, "Title Z–A")
    ];
    private static readonly (LibraryFilter Value, string Label)[] FilterChoices =
    [
        (LibraryFilter.All, "All titles"),
        (LibraryFilter.Watched, "Watched"),
        (LibraryFilter.Unwatched, "Unwatched")
    ];
    private readonly ProfileSettingsService settings;
    private readonly ProfileSettings opened;
    private readonly SessionMembership? membership;
    private ProfileTheme requestedTheme;
    private bool refreshingThemes;
    private readonly WindowsSettingsPicker picker;
    private readonly CancellationToken lifetime;
    private bool transferring;
    private bool saving;
    private bool discard;
    private bool reset;
    internal bool SyncRequested { get; private set; }
    internal bool PreviewingImport { get; private set; }

    internal SettingsDialog(ProfileSettingsService settings, WindowsSettingsPicker picker, string profileName, Visibility signedIn,
        bool animationsEnabled, CancellationToken lifetime, SessionMembership? membership = null)
    {
        this.settings = settings;
        this.membership = membership;
        opened = settings.Current;
        this.picker = picker;
        this.lifetime = lifetime;
        InitializeComponent();
        WatchingAs.Text = $"Watching as {profileName}";
        Sync.Visibility = signedIn;
        if (signedIn == Visibility.Visible)
            SaveHint.Text = "Changes are saved when you leave Settings and sync across WinUI devices for this profile.";
        ReducedMotion.Visibility = animationsEnabled ? Visibility.Collapsed : Visibility.Visible;
        Interval.ItemsSource = ProfileSettings.RotationIntervals.Select(seconds => $"{seconds} seconds").ToArray();
        SortOrder.ItemsSource = SortChoices.Select(choice => choice.Label).ToArray();
        WatchFilter.ItemsSource = FilterChoices.Select(choice => choice.Label).ToArray();
        AudioLanguage.ItemsSource = PlaybackLanguages.Audio.Select(LanguageLabel).ToArray();
        SubtitleLanguage.ItemsSource = PlaybackLanguages.Subtitles.Select(LanguageLabel).ToArray();
        if (membership != null)
        {
            var queue = DispatcherQueue;
            void Changed() => queue.TryEnqueue(() =>
            {
                if (IsLoaded && !lifetime.IsCancellationRequested) RefreshThemes();
            });
            Opened += (_, _) => { membership.Changed += Changed; RefreshThemes(); };
            Closed += (_, _) => membership.Changed -= Changed;
        }
        Populate(opened);
    }

    private void RefreshThemes()
    {
        refreshingThemes = true;
        var themes = ThemeAccess.Available(grant => membership?.Allows(grant) == true);
        var selected = Array.IndexOf(themes, requestedTheme);
        ThemePicker.ItemsSource = themes.Select(theme => new ThemeChoice(theme)).ToArray();
        ThemePicker.SelectedIndex = selected < 0 ? Array.IndexOf(themes, ProfileTheme.White) : selected;
        Fallback.Visibility = selected < 0 ? Visibility.Visible : Visibility.Collapsed;
        refreshingThemes = false;
    }

    private void ChooseTheme(object sender, SelectionChangedEventArgs args)
    {
        if (refreshingThemes || ThemePicker.SelectedItem is not ThemeChoice choice) return;
        requestedTheme = choice.Value;
        Fallback.Visibility = Visibility.Collapsed;
    }

    private void Populate(ProfileSettings value)
    {
        requestedTheme = value.ColorTheme;
        RefreshThemes();
        PureBlack.IsOn = value.Amoled;
        RememberSearches.IsOn = value.RecentSearchesEnabled;
        Rotate.IsOn = value.RotateFeatured;
        Interval.IsEnabled = value.RotateFeatured;
        Interval.SelectedIndex = ProfileSettings.RotationIntervals.ToList().IndexOf(value.RotationSeconds);
        ContinueWatching.IsOn = value.ShowContinueWatching;
        Fullscreen.IsOn = value.StartFullscreen;
        AudioLanguage.SelectedIndex = PlaybackLanguages.Audio.ToList().IndexOf(value.PreferredAudioLanguage);
        SubtitleLanguage.SelectedIndex = PlaybackLanguages.Subtitles.ToList().IndexOf(value.PreferredSubtitleLanguage);
        SortOrder.SelectedIndex = Array.FindIndex(SortChoices, choice => choice.Value == value.Sort);
        WatchFilter.SelectedIndex = Array.FindIndex(FilterChoices, choice => choice.Value == value.Filter);
    }

    private void RotationChanged(object sender, RoutedEventArgs args) => Interval.IsEnabled = Rotate.IsOn;

    private ProfileSettings Draft() => new(Rotate.IsOn,
        Interval.SelectedIndex >= 0 ? ProfileSettings.RotationIntervals[Interval.SelectedIndex] : settings.Current.RotationSeconds,
        ContinueWatching.IsOn, Fullscreen.IsOn,
        SortOrder.SelectedIndex >= 0 ? SortChoices[SortOrder.SelectedIndex].Value : settings.Current.Sort,
        WatchFilter.SelectedIndex >= 0 ? FilterChoices[WatchFilter.SelectedIndex].Value : settings.Current.Filter,
        requestedTheme, PureBlack.IsOn, RememberSearches.IsOn,
        AudioLanguage.SelectedIndex >= 0 ? PlaybackLanguages.Audio[AudioLanguage.SelectedIndex] : settings.Current.PreferredAudioLanguage,
        SubtitleLanguage.SelectedIndex >= 0 ? PlaybackLanguages.Subtitles[SubtitleLanguage.SelectedIndex] : settings.Current.PreferredSubtitleLanguage);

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
                Sync.Visibility = FileActions.Visibility = Failure.Visibility = Visibility.Collapsed;
                PrimaryButtonText = "Apply import";
                SecondaryButtonText = "";
                CloseButtonText = "Cancel";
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
        if (saving || transferring) { args.Cancel = true; return; }
        if (discard || lifetime.IsCancellationRequested) return;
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
