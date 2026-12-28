using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Nuvio.Application.Updates;
using Nuvio.Windows.Integration;
using Windows.Graphics;
using Windows.Graphics.Imaging;

namespace Nuvio.Desktop.Integration;

public sealed partial class UpdatesDialog
{
    // Opt-in native build only. The data source never contacts a release service.
    internal static async Task CheckLayoutAsync(Window window, List<string> results)
    {
        var output = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "dialogs", Strings.Locale));
        var root = new Grid { FlowDirection = Strings.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight };
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        root.Loaded += (_, _) => ready.TrySetResult();
        window.Content = root;
        window.Activate();
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var feed = new SyntheticRelease();
        var center = new UpdateCenter(new UpdateService(feed, "0.1.44-beta"), feed, "0.1.44-beta");
        center.Save(center.Preferences with { CheckAtLaunch = true });
        using (var settings = new UpdatesDialog(center, true))
            await Capture(settings, "updates");
        await center.CheckAsync(true, default);
        using (var offer = new UpdatesDialog(center, true))
            await Capture(offer, "release");
        // Sandbox mode disables shortcut writes and the real notification area.
        var diagnostics = new LocalDiagnostics(output.FullName, TimeProvider.System);
        await Capture(new WindowsDialog(new(), diagnostics, true, null, _ => null), "windows");

        async Task Capture(ContentDialog dialog, string name)
        {
            var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var unloaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            dialog.Opened += (_, _) => opened.TrySetResult();
            dialog.Unloaded += (_, _) => unloaded.TrySetResult();
            dialog.XamlRoot = root.XamlRoot;
            var showing = dialog.ShowDismissibleAsync();
            try
            {
                await opened.Task.WaitAsync(TimeSpan.FromSeconds(10));
                foreach (var size in new[] { new SizeInt32(620, 850), new SizeInt32(1540, 1220) })
                {
                    window.AppWindow.ResizeClient(size);
                    // Allow the native popup entrance and layout transitions to finish before reading pixels.
                    await Task.Delay(450);
                    var bitmap = new RenderTargetBitmap();
                    await bitmap.RenderAsync(dialog);
                    var state = $"{name}-{size.Width}";
                    await SaveImage(bitmap, Path.Combine(output.FullName, state + ".png"));
                    if (dialog.FlowDirection != root.FlowDirection)
                        throw new InvalidOperationException($"Wrong reading direction in {state}.");
                    if (Descendants(dialog).OfType<TextBlock>().FirstOrDefault(t => t.IsTextTrimmed) is { } clipped)
                        throw new InvalidOperationException($"Trimmed text in {state}: {clipped.Text}");
                    var actions = Descendants(dialog).OfType<Button>()
                        .Where(b => (b.Name is "PrimaryButton" or "CloseButton") && b.ActualWidth > 0).ToArray();
                    if (actions.Length != (name == "windows" ? 2 : 1) || actions.Any(b => Math.Abs(b.ActualHeight - 40) > 1))
                        throw new InvalidOperationException($"Unexpected footer action size or count in {state}.");
                    if (dialog.Content is not ScrollViewer viewer || viewer.ScrollableWidth > 1)
                        throw new InvalidOperationException($"Unexpected horizontal overflow in {state}.");
                    if (viewer.ScrollableHeight > 1)
                    {
                        await ScrollToAsync(viewer, viewer.ScrollableHeight, state);
                        await bitmap.RenderAsync(dialog);
                        await SaveImage(bitmap, Path.Combine(output.FullName, state + "-end.png"));
                        await ScrollToAsync(viewer, 0, state);
                    }
                    results.Add($"{Strings.Locale} {state} {bitmap.PixelWidth}x{bitmap.PixelHeight} {root.FlowDirection}");
                }
            }
            finally
            {
                dialog.Hide();
                await showing;
                // ShowAsync can complete while the popup still has a visual tree.
                // Keep the window available until WinUI has released that tree.
                if (dialog.IsLoaded)
                    await unloaded.Task.WaitAsync(TimeSpan.FromSeconds(10));
            }
        }
    }

    private static async Task ScrollToAsync(ScrollViewer viewer, double offset, string state)
    {
        viewer.ChangeView(null, offset, null, disableAnimation: true);
        for (var attempt = 0; attempt < 40; attempt++)
        {
            await Task.Delay(25);
            if (Math.Abs(viewer.VerticalOffset - offset) < 1) return;
        }
        throw new InvalidOperationException($"Could not scroll {state} to {offset}.");
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    internal static async Task SaveImage(RenderTargetBitmap bitmap, string path)
    {
        using var file = File.Create(path);
        using var stream = file.AsRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96, 96, (await bitmap.GetPixelsAsync()).ToArray());
        await encoder.FlushAsync();
    }
}
