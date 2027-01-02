using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Nuvio.Windows.Artwork;
using global::Windows.Graphics.Imaging;
using global::Windows.Storage;
using global::Windows.Storage.FileProperties;

namespace Nuvio.Desktop.Artwork;

/// <summary>A recyclable poster or hero image. Missing artwork leaves the host's fallback visible.</summary>
public partial class CoverImage : UserControl
{
    private string? userImage;

    // Separate from SourcePath, which can be supplied by an untrusted provider.
    internal string? UserImage
    {
        get => userImage;
        set
        {
            if (userImage == value) return;
            userImage = value;
            ScheduleLoad();
        }
    }
    public static readonly DependencyProperty SourcePathProperty = DependencyProperty.Register(
        nameof(SourcePath), typeof(string), typeof(CoverImage), new PropertyMetadata(null, SourceChanged));
    public static readonly DependencyProperty LandscapeProperty = DependencyProperty.Register(
        nameof(Landscape), typeof(LandscapeArtwork), typeof(CoverImage), new PropertyMetadata(null, SourceChanged));
    public static readonly DependencyProperty DecodeWidthProperty = DependencyProperty.Register(
        nameof(DecodeWidth), typeof(int), typeof(CoverImage), new PropertyMetadata(480, SourceChanged));
    public static readonly DependencyProperty VideoPathProperty = DependencyProperty.Register(
        nameof(VideoPath), typeof(string), typeof(CoverImage), new PropertyMetadata(null, SourceChanged));
    public static readonly DependencyProperty ObscureProperty = DependencyProperty.Register(
        nameof(Obscure), typeof(bool), typeof(CoverImage), new PropertyMetadata(false, SourceChanged));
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

    public LandscapeArtwork? Landscape
    {
        get => (LandscapeArtwork?)GetValue(LandscapeProperty);
        set => SetValue(LandscapeProperty, value);
    }

    public bool Obscure
    {
        get => (bool)GetValue(ObscureProperty);
        set => SetValue(ObscureProperty, value);
    }

    public int DecodeWidth
    {
        get => (int)GetValue(DecodeWidthProperty);
        set => SetValue(DecodeWidthProperty, value);
    }

    // A wordmark must fit the slot without cropping. Other artwork fills the card.
    public bool FitToBounds { get; set; }
    public bool FadeIn { get; set; }
    internal ImageSource? Picture => _image.Source;
    public event Action<bool>? PictureChanged;

    // Home and Details sample the displayed artwork underneath
    // the scrims, including any local video thumbnail or fallback poster already chosen.
    internal async Task<ArtworkPalette?> SamplePaletteAsync()
    {
        var picture = _image.Source;
        if (picture == null) return null;
        try
        {
            // A first decode can finish before layout produces a frame. Retry an empty
            // render once, without delaying the picture or resampling monochrome art.
            for (var attempt = 0; attempt < 2; attempt++)
            {
                if (attempt != 0) await Task.Delay(DesktopMotion.Fast);
                if (!IsLoaded || _image.Source != picture) return null;
                var sample = new RenderTargetBitmap();
                await sample.RenderAsync(_image, 40, 26);
                var pixels = await sample.GetPixelsAsync();
                if (pixels.Length != 0) return ArtworkPalette.FromBgra(pixels.ToArray());
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Rendering can become unavailable during navigation or a device reset.
        }
        return null;
    }

    // The Home pager can keep the outgoing frame during its short transition without a second decode.
    internal bool CopyPictureTo(Image destination)
    {
        if (_image.Source == null) return false;
        destination.Stretch = _image.Stretch;
        destination.HorizontalAlignment = _image.HorizontalAlignment;
        destination.Source = _image.Source;
        return true;
    }

    private static readonly SemaphoreSlim PendingLoads = new(6);
    internal static async Task<uint> LocalVideoHeightAsync(string source, CancellationToken ct)
    {
        if (!CoverSource.IsLocalVideo(source)) return 0;
        await PendingLoads.WaitAsync(ct);
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(source).AsTask(ct);
            var properties = await file.Properties.GetVideoPropertiesAsync().AsTask(ct);
            return properties.Height;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && !ct.IsCancellationRequested) { return 0; }
        finally { PendingLoads.Release(); }
    }

    private readonly Image _image = new() { Stretch = Stretch.UniformToFill };
    private FrameworkElement? _loadOwner;
    private bool CanLoad => (_loadOwner ?? this).IsLoaded;
    private CancellationTokenSource? _request;
    private bool queued;

    public CoverImage()
    {
        FlowDirection = FlowDirection.LeftToRight;
        IsHitTestVisible = false;
        IsTabStop = false;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Content = _image;
        Loaded += StartLoading;
        Unloaded += StopLoading;
    }

    // A page can share a picture even if WinUI defers loading its collapsed visual subtree.
    internal void LoadWith(FrameworkElement owner)
    {
        var previous = _loadOwner ?? this;
        previous.Loaded -= StartLoading;
        previous.Unloaded -= StopLoading;
        _loadOwner = owner;
        owner.Loaded += StartLoading;
        owner.Unloaded += StopLoading;
    }

    private void StartLoading(object sender, RoutedEventArgs args) => LoadImage();
    private void StopLoading(object sender, RoutedEventArgs args) => Reset();

