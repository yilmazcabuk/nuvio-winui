using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Nuvio.Desktop.Accounts;
using Nuvio.Desktop.Artwork;
using Nuvio.Desktop.Home;
using Nuvio.Desktop.Settings;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop;

/// <summary>Production views without shell chrome, using only the repository's offline artwork and a fresh guest.</summary>
internal static class DesignScreens
{
    internal static async Task CaptureAsync(Window window, List<string> results, [CallerFilePath] string source = "")
    {
        var testId = Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable("NUVIO_TEST_PROFILE", testId);
        var sandbox = DesktopServices.ProfileRoot();
        if (Path.GetFileName(sandbox) != testId || Directory.Exists(sandbox))
            throw new InvalidOperationException("A new disposable guest directory is required.");
        var output = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "design-screens"));
        using var services = new DesktopServices();
        var profile = services.ForGuest(null);
        var root = new Grid { Background = (Brush)App.Current.Resources["Surface"], IsHitTestVisible = false };
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        root.Loaded += (_, _) => loaded.TrySetResult();
        window.Content = root;
        window.Activate();
        DesktopMotion.Reduced = true;
        try
        {
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10));
            root.Children.Add(new SignInView(new SignInViewModel(services.Accounts, "", () => { }, (_, _) => { })));
            await Capture("sign-in", root);
            await Home("guest", "Library", []);
            var directory = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, "../VisualFixtures"));
            var catalog = await DesktopServices.ReadCatalogAsync(directory, default);
            await Home("home", catalog.Name, catalog.Titles);
        }
        finally
        {
            window.Content = null;
            DesktopServices.ResetCatalog();
            await profile.Downloads.StopAsync();
            profile.Tracking?.Dispose();
            profile.Plugins.Dispose();
            profile.Cloud.Dispose();
            if (Directory.Exists(sandbox)) Directory.Delete(sandbox, recursive: true);
        }

        async Task Home(string name, string shelf, IReadOnlyList<LibraryTitle> titles)
        {
            var model = new HomeViewModel(profile.Library, profile.Catalog, profile.Saved, profile.Settings, profile.Sync,
                profile.NextUp, titles, null, shelf, profile.Tracking, profile.Collections);
            var page = new HomeView(model, window.AppWindow.Id);
            root.Children.Clear();
            root.Children.Add(page);
            try
            {
                await model.RestoreAsync();
                await model.ReloadAsync();
                if (titles.Count != 0)
                {
                    var hero = (CoverImage)page.FindName("HeroImage");
                    var probe = new Image();
                    for (var i = 0; i < 120 && !hero.CopyPictureTo(probe); i++) await Task.Delay(25);
                    if (probe.Source == null) throw new InvalidOperationException("Offline banner did not load.");
                }
                await Capture(name, root);
                if (titles.Count != 0)
                {
                    var tab = new ButtonAutomationPeer((Button)page.FindName("LibraryTab"));
                    ((IInvokeProvider)tab.GetPattern(PatternInterface.Invoke)).Invoke();
                    await Task.Delay(100);
                    var tools = (LibraryToolbar)page.FindName("LibraryTools");
                    if (tools.Visibility != Visibility.Visible || model.Results.Count != titles.Count ||
                        !await tools.SaveAsync(LibrarySort.TitleDescending, LibraryFilter.Unwatched))
                        throw new InvalidOperationException("Could not display the offline library with active filters.");
                    await Capture("library", root);
                    return;
                }

                var dialog = new SettingsDialog(model.Settings, new WindowsSettingsPicker(window.AppWindow.Id),
                    model.ProfileName, model.CanSync, true, model.Lifetime, model.Tracking, model.ProviderLabel, model.SignOutLabel)
                    { XamlRoot = root.XamlRoot };
                var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                dialog.Opened += (_, _) => opened.TrySetResult();
                var showing = dialog.ShowAsync().AsTask();
                try
                {
                    await opened.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    // Capture only the opaque settings surface. The native popup's dimmer is a separate visual.
                    await Capture("settings", DialogPresentation.Part(dialog, "BackgroundElement")!);
                }
                finally { dialog.Hide(); await showing; }
            }
            finally { model.Cancel(); }
        }

        async Task Capture(string name, FrameworkElement view)
        {
            var scale = root.XamlRoot.RasterizationScale;
            foreach (var (width, height) in new[] { (1200, 780), (420, 700) })
            {
                window.AppWindow.ResizeClient(new((int)(width * scale), (int)(height * scale)));
                await Task.Delay(450);
                if (Math.Abs(root.ActualWidth - width) > 1 || Math.Abs(root.ActualHeight - height) > 1)
                    throw new InvalidOperationException($"Unexpected viewport for {name} at {width} × {height}.");
                if (name is "sign-in" or "guest")
                {
                    var page = (FrameworkElement)root.Children[0];
                    foreach (var key in name == "sign-in" ? new[] { "FormBox", "RevealButton", "ServerPicker" } :
                        new[] { "GuestVideo", "GuestProvider" })
                    {
                        var part = (FrameworkElement)page.FindName(key);
                        var bounds = part.TransformToVisual(root).TransformBounds(new(0, 0, part.ActualWidth, part.ActualHeight));
                        if (bounds.Width <= 0 || bounds.Height <= 0 || bounds.X < -1 || bounds.Y < -1 ||
                            bounds.Right > width + 1 || bounds.Bottom > height + 1)
                            throw new InvalidOperationException($"{key} does not fit the {width} × {height} preview. Bounds {bounds}.");
                    }
                }
                var bitmap = new RenderTargetBitmap();
                await bitmap.RenderAsync(view);
                var file = $"{name}-{width}.png";
                await Integration.UpdatesDialog.SaveImage(bitmap, Path.Combine(output.FullName, file));
                results.Add($"{file} {bitmap.PixelWidth} × {bitmap.PixelHeight}");
            }
        }
    }
}
