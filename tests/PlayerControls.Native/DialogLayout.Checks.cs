using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Nuvio.Application.Localization;
using Nuvio.Application.Updates;
using Nuvio.Desktop.Home;
using Nuvio.Desktop.Plugins;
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

        var caption = (TitleBarLayout)App.Current.Resources["TitleBarLayout"];
        caption.SetHeight(48);
        Environment.SetEnvironmentVariable("NUVIO_TEST_PROFILE", Guid.NewGuid().ToString("N"));
        using var services = new DesktopServices();
        var profile = services.ForGuest(null);
        var model = new HomeViewModel(profile.Library, profile.Catalog, profile.Saved, profile.Settings, profile.Sync,
            profile.NextUp, [], null, "Test", profile.Tracking, profile.Collections);
        try
        {
            await Capture(new CollectionDialog(model.Collections, model), "collections");
            await Capture(CollectionDialog.WithSampleGroup(model), "collections-filled");
            await Capture(new ProviderDialog(profile.Catalog, null, default), "addons");
            await Capture(new PluginDialog(profile.Plugins, null, default), "plugins");
        }
        finally
        {
            model.Cancel();
            profile.Plugins.Dispose();
        }

        var feed = new SyntheticRelease();
        var center = new UpdateCenter(new UpdateService(feed, "0.1.44-beta"), feed, "0.1.44-beta");
        center.Save(center.Preferences with { CheckAtLaunch = true });
        using (var settings = new UpdatesDialog(center, true))
            await Capture(settings, "updates");
        await center.CheckAsync(true, default);
        using (var offer = new UpdatesDialog(center, true))
            await Capture(offer, "release");
        await CaptureProfileSamples(Capture);
        var host = root.XamlRoot;
        await Capture(DialogPresentation.Prompt(host, Strings[LabelKey.ServersRemoveConfirmTitle],
            Strings.Format(LabelKey.ServersRemoveConfirmMessage, "Media server"), Strings[LabelKey.ServersRemove]), "remove-server");
        await Capture(DialogPresentation.Prompt(host,
            Strings.Format(LabelKey.WindowsActionTarget, Strings[LabelKey.ServersConnect], "Premiumize"), new StackPanel
        {
            Spacing = DesignMetrics.Size("SpaceM"), Children = {
                new PasswordBox { Style = DesignMetrics.Style("DialogPasswordBox"), Header = Strings[LabelKey.WindowsCloudKey] },
                new TextBox { Style = DesignMetrics.Style("DialogTextBox"), Header = Strings[LabelKey.WindowsTrackerClientId] },
                new TextBlock { Style = DesignMetrics.Style("SecondaryBody"), Text = Strings[LabelKey.WindowsCloudSignIn] } }
        }, Strings[LabelKey.ServersConnect], Strings[LabelKey.WindowsCloudCode]), "cloud");
        await Capture(DialogPresentation.Prompt(host, Strings[LabelKey.WindowsAddDownload],
            new ScrollViewer { Content = new StackPanel { Spacing = 12, Children = {
                new TextBox { Style = DesignMetrics.Style("DialogTextBox"), Header = Strings[LabelKey.WindowsVideoTitle] },
                new TextBox { Style = DesignMetrics.Style("DialogTextBox"), Header = $"{Strings[LabelKey.WindowsDirectVideo]} · URL" } } } },
            Strings[LabelKey.AudioSyncModelDownload]), "download");
        await Capture(DialogPresentation.Prompt(host, Strings[LabelKey.WindowsInstallFailed],
            "The update could not be installed.", close: Strings[LabelKey.ActionDone]), "update-error");
        await Capture(DialogPresentation.Prompt(host, "Could not open the catalog",
            "Check films.json and the artwork in the selected folder.", close: "Close"), "catalog-error");
        caption.SetHeight(0);

        async Task Capture(ContentDialog dialog, string name)
        {
            var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            dialog.Opened += (_, _) => opened.TrySetResult();
            dialog.XamlRoot = root.XamlRoot;
            var showing = dialog.ShowDismissibleAsync();
            try
            {
                await opened.Task.WaitAsync(TimeSpan.FromSeconds(10));
                foreach (var size in new[] { new SizeInt32(420, 560), new SizeInt32(360, 430), new SizeInt32(1268, 814) })
                {
                    var scale = root.XamlRoot.RasterizationScale;
                    window.AppWindow.ResizeClient(new((int)(size.Width * scale), (int)(size.Height * scale)));
                    for (int i = 0; i < 80 && Math.Abs(root.ActualWidth - size.Width) > 1; i++) await Task.Delay(25);
                    // Only the first capture has a popup entrance animation.
                    await Task.Delay(size.Width == 420 ? 350 : 100);
                    var bitmap = new RenderTargetBitmap();
                    var card = DialogPresentation.Part(dialog, "BackgroundElement")!;
                    await bitmap.RenderAsync(card);
                    var state = $"{name}-{size.Width}";
                    await SaveImage(bitmap, Path.Combine(output.FullName, state + ".png"));
                    var limit = name switch
                    {
                        "collections" or "collections-filled" or "server" => 484,
                        "party" => 424,
                        _ => 564
                    };
                    var origin = card.TransformToVisual(dialog).TransformPoint(default);
                    var commands = DialogPresentation.Part(dialog, "CommandSpace");
                    results.Add($"{state} card {card.ActualWidth} × {card.ActualHeight}, inset {card.Margin}, actions {commands?.ActualWidth}/{commands?.MaxWidth}");
                    if (card.Margin.Top != caption.Inset.Top || DialogPresentation.Part(dialog, "DialogBackdrop") == null)
                        throw new InvalidOperationException($"Missing caption clearance or outside click target in {state}.");
                    if (Math.Abs(root.ActualWidth - size.Width) > 1 || Math.Abs(root.ActualHeight - size.Height) > 1 ||
                        card.ActualWidth < 287 || card.ActualWidth > limit ||
                        card.ActualWidth > root.ActualWidth - 12 || origin.Y < caption.Inset.Top - 1 ||
                        origin.Y + card.ActualHeight > root.ActualHeight + 1)
                        throw new InvalidOperationException($"Oversized {state} at {origin}: {card.ActualWidth} × {card.ActualHeight} in {root.ActualWidth} × {root.ActualHeight}.");
                    if (name == "collections" && card.ActualHeight > 248)
                        throw new InvalidOperationException($"Empty editor should fit a single row in {state}: {card.ActualWidth} × {card.ActualHeight}.");
                    if (name == "collections-filled" && ((StackPanel)dialog.FindName("Existing")).Visibility != Visibility.Visible)
                        throw new InvalidOperationException($"Missing populated editor in {state}.");
                    DesignGallery.CheckHovers(dialog, state, results);
                    if (dialog.FlowDirection != root.FlowDirection)
                        throw new InvalidOperationException($"Wrong reading direction in {state}.");
                    if (Descendants(dialog).OfType<TextBlock>().FirstOrDefault(t => t.IsTextTrimmed) is { } clipped)
                        throw new InvalidOperationException($"Trimmed text in {state}: {clipped.Text}");
                    var actions = Descendants(dialog).OfType<Button>()
                        .Where(b => (b.Name is "PrimaryButton" or "SecondaryButton" or "CloseButton") && b.ActualWidth > 0).ToArray();
                    var count = new[] { dialog.PrimaryButtonText, dialog.SecondaryButtonText, dialog.CloseButtonText }
                        .Count(text => !string.IsNullOrEmpty(text));
                    if (actions.Length != count || actions.Any(b => Math.Abs(b.ActualHeight - 40) > 1 || b.ActualWidth > 190))
                        throw new InvalidOperationException($"Unexpected footer action size or count in {state}: {string.Join(", ", actions.Select(b => $"{b.Name} {b.ActualWidth} × {b.ActualHeight}"))}.");
                    var viewer = dialog.Content as ScrollViewer ?? (ScrollViewer?)DialogPresentation.Part(dialog, "ContentScrollViewer");
                    if (viewer?.ScrollableWidth > 1)
                        throw new InvalidOperationException($"Unexpected horizontal overflow in {state}.");
                    if (viewer is { ScrollableHeight: > 1 })
                    {
                        await ScrollToAsync(viewer, viewer.ScrollableHeight, state);
                        await bitmap.RenderAsync(card);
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
