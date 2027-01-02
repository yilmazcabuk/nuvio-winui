using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Nuvio.Application.Player;
using global::Windows.Media.Editing;

namespace Nuvio.Desktop.Player;

public sealed partial class PlayerView
{
    private readonly Dictionary<int, BitmapImage> thumbnails = [];
    private readonly Queue<int> previewOrder = new();
    private MediaComposition? previewVideo;
    private CancellationTokenSource? previewWork;
    private int previewSecond = -1;
    private bool previewsUnavailable;
    private double previewFraction;

    private void PositionPreview()
    {
        double width = SeekTrack.ActualWidth;
        SeekBubble.Measure(new(width, double.PositiveInfinity));
        double bubble = SeekBubble.DesiredSize.Width;
        _seekBubble.X = Math.Clamp(previewFraction * width - bubble / 2, 0, Math.Max(0, width - bubble));
    }

    private void RequestPreview(TimeSpan position)
    {
        if (_custom.PreviewWidth == 0 || previewsUnavailable || _player is not ILocalSeekPreview { LocalVideoPath: { } path }) return;
        if (PlayerStage.ActualHeight < 320 || SeekTrack.ActualWidth < PreviewFrame.Width + 24)
        {
            ResetThumbnail();
            return;
        }
        var second = (int)Math.Clamp(position.TotalSeconds, 0, int.MaxValue);
        if (previewSecond == second) return;
        previewSecond = second;
        if (thumbnails.TryGetValue(second, out var cached))
        {
            ShowThumbnail(cached);
            return;
        }
        PreviewFrame.Visibility = Visibility.Collapsed;
        PreviewPicture.Source = null;
        // Coalesce pointer moves. Only one decoder operation can be in flight for this view.
        if (previewWork == null) _ = DecodePreviewsAsync(path);
    }

    private async Task DecodePreviewsAsync(string path)
    {
        using var work = previewWork = new CancellationTokenSource();
        try
        {
            while (previewSecond >= 0 && !_detached && !thumbnails.ContainsKey(previewSecond))
            {
                int second = previewSecond;
                await Task.Delay(110, work.Token);
                if (second != previewSecond) continue;
                if (previewVideo == null)
                {
                    var clip = await DesktopServices.OpenLocalPreviewAsync(path, work.Token);
                    work.Token.ThrowIfCancellationRequested();
                    if (clip == null || clip.OriginalDuration <= TimeSpan.Zero)
                    {
                        previewsUnavailable = true;
                        return;
                    }
                    previewVideo = new MediaComposition();
                    previewVideo.Clips.Add(clip);
                }
                if (second != previewSecond) continue;
                var time = TimeSpan.FromSeconds(Math.Min(second, Math.Max(0, previewVideo.Duration.TotalSeconds - .1)));
                using var frame = await previewVideo.GetThumbnailAsync(time, 240, 135,
                    VideoFramePrecision.NearestKeyFrame).AsTask(work.Token);
                if (second != previewSecond) continue;
                var image = new BitmapImage { DecodePixelWidth = 240 };
                await image.SetSourceAsync(frame).AsTask(work.Token);
                work.Token.ThrowIfCancellationRequested();
                if (thumbnails.Count == 12) thumbnails.Remove(previewOrder.Dequeue());
                thumbnails[second] = image;
                previewOrder.Enqueue(second);
                if (second == previewSecond) ShowThumbnail(image);
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Media Foundation may not support a format the main player decodes. Keep the time and chapter.
            if (!work.IsCancellationRequested) previewsUnavailable = true;
        }
        finally
        {
            previewWork = null;
            if (work.IsCancellationRequested && !_detached && previewSecond >= 0 && !thumbnails.ContainsKey(previewSecond))
                _ = DecodePreviewsAsync(path);
        }
    }

    private void ShowThumbnail(BitmapImage image)
    {
        PreviewPicture.Source = image;
        PreviewFrame.Visibility = Visibility.Visible;
        PositionPreview();
    }

    private void ResetThumbnail()
    {
        previewSecond = -1;
        previewWork?.Cancel();
        PreviewPicture.Source = null;
        PreviewFrame.Visibility = Visibility.Collapsed;
        if (!_detached) return;
        thumbnails.Clear();
        previewOrder.Clear();
        previewVideo = null;
    }
}
