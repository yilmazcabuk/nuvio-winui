using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Nuvio.Windows.Artwork;
using global::Windows.Storage;
using global::Windows.Storage.FileProperties;

namespace Nuvio.Desktop.Artwork;

/// <summary>A recyclable poster or hero image. Missing artwork leaves the host's fallback visible.</summary>
public sealed partial class CoverImage : UserControl
{
    public static readonly DependencyProperty SourcePathProperty = DependencyProperty.Register(
        nameof(SourcePath), typeof(string), typeof(CoverImage), new PropertyMetadata(null, SourceChanged));
    public static readonly DependencyProperty DecodeWidthProperty = DependencyProperty.Register(
        nameof(DecodeWidth), typeof(int), typeof(CoverImage), new PropertyMetadata(480, SourceChanged));
    public static readonly DependencyProperty VideoPathProperty = DependencyProperty.Register(
        nameof(VideoPath), typeof(string), typeof(CoverImage), new PropertyMetadata(null, SourceChanged));
    public static readonly DependencyProperty BuiltInServerProperty = DependencyProperty.Register(
        nameof(BuiltInServer), typeof(string), typeof(CoverImage), new PropertyMetadata(null, SourceChanged));

    // Set only for native profile catalog entries, never for an add-on poster or custom URL.
    public string? BuiltInServer
    {
        get => (string?)GetValue(BuiltInServerProperty);
        set => SetValue(BuiltInServerProperty, value);
    }

    // Only library files selected on this PC may use the Windows thumbnail provider.
    public string? VideoPath
    {
        get => (string?)GetValue(VideoPathProperty);
        set => SetValue(VideoPathProperty, value);
    }

    public string? SourcePath
    {
        get => (string?)GetValue(SourcePathProperty);
        set => SetValue(SourcePathProperty, value);
    }

    public int DecodeWidth
    {
        get => (int)GetValue(DecodeWidthProperty);
        set => SetValue(DecodeWidthProperty, value);
    }

    private static readonly SemaphoreSlim PendingLoads = new(6);
    private readonly Image _image = new() { Stretch = Stretch.UniformToFill };
    private CancellationTokenSource? _request;

    public CoverImage()
    {
        IsHitTestVisible = false;
        IsTabStop = false;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Content = _image;
        Loaded += (_, _) => LoadImage();
        Unloaded += (_, _) => Reset();
    }

    private static void SourceChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((CoverImage)sender).LoadImage();

    private void Reset()
    {
        var previous = _request;
        _request = null;
        previous?.Cancel();
        _image.Source = null;
    }

    private async void LoadImage()
    {
        Reset();
        var path = VideoPath ?? SourcePath;
        var local = VideoPath != null;
        var server = BuiltInServer;
        if (!IsLoaded || string.IsNullOrWhiteSpace(path)) return;

        using var request = new CancellationTokenSource();
        _request = request;
        var width = Math.Clamp(DecodeWidth, 1, 4096);
        try
        {
            await PendingLoads.WaitAsync(request.Token);
            try
            {
                var picture = await DecodeAsync(path, local, server, width, request.Token);
                if (ReferenceEquals(request, _request) && IsLoaded)
                    _image.Source = picture;
            }
            finally
            {
                PendingLoads.Release();
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // A cancelled load, corrupt poster or cache miss must leave the title usable.
        }
        finally
        {
            if (ReferenceEquals(request, _request)) _request = null;
        }
    }

    private static async Task<BitmapImage?> DecodeAsync(
        string source, bool local, string? server, int width, CancellationToken ct)
    {
        var picture = new BitmapImage { DecodePixelWidth = width, AutoPlay = false };
        if (local)
        {
            if (!CoverSource.IsLocalVideo(source)) return null;
            var file = await StorageFile.GetFileFromPathAsync(source).AsTask(ct);
            using var thumbnail = await file.GetThumbnailAsync(
                ThumbnailMode.VideosView, (uint)width, ThumbnailOptions.ReturnOnlyIfCached).AsTask(ct);
            if (thumbnail?.Type != ThumbnailType.Image) return null;
            await picture.SetSourceAsync(thumbnail).AsTask(ct);
        }
        else
        {
            using var input = server == null ? await CoverSource.OpenPictureAsync(source, ct) :
                await CoverSource.OpenBuiltInAsync(server, source, ct);
            if (input == null) return null;
            ct.ThrowIfCancellationRequested();
            using var stream = input.AsRandomAccessStream();
            await picture.SetSourceAsync(stream).AsTask(ct);
        }
        return picture;
    }
}
