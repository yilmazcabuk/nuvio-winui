using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Accounts;
using Nuvio.Application.Details;
using Nuvio.Application.Library;
using Nuvio.Desktop.Details;
using Nuvio.Desktop.Settings;
using Nuvio.Domain.Settings;
using Nuvio.Domain.Playback;
using Nuvio.Infrastructure.Metadata;
using Nuvio.Infrastructure.Streams;
using Nuvio.Windows.Artwork;
using Nuvio.Windows.Integration;
using global::Windows.UI.ViewManagement;

namespace Nuvio.Desktop.Home;

internal sealed partial class ProfileBrowser
{
    internal static async Task CheckRoutesAsync(Window window, List<string> results)
    {
        Environment.SetEnvironmentVariable("NUVIO_TEST_PROFILE", Guid.NewGuid().ToString("N"));
        using var services = new DesktopServices();
        var profile = services.ForGuest(null);
        using var addons = new AddonStreamProvider();
        using var client = new HttpClient();
        var invitation = new InvitationFixture();
        profile = profile with
        {
            Party = new(invitation, new("guest", 1, "Guest", false), TimeProvider.System, _ => { }, _ => Task.CompletedTask),
            Catalog = new(new(invitation), invitation),
            CreatePlayback = _ => new(new(new Infrastructure.Playback.JsonPlaybackProgressStore(profile.DirectoryPath),
                TimeProvider.System), invitation),
            Details = new DetailService(profile.Catalog, new MetadataProvider(addons, client, "", ""),
                new ProtectedMetadataStore(profile.DirectoryPath, b => b, b => b), TimeProvider.System, Random.Shared,
                filmography: new SampleCredits())
        };
        var backend = new SyncFixture();
        var empty = new InitialLoadFixture();
        var model = new HomeViewModel(profile.Library, new ProfileCatalog(profile.Catalog.Streams, empty),
            profile.Saved, profile.Settings, backend,
            profile.NextUp, [], null, "Fixture", profile.Tracking, profile.Collections);
        var screen = new ContentControl();
        // Match MainWindow. The viewport sets the poster widths, so a content-sized host
        // would feed the measured width of the posters back into the next layout pass.
        var overlay = new ContentControl
        {
            Visibility = Visibility.Collapsed,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch
        };
        var host = new ProfileBrowser(profile, new VideoPicker(window), screen, overlay, window.AppWindow, model, () => {}, () => {});
        var root = new Grid { Children = { screen, overlay } };
        var messages = model.Notices;
        root.Children.Add(messages.View);
        messages.View.VerticalAlignment = VerticalAlignment.Top;
        screen.Content = host.home;
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        root.Loaded += (_, _) => loaded.TrySetResult();
        window.Content = root;
        window.Activate();
        await loaded.Task.WaitAsync(TimeSpan.FromSeconds(8));
        await Task.Delay(350);
        try
        {
            model.BeginProfileLoad();
            var loading = model.RestoreAsync();
            await empty.Reading.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Delay(80);
            Check(model.WaitingForTitles && model.Empty == Visibility.Collapsed &&
                ((StackPanel)host.home.FindName("InitialLoading")).Visibility == Visibility.Visible,
                "Initial restore shows progress and hides empty-library actions");
            empty.Release.TrySetResult();
            await loading;
            await model.ReloadAsync();
            model.EndProfileLoad(failed: false);
            await Task.Delay(60);
            Check(model.LoadFailure == Visibility.Visible && model.Empty == Visibility.Collapsed &&
                ((StackPanel)host.home.FindName("FailedLoading")).Visibility == Visibility.Visible,
                "A failed load offers retry instead of an empty library");
            await model.RetryTitlesAsync();
            Check(model.Empty == Visibility.Visible && model.LoadFailure == Visibility.Collapsed &&
                !model.WaitingForTitles, "A successful empty retry reveals library actions");
            await CheckWindowsSettings();

            var first = new PlaybackSession(1, "first", "a", "A");
            var second = new PlaybackSession(1, "second", "b", "B");
            messages.ReportPlayback(first, saved: false);
            messages.ReportPlayback(first, saved: false);
            model.RequestSync(reconcile: true);
            Check(messages.Sync.IsOpen && !messages.Sync.IsClosable && messages.Playback.IsOpen,
                "Sync progress and a save failure are independent shell notices");
            backend.Response.TrySetResult(new(ProfileResources.None, ProfileResources.History));
            await model.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Delay(120);
            messages.ReportPlayback(second, saved: false);
            messages.ReportPlayback(second, saved: true);
            Check(messages.Playback.IsOpen && messages.Playback.Title == "A" &&
                messages.Sync.IsOpen && messages.Sync.ActionButton == messages.Retry, "Only a matching checkpoint clears a warning");
            var field = new TextBox { Text = "Selected folder", Margin = new Thickness(0, 500, 0, 800) };
            var view = new ScrollViewer { Content = field, Height = 320, Width = 450 };
            var loads = 0;
            view.Loaded += (_, _) => loads++;
            host.ShowOverlay(view);
            await Task.Delay(350);
            Check(messages.Playback.IsLoaded && messages.Playback.IsOpen, "Save feedback survives navigation above the overlay");
            messages.ReportPlayback(first, saved: true);
            Check(!messages.Playback.IsOpen && messages.Sync.IsOpen, "Deduplicated save recovery leaves sync actionable");
            Invoke(messages.Retry);
            await Task.Delay(180);
            Check(backend.Attempts == 2 && messages.Sync.IsOpen && messages.Sync.Severity == InfoBarSeverity.Success &&
                messages.Sync.ActionButton == null,
                "A successful manual retry removes the retry action");
            messages.EndSync(ProfileResources.Library, manual: false);
            messages.Sync.IsOpen = false;
            messages.EndSync(ProfileResources.Library, manual: false);
            Check(!messages.Sync.IsOpen, "An unchanged sync failure does not reopen a dismissed notice");
            messages.EndSync(ProfileResources.Library | ProfileResources.Preferences, manual: false);
            Check(messages.Sync.IsOpen && messages.Sync.ActionButton == messages.Retry,
                "A new failure reopens the same notice even if another category is unresolved");
            messages.EndSync(ProfileResources.None, manual: false);
            view.ChangeView(null, 400, null, true);
            field.Focus(FocusState.Keyboard);
            await Task.Delay(250);
            var offset = view.VerticalOffset;
            host.ShowDownloads();
            await Task.Delay(350);
            if (host.CurrentPage is not IBackTarget { CanGoBack: true } downloads)
                throw new InvalidOperationException("Downloads needs a title bar Back action.");
            downloads.GoBack();
            await Task.Delay(350);
            Check(host.CurrentPage == view && loads == 1 && offset > 0 && Math.Abs(view.VerticalOffset - offset) < 1,
                "Downloads returns to the original page and scroll position");
            Check(ReferenceEquals(FocusManager.GetFocusedElement(root.XamlRoot), field), "Back restores keyboard focus");
            host.GoBack();
            Check(host.CurrentPage == null && screen.Visibility == Visibility.Visible && !host.home.CanGoBack,
                "Returning to Home clears the title bar Back action");

            host.Inspect(new(new("movie-fixture", "movie", "Test film"), null, null) { InLibrary = false });
            await Task.Delay(350);
            var details = (DetailsView)host.CurrentPage!;
            var play = (Button)details.FindName("Play");
            play.Focus(FocusState.Keyboard);
            Invoke(play);
            await Task.Delay(650);
            var setup = VisualTreeHelper.GetOpenPopupsForXamlRoot(root.XamlRoot)
                .Select(popup => popup.Child).OfType<ProviderDialog>().Single();
            Check(((TextBlock)setup.FindName("Guidance")).Visibility == Visibility.Visible &&
                ((Grid)setup.FindName("Summary")).Visibility == Visibility.Collapsed, "First playback explains add-on setup");
            DesignGallery.CheckHovers(setup, "First playback setup", Check);
            Invoke((Button)DialogPresentation.Part(setup, "DialogBackdrop")!);
            await host.home.DialogClosed.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Delay(300);
            Check(host.CurrentPage == details && overlay.IsEnabled && ReferenceEquals(FocusManager.GetFocusedElement(root.XamlRoot), play),
                "Closing setup keeps the title and returns focus to Play");
            await host.CheckFilmographyAsync(details, Invoke, Check);
            host.GoBack();

            await host.CheckStreamsArtworkAsync(Check);
            await host.CheckInvitationAsync(invitation, Invoke, Check);

            var catalog = new ProfileCatalog(profile.Catalog.Streams, new Saved());
            await catalog.RestoreAsync();
            var dialog = new ProviderDialog(catalog, null, default) { XamlRoot = root.XamlRoot };
            var showing = dialog.ShowDismissibleAsync();
            await Task.Delay(550);
            try
            {
                var selection = (ComboBox)dialog.FindName("Selection");
                DesignGallery.CheckHovers(dialog, "Provider settings", Check);
                var names = selection.Items.Cast<string>().ToArray();
                Check(names.Distinct().Count() == 2 && names.All(n => !n.Contains("private")),
                    "Same-host configurations have distinct labels with no path or token");
                selection.SelectedIndex = 1;
                Invoke((Button)dialog.FindName("Remove"));
                await Task.Delay(150);
                Check(!selection.IsEnabled && ((TextBlock)dialog.FindName("Target")).Text.Contains(names[1])
                    && catalog.Installed.Count == 2, "Remove identifies the exact installation before changing it");
                DesignGallery.CheckHovers(dialog, "Provider removal", Check);
                Invoke((Button)dialog.FindName("Keep"));
                await Task.Delay(150);
                Check(selection.IsEnabled && catalog.Installed.Count == 2, "Cancel leaves both installations intact");
                var backdrop = (Button)DialogPresentation.Part(dialog, "DialogBackdrop")!;
                var container = DialogPresentation.Part(dialog, "BackgroundElement")!;
                var point = new global::Windows.Foundation.Point(10, dialog.ActualHeight / 2);
                var hits = VisualTreeHelper.FindElementsInHostCoordinates(point, dialog).ToArray();
                Check(backdrop.ActualWidth > container.ActualWidth && !backdrop.IsTabStop && hits.Contains(backdrop),
                    "The outer margin receives clicks without adding a keyboard stop");
                Invoke((Button)dialog.FindName("Remove"));
                await Task.Delay(100);
                Invoke(backdrop);
                Check(await showing.WaitAsync(TimeSpan.FromSeconds(5)) == ContentDialogResult.None &&
                      catalog.Installed.Count == 2 && !dialog.Changed, "Outside click cancels pending removal");
            }
            finally { if (!showing.IsCompleted) dialog.Hide(); await showing; }
            foreach (var light in new[] { true, false })
            {
                ProfileAppearance.ApplyContrast(key => (key is UIElementType.Window or UIElementType.HighlightText) == light
                    ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black);
                Check(Ratio("PrimaryText", "Surface") >= 20 && Ratio("FineBorder", "FieldSurface") >= 20 &&
                    Ratio("PlayerTrack", "PlayerControlsSurface") >= 20 &&
                    Ratio("PlayerInk", "PlayerControlsSurface") >= 20 && Ratio("PlayerSelectionInk", "PlayerSelection") >= 20 &&
                    Ratio("PrimaryText", "ArtworkCaption") >= 20 && Ratio("ErrorText", "ElevatedSurface") >= 20 && Ratio("SelectionForeground", "Selection") >= 20,
                    $"System contrast pairs for {(light ? "light" : "dark")} surfaces");
                var glass = (AcrylicBrush)App.Current.Resources["ArtworkGlass"];
                var rim = (LinearGradientBrush)App.Current.Resources["ArtworkRim"];
                Check(glass.AlwaysUseFallback && glass.FallbackColor == ((SolidColorBrush)App.Current.Resources["Surface"]).Color &&
                    rim.GradientStops.All(stop => stop.Color == ((SolidColorBrush)App.Current.Resources["PrimaryText"]).Color),
                    "Artwork groups switch to an opaque system surface with a solid foreground outline");
            }
            foreach (var theme in Enum.GetValues<ProfileTheme>())
            {
                ProfileAppearance.Apply(new(ColorTheme: theme));
                Check(Ratio("AccentForeground", "Accent") >= 4.5 && Ratio("SelectionForeground", "Selection") >= 4.5 &&
                    new[] { "Surface", "PosterSurface", "ElevatedSurface" }.All(bg =>
                        Ratio("PrimaryText", bg) >= 4.5 && Ratio("SecondaryText", bg) >= 4.5 && Ratio("MutedText", bg) >= 4.5),
                    $"{theme} text, badge and selection contrast");
            }
        }
        finally
        {
            ProfileAppearance.Reset();
            await host.StopAsync();
            window.Content = null;
        }

        async Task CheckWindowsSettings()
        {
            var original = new WindowsPreferences(Icon: WindowIcon.RoseGold);
            var writes = new List<WindowsPreferences>();
            var diagnostics = new LocalDiagnostics(profile.DirectoryPath, TimeProvider.System);
            host.RegisterWindowsSettings(() => new DeviceSettings(original, choices =>
            {
                writes.Add(choices);
                return null;
            }, Diagnostics: diagnostics));
            var caption = (TitleBarLayout)App.Current.Resources["TitleBarLayout"];
            foreach (var save in new[] { false, true })
            {
                Invoke((Button)host.home.FindName("HeaderSettings"));
                await WaitFor(() => caption.DialogSearch?.Page is SettingsDialog, "Home opens Settings");
                var settings = (SettingsDialog)caption.DialogSearch!.Value.Page;
                var device = ((StackPanel)settings.FindName("Links")).Children.OfType<ChoiceButton>()
                    .Single(link => Equals(link.Tag, "DeviceSection"));
                var picker = (ComboBox)settings.FindName("SectionPicker");
                if (picker.Visibility == Visibility.Visible) picker.SelectedItem = device.Content;
                else Invoke(device);
                var icons = (Grid)settings.FindName("IconCards");
                await WaitFor(() => device.Selected && icons.ActualHeight > 0 && icons.Children.Count == 7,
                    "On this PC shows all seven icon choices");
                var graphite = icons.Children.Cast<ChoiceButton>().Single(card => card.Name == icons.Name + WindowIcon.Graphite);
                Invoke(graphite);
                await WaitFor(() => graphite.Selected, "Graphite is selected before opening Windows");

                var link = (Button)settings.FindName("WindowsOptions");
                var panel = (StackPanel)settings.FindName("WindowsPanel");
                Invoke(link);
                await WaitFor(() => ReferenceEquals(caption.DialogSearch?.Page, settings) && device.Selected &&
                    panel.Visibility == Visibility.Visible && panel.ActualHeight > 0 && graphite.Selected,
                    "Windows expands inside On this PC without losing the selected icon");
                var tray = (ToggleSwitch)settings.FindName("Tray");
                Check(tray.IsEnabled && !tray.IsOn, "Windows starts with the saved tray preference");
                tray.IsOn = true;
                Invoke(link);
                await WaitFor(() => panel.Visibility == Visibility.Collapsed && tray.IsOn && graphite.Selected && writes.Count == 0,
                    "Collapsing Windows keeps both changes pending");
                if (!save)
                {
                    Invoke((Button)DialogPresentation.Part(settings, "CloseButton")!);
                    await host.home.DialogClosed.WaitAsync(TimeSpan.FromSeconds(5));
                    Check(writes.Count == 0, "Cancel discards the icon and Windows changes together");
                    continue;
                }

                Invoke(link);
                await WaitFor(() => panel.Visibility == Visibility.Visible && tray.IsOn, "Reopening Windows retains edits");
                ((ToggleSwitch)settings.FindName("ReduceMotion")).IsOn = true;
                ((ToggleSwitch)settings.FindName("Discord")).IsOn = true;
                var id = (TextBox)settings.FindName("ApplicationId");
                var warning = (TextBlock)settings.FindName("WindowsWarning");
                id.Text = "invalid";
                var primary = (Button)DialogPresentation.Part(settings, "PrimaryButton")!;
                Invoke(primary);
                await WaitFor(() => warning.Visibility == Visibility.Visible, "An invalid Discord ID shows a warning");
                await WaitFor(() => id.FocusState != FocusState.Unfocused, "The invalid ID field receives focus");
                Check(ReferenceEquals(caption.DialogSearch?.Page, settings) && writes.Count == 0 && graphite.Selected,
                    "An invalid Discord ID keeps Settings open without saving any edits");
                const string validId = "123456789012345678";
                id.Text = validId;
                Invoke(primary);
                await host.home.DialogClosed.WaitAsync(TimeSpan.FromSeconds(5));
                Check(writes is [var saved] && saved == new WindowsPreferences(true, WindowIcon.Graphite, validId, true),
                    "Save applies the icon, tray, motion and corrected Discord preferences once");
            }

            async Task WaitFor(Func<bool> ready, string description)
            {
                for (int i = 0; i < 160 && !ready(); i++) await Task.Delay(25);
                Check(ready(), description);
            }
        }

        static double Ratio(string text, string surface)
        {
            static double Linear(double value) => value <= .04045 ? value / 12.92 : Math.Pow((value + .055) / 1.055, 2.4);
            static double Light(string brush)
            {
                var color = ((SolidColorBrush)App.Current.Resources[brush]).Color;
                return .05 + .2126 * Linear(color.R / 255d) + .7152 * Linear(color.G / 255d) + .0722 * Linear(color.B / 255d);
            }
            return Math.Max(Light(text), Light(surface)) / Math.Min(Light(text), Light(surface));
        }
        static void Invoke(Button button) =>
            ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
        void Check(bool passed, string message)
        {
            if (!passed) throw new InvalidOperationException(message);
            results.Add(message);
        }
    }