    private static void SourceChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        ((CoverImage)sender).ScheduleLoad();
    }

    private void ScheduleLoad()
    {
        Reset();
        if (!CanLoad || queued) return;
        // Read path and spoiler policy together after all bindings on a recycled card have settled.
        queued = DispatcherQueue.TryEnqueue(() =>
        {
            queued = false;
            if (CanLoad) LoadImage();
        });
    }

    private void Reset()
    {
        var previous = _request;
        _request = null;
        previous?.Cancel();
        if (_image.Source == null) return;
        _image.Source = null;
        PictureChanged?.Invoke(false);
    }

    private async void LoadImage()
    {
        Reset();
        var path = VideoPath ?? SourcePath;
        var local = VideoPath != null;
        var obscure = Obscure;
        var server = BuiltInServer;
        var landscape = local || server != null ? null : Landscape;
        var selected = userImage;
        if (!CanLoad || selected == null && landscape == null && string.IsNullOrWhiteSpace(path)) return;

        using var request = new CancellationTokenSource();
        _request = request;
        var width = Math.Clamp(DecodeWidth, 1, 4096);
        try
        {
            await PendingLoads.WaitAsync(request.Token);
            try
            {
                var picture = selected == null ? null : await ReadUserImageAsync(selected, width, request.Token);
                if (picture == null && landscape != null)
                    picture = await DecodeLandscapeAsync(landscape, width, obscure, request.Token);
                else if (picture == null && !string.IsNullOrWhiteSpace(path))
                    picture = await DecodeAsync(path, local, server, width, obscure, request.Token);
                if (!ReferenceEquals(request, _request) || !CanLoad) return;
                var portrait = landscape != null && picture is { PixelWidth: > 0 } && picture.PixelWidth < picture.PixelHeight;
                if (picture is not { PixelWidth: > 0, PixelHeight: > 0 }) return;
                _image.Stretch = portrait || FitToBounds ? Stretch.Uniform : Stretch.UniformToFill;
                _image.HorizontalAlignment = portrait ? HorizontalAlignment.Right :
                    FitToBounds ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
                _image.Source = picture;
                if (FadeIn) DesktopMotion.Reveal(_image);
                PictureChanged?.Invoke(true);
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

    internal static async Task<BitmapSource?> ReadUserImageAsync(string path, int width, CancellationToken ct)
    {
        try
        {
            using var input = await CoverSource.OpenUserImageAsync(path, ct);
            if (input == null) return null;
            using var stream = input.AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(ct);
            if (decoder.PixelWidth is 0 or > 16384 || decoder.PixelHeight is 0 or > 16384 ||
                (long)decoder.PixelWidth * decoder.PixelHeight > 64_000_000) return null;
            stream.Seek(0);
            var picture = new BitmapImage { DecodePixelWidth = Math.Min((int)decoder.PixelWidth, width),
                DecodePixelHeight = Math.Min((int)decoder.PixelHeight, 4096), AutoPlay = false };
            // Constrain the long edge without stretching transparent logos.
            if ((double)decoder.PixelHeight / decoder.PixelWidth * width <= 4096) picture.DecodePixelHeight = 0;
            else picture.DecodePixelWidth = 0;
            await picture.SetSourceAsync(stream).AsTask(ct);
            return picture.PixelWidth > 0 && picture.PixelHeight > 0 ? picture : null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && !ct.IsCancellationRequested)
        {
            // A moved or missing file falls back to ordinary artwork.
            return null;
        }
    }

    private static async Task<BitmapSource?> DecodeLandscapeAsync(
        LandscapeArtwork art, int width, bool obscure, CancellationToken ct)
    {
        BitmapSource? portrait = null;
        foreach (var source in art.Candidates(width))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var picture = await DecodeAsync(source, false, null, width, obscure, ct);
                if (picture == null || picture.PixelWidth == 0 || picture.PixelHeight == 0) continue;
                if (picture.PixelWidth >= picture.PixelHeight) return picture;
                portrait ??= picture;
            }
            catch (Exception error) when (error is not OutOfMemoryException && !ct.IsCancellationRequested)
            {
                // A stale URL or undecodable response must not hide the remaining artwork.
            }
        }
        return portrait;
    }

    private static async Task<BitmapSource?> DecodeAsync(
        string source, bool local, string? server, int width, bool obscure, CancellationToken ct)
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
            if (obscure) return await ObscuredPreviewAsync(stream, ct);
            await picture.SetSourceAsync(stream).AsTask(ct);
        }
        return picture;
    }

    private static async Task<WriteableBitmap> ObscuredPreviewAsync(global::Windows.Storage.Streams.IRandomAccessStream input,
        CancellationToken ct)
    {
        var decoder = await BitmapDecoder.CreateAsync(input).AsTask(ct);
        var scale = Math.Min(1d, (double)SpoilerBlur.MaxEdge / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
        var width = Math.Max(1, (int)Math.Round(decoder.PixelWidth * scale));
        var height = Math.Max(1, (int)Math.Round(decoder.PixelHeight * scale));
        var transform = new BitmapTransform
        {
            ScaledWidth = (uint)width, ScaledHeight = (uint)height, InterpolationMode = BitmapInterpolationMode.Fant
        };
        var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
            ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage).AsTask(ct);
        var pixels = data.DetachPixelData();
        await Task.Run(() => SpoilerBlur.Apply(pixels, width, height), ct);
        ct.ThrowIfCancellationRequested();
        var bitmap = new WriteableBitmap(width, height);
        using var buffer = bitmap.PixelBuffer.AsStream();
        buffer.Write(pixels);
        bitmap.Invalidate();
        return bitmap;
    }
}
