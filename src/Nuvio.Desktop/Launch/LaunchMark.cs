using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Nuvio.Desktop;

internal static class LaunchMark
{
    // The original 60 fps animation, rendered once at 2x by RenderMark.cjs.
    private const int Columns = 8, Rows = 9, Frames = Columns * Rows, Tile = 168;
    // Start the next page's entrance as the logo fades. Session restoration runs in parallel.
    internal static Task Revealing { get; private set; } = Task.CompletedTask;

    internal static void Show(Grid root)
    {
        if (!DesktopMotion.EffectsEnabled) return;

        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Revealing = ready.Task;
        var sheet = new Image { Width = Columns * Tile, Height = Rows * Tile };
        var viewport = new Canvas
        {
            Width = Tile, Height = Tile,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Clip = new RectangleGeometry { Rect = new(0, 0, Tile, Tile) },
            Children = { sheet }
        };
        var layer = new Grid
        {
            Background = root.Background, FlowDirection = FlowDirection.LeftToRight,
            Children = { viewport }
        };
        // Stay below the title bar shade while the real page loads and receives focus.
        root.Children.Insert(root.Children.Count - 1, layer);
        ElementCompositionPreview.SetIsTranslationEnabled(sheet, true);
        var image = ElementCompositionPreview.GetElementVisual(sheet);
        var background = ElementCompositionPreview.GetElementVisual(layer);
        var compositor = image.Compositor;
        var step = compositor.CreateStepEasingFunction(1);
        step.IsFinalStepSingleFrame = true;
        var frames = compositor.CreateVector3KeyFrameAnimation();
        frames.Duration = TimeSpan.FromSeconds(Frames / 60d);
        for (var i = 0; i < Frames; i++)
            frames.InsertKeyFrame((float)i / Frames, new(-(i % Columns) * Tile, -(i / Columns) * Tile, 0), step);
        frames.InsertKeyFrame(1, new(-(Columns - 1) * Tile, -(Rows - 1) * Tile, 0), step);

        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.Duration = TimeSpan.FromMilliseconds(DesktopMotion.Fast);
        fade.InsertKeyFrame(0, 1);
        fade.InsertKeyFrame(1, 0, compositor.CreateCubicBezierEasingFunction(new(.4f, 0), new(.2f, 1)));

        var dismissed = false;
        DesktopMotion.EffectsChanged += CheckMotion;
        layer.PointerPressed += SkipPointer;
        root.PreviewKeyDown += Skip;
        root.Unloaded += Unload;
        sheet.ImageFailed += Failed;
        sheet.ImageOpened += Opened;
        sheet.Source = new BitmapImage(new Uri("ms-appx:///Assets/LaunchMark.png"));

        void Opened(object sender, RoutedEventArgs args)
        {
            sheet.ImageOpened -= Opened;
            var playback = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
            playback.Completed += (_, _) =>
            {
                if (dismissed) return;
                ready.TrySetResult();
                var exit = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
                exit.Completed += (_, _) => Dismiss();
                background.StartAnimation("Opacity", fade);
                exit.End();
            };
            image.StartAnimation("Translation", frames);
            playback.End();
        }

        void CheckMotion()
        {
            if (!DesktopMotion.EffectsEnabled) Dismiss();
        }

        void SkipPointer(object sender, PointerRoutedEventArgs args) => Dismiss();
        void Skip(object sender, KeyRoutedEventArgs args) => Dismiss();
        void Unload(object sender, RoutedEventArgs args) => Dismiss();
        void Failed(object sender, ExceptionRoutedEventArgs args) => Dismiss();

        void Dismiss()
        {
            if (dismissed) return;
            dismissed = true;
            DesktopMotion.EffectsChanged -= CheckMotion;
            ready.TrySetResult();
            sheet.ImageOpened -= Opened;
            sheet.ImageFailed -= Failed;
            root.Unloaded -= Unload;
            root.PreviewKeyDown -= Skip;
            layer.PointerPressed -= SkipPointer;
            image.StopAnimation("Translation");
            background.StopAnimation("Opacity");
            if (root.IsLoaded) root.Children.Remove(layer);
        }
    }
}