    private async Task CheckStreamsArtworkAsync(Action<bool, string> check)
    {
        var assets = Path.Combine(AppContext.BaseDirectory, "Assets");
        CoverSource.AllowCatalogDirectory(assets);
        try
        {
            var title = new Domain.Accounts.LibraryTitle("series-fixture", "series", "Test series")
                { Logo = new Uri(Path.Combine(assets, "Wordmark.png")).AbsoluteUri };
            var details = new DetailsView(new(title, null, null), true);
            ShowOverlay(details);
            // Direct resume can hide Details before its first image finishes decoding.
            ShowSources(details, new("two", 2, 7, "Game On"), false);
            var view = sources!;
            var artwork = (Image)view.FindName("TitleArtwork");
            var caption = (TextBlock)view.FindName("Title");
            var episode = (TextBlock)view.FindName("Subtitle");
            check(caption.Opacity == 1 && caption.Text == title.Name, "Streams keeps the title while artwork loads");
            var contrast = ProfileAppearance.Contrast.HighContrast;
            for (var i = 0; i < 120 && (!view.IsLoaded || !contrast && artwork.Source == null); i++) await Task.Delay(25);
            view.UpdateLayout();
            check(ReferenceEquals(artwork.Source, details.TitleLogo) && (contrast || artwork.Source != null) &&
                caption.Opacity == (contrast ? 1 : 0) && episode.Visibility == Visibility.Visible && episode.Text.Contains("Game On"),
                "Direct resume shares the Details logo and retains the episode caption");
            view.GoBack();
            view.UpdateLayout();
            check(episode.Visibility == Visibility.Collapsed && ReferenceEquals(artwork.Source, details.TitleLogo),
                "Change episode keeps the series artwork");
            view.Width = 400;
            view.UpdateLayout();
            var panel = (Grid)view.FindName("Panel");
            var top = panel.TransformToVisual(view).TransformPoint(default).Y;
            check(contrast || artwork.ActualHeight is > 0 and <= 44 && artwork.ActualWidth <= view.ActualWidth,
                "The logo fits the compact episode header");
            ProfileAppearance.ApplyContrast(_ => Microsoft.UI.Colors.Black);
            view.UpdateLayout();
            check(artwork.Source == null && caption.Opacity == 1 &&
                Math.Abs(panel.TransformToVisual(view).TransformPoint(default).Y - top) < 1,
                "High contrast restores the series name without moving the episode list");
        }
        finally
        {
            ProfileAppearance.Reset();
            CoverSource.AllowCatalogDirectory(null);
            ShowFeed();
        }
    }

