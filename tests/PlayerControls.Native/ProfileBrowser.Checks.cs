using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Library;
using Nuvio.Desktop.Details;
using Nuvio.Desktop.Settings;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Home;

internal sealed partial class ProfileBrowser
{
    internal static async Task CheckRoutesAsync(Window window, List<string> results)
    {
        Environment.SetEnvironmentVariable("NUVIO_TEST_PROFILE", Guid.NewGuid().ToString("N"));
        using var services = new DesktopServices();
        var profile = services.ForGuest(null);
        var model = new HomeViewModel(profile.Library, profile.Catalog, profile.Saved, profile.Settings, profile.Sync,
            profile.NextUp, [], null, "Fixture", profile.Tracking, profile.Collections);
        var screen = new ContentControl();
        var overlay = new ContentControl { Visibility = Visibility.Collapsed };
        var host = new ProfileBrowser(profile, new VideoPicker(window), screen, overlay, window.AppWindow, model, () => {}, () => {});
        var root = new Grid { Children = { screen, overlay } };
        screen.Content = host.home;
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        root.Loaded += (_, _) => loaded.TrySetResult();
        window.Content = root;
        window.Activate();
        await loaded.Task.WaitAsync(TimeSpan.FromSeconds(8));
        await Task.Delay(350);
        try
        {
            var field = new TextBox { Text = "Selected folder", Margin = new Thickness(0, 500, 0, 800) };
            var view = new ScrollViewer { Content = field, Height = 320, Width = 450 };
            var loads = 0;
            view.Loaded += (_, _) => loads++;
            host.ShowOverlay(view);
            await Task.Delay(350);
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
            Invoke((Button)DialogPresentation.Part(setup, "DialogBackdrop")!);
            await host.home.DialogClosed.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Delay(300);
            Check(host.CurrentPage == details && overlay.IsEnabled && ReferenceEquals(FocusManager.GetFocusedElement(root.XamlRoot), play),
                "Closing setup keeps the title and returns focus to Play");
            host.GoBack();

            var catalog = new ProfileCatalog(profile.Catalog.Streams, new Saved());
            await catalog.RestoreAsync();
            var dialog = new ProviderDialog(catalog, null, default) { XamlRoot = root.XamlRoot };
            var showing = dialog.ShowDismissibleAsync();
            await Task.Delay(550);
            try
            {
                var selection = (ComboBox)dialog.FindName("Selection");
                var names = selection.Items.Cast<string>().ToArray();
                Check(names.Distinct().Count() == 2 && names.All(n => !n.Contains("private")),
                    "Same-host configurations have distinct labels with no path or token");
                selection.SelectedIndex = 1;
                Invoke((Button)dialog.FindName("Remove"));
                await Task.Delay(150);
                Check(!selection.IsEnabled && ((TextBlock)dialog.FindName("Target")).Text.Contains(names[1])
                    && catalog.Installed.Count == 2, "Remove identifies the exact installation before changing it");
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
            foreach (var theme in Enum.GetValues<ProfileTheme>())
            {
                ProfileAppearance.Apply(new(ColorTheme: theme));
                Check(Ratio("AccentForeground", "Accent") >= 4.5 && Ratio("SelectionForeground", "Selection") >= 4.5 &&
                    new[] { "Surface", "PosterSurface", "ElevatedSurface" }.All(bg =>
                        Ratio("SecondaryText", bg) >= 4.5 && Ratio("MutedText", bg) >= 4.5),
                    $"{theme} text, badge and selection contrast");
            }
        }
        finally
        {
            ProfileAppearance.Reset();
            await host.StopAsync();
            window.Content = null;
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
