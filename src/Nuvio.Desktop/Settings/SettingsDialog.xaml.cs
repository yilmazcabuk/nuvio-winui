using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Settings;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Settings;

public sealed partial class SettingsDialog : ContentDialog
{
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
    private readonly CancellationToken lifetime;
    private bool saving;
    private bool discard;
    private bool reset;
    internal bool SyncRequested { get; private set; }

    internal SettingsDialog(ProfileSettingsService settings, string profileName, Visibility signedIn,
        bool animationsEnabled, CancellationToken lifetime)
    {
        this.settings = settings;
        this.lifetime = lifetime;
        InitializeComponent();
        WatchingAs.Text = $"Watching as {profileName}";
        Sync.Visibility = signedIn;
        ReducedMotion.Visibility = animationsEnabled ? Visibility.Collapsed : Visibility.Visible;
        Interval.ItemsSource = ProfileSettings.RotationIntervals.Select(seconds => $"{seconds} seconds").ToArray();
        SortOrder.ItemsSource = SortChoices.Select(choice => choice.Label).ToArray();
        WatchFilter.ItemsSource = FilterChoices.Select(choice => choice.Label).ToArray();
        Populate(settings.Current);
    }

    private void Populate(ProfileSettings value)
    {
        Rotate.IsOn = value.RotateFeatured;
        Interval.IsEnabled = value.RotateFeatured;
        Interval.SelectedIndex = ProfileSettings.RotationIntervals.ToList().IndexOf(value.RotationSeconds);
        ContinueWatching.IsOn = value.ShowContinueWatching;
        Fullscreen.IsOn = value.StartFullscreen;
        SortOrder.SelectedIndex = Array.FindIndex(SortChoices, choice => choice.Value == value.Sort);
        WatchFilter.SelectedIndex = Array.FindIndex(FilterChoices, choice => choice.Value == value.Filter);
    }

    private void RotationChanged(object sender, RoutedEventArgs args) => Interval.IsEnabled = Rotate.IsOn;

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
        if (saving) { args.Cancel = true; return; }
        if (discard || lifetime.IsCancellationRequested) return;
        var draft = new ProfileSettings(Rotate.IsOn, ProfileSettings.RotationIntervals[Interval.SelectedIndex],
            ContinueWatching.IsOn, Fullscreen.IsOn, SortChoices[SortOrder.SelectedIndex].Value,
            FilterChoices[WatchFilter.SelectedIndex].Value);
        if (!reset && draft == settings.Current) return;

        // Finish saving this profile before the host can open a provider dialog, sync or sign out.
        var deferral = args.GetDeferral();
        saving = true;
        Fields.IsHitTestVisible = false;
        try
        {
            await settings.SaveAsync(draft, lifetime);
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