    private sealed class InitialLoadFixture : IProfileCatalogStore
    {
        public readonly TaskCompletionSource Reading = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<SavedCatalog?> ReadAsync(CancellationToken ct)
        {
            if (!Reading.TrySetResult()) return null;
            await Release.Task.WaitAsync(ct);
            throw new IOException("Injected catalog read failure");
        }

        public Task ReplaceAsync(SavedCatalog? catalog, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class SyncFixture : IProfileSync
    {
        public readonly TaskCompletionSource<ProfileSyncResult> Response = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Attempts { get; private set; }

        public Task<ProfileSyncResult> SyncAsync(ProfileResources requested, ProfileResources reconcile, CancellationToken ct)
        {
            // Returning from the invitation player only synchronizes the new checkpoint.
            if (Attempts >= 2 && requested == ProfileResources.History && reconcile == ProfileResources.None)
                return Task.FromResult(new ProfileSyncResult(ProfileResources.None, ProfileResources.None));
            if (requested != ProfileResources.All || reconcile != requested)
                throw new InvalidOperationException("Manual sync must reconcile the whole profile.");
            return ++Attempts == 1 ? Response.Task.WaitAsync(ct)
                : Task.FromResult(new ProfileSyncResult(ProfileResources.None, ProfileResources.None));
        }
    }

    private sealed class Saved : IProfileCatalogStore
    {
        public Task<SavedCatalog?> ReadAsync(CancellationToken ct) =>
            Task.FromResult<SavedCatalog?>(new("https://addon.example/private1/manifest.json", [])
            {
                Others = (SavedCatalog[])[new("https://addon.example/private2/manifest.json", [])]
            });
        public Task ReplaceAsync(SavedCatalog? catalog, CancellationToken ct) => throw new InvalidOperationException();
    }
}
