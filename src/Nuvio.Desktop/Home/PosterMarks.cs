using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Streams;
using Nuvio.Desktop.Artwork;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Home;

/// <summary>Resolution and new-episode badges never request metadata from a provider.</summary>
public sealed partial class PosterMarks : Grid
{
    public HomeShelfLayout LayoutSource { get; set; } = null!;
    public PosterPlacement Placement { get; set; }
    private CancellationTokenSource? pending;

    public PosterMarks()
    {
        IsHitTestVisible = false;
        Loaded += (_, _) =>
        {
            LayoutSource.PropertyChanged += SettingsChanged;
            if (LayoutSource.Model != null) LayoutSource.Model.ContinuationChanged += NextUpChanged;
            Render();
        };
        Unloaded += (_, _) =>
        {
            LayoutSource.PropertyChanged -= SettingsChanged;
            if (LayoutSource.Model != null) LayoutSource.Model.ContinuationChanged -= NextUpChanged;
            pending?.Cancel();
        };
        DataContextChanged += (_, _) => { if (IsLoaded) Render(); };
    }

    private void SettingsChanged(object? sender, PropertyChangedEventArgs args) => Render();

    private void NextUpChanged(string? id)
    {
        if (LayoutSource.Options.ShowNewEpisodes && (id == null || (DataContext as TitleCard)?.Entry.Title.ContentId == id))
            Render();
    }

    private async void Render()
    {
        pending?.Cancel();
        Children.Clear();
        if (DataContext is not TitleCard card) return;
        var options = LayoutSource.Options;
        var grid = Placement == PosterPlacement.Grid;
        var small = Placement is PosterPlacement.Strip or PosterPlacement.Thumbnail;
        if (options.Progress == PosterProgress.Circle && card.HasProgress == Visibility.Visible)
        {
            var size = small ? 22 : 28;
            var ring = new ProgressRing { IsIndeterminate = false, Value = card.Percent, Maximum = 100, Minimum = 0,
                Width = size, Height = size, Foreground = Brush("Accent"), Background = Brush("FineBorder") };
            Children.Add(Chip(ring, HorizontalAlignment.Right,
                Placement == PosterPlacement.Card ? VerticalAlignment.Top : VerticalAlignment.Bottom));
        }
        if (card is ContinuationCard || (grid ? LayoutSource.GridStyle : options.Style) == PosterStyle.Minimal) return;

        var shelf = Placement == PosterPlacement.Shelf && options.ShowShelfBadges;
        if ((grid || shelf) && options.ShowWatched && card.Entry.WasWatched)
            Children.Add(Chip(new FontIcon { Glyph = "\uE73E", FontSize = 14, Foreground = Brush("PrimaryText"),
                Width = 18, Height = 18 }, HorizontalAlignment.Right, VerticalAlignment.Top));
        var score = shelf && options.ShowRatings ? card.Entry.Title.ImdbRating : null;
        if (score is not (> 0 and <= 10) && !options.ShowResolution && !options.ShowNewEpisodes) return;
        var labels = new StackPanel { Spacing = 4, Margin = new Thickness(small ? 2 : 7),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        if (score is > 0 and <= 10) labels.Children.Add(Badge($"★ {score:0.0}"));
        if (options.ShowNewEpisodes && LayoutSource.Model?.HasNewEpisode(card.Entry) == true)
            labels.Children.Add(Badge("New"));
        if (options.ShowResolution)
        {
            var resolution = StreamMetadata.ResolutionTag(card.Name);
            if (resolution == null && card.VideoPath != null)
            {
                using var request = new CancellationTokenSource();
                pending = request;
                try
                {
                    var height = await CoverImage.LocalVideoHeightAsync(card.VideoPath, request.Token);
                    if (request.IsCancellationRequested) return;
                    if (height != 0) resolution = (int)height;
                }
                catch (OperationCanceledException) when (request.IsCancellationRequested) { return; }
                finally { if (pending == request) pending = null; }
            }
            if (resolution != null)
                labels.Children.Add(Badge(resolution switch { 2160 => "4K", 4320 => "8K", _ => $"{resolution}p" }));
        }
        if (labels.Children.Count > 0) Children.Add(labels);
    }

    private static Border Chip(UIElement child, HorizontalAlignment horizontal, VerticalAlignment vertical) => new()
    {
        HorizontalAlignment = horizontal, VerticalAlignment = vertical, Background = Brush("ArtworkCaption"),
        CornerRadius = new CornerRadius(20), Margin = new Thickness(7), Padding = new Thickness(4), Child = child
    };

    private static Border Badge(string text) => new()
    {
        Child = new TextBlock { Text = text, FontSize = 11, Foreground = Brush("PrimaryText"),
            FontFamily = (FontFamily)App.Current.Resources["StrongFace"] },
        Background = Brush("ArtworkCaption"), CornerRadius = new CornerRadius(5),
        Padding = new Thickness(5, 2, 5, 2), HorizontalAlignment = HorizontalAlignment.Left
    };

    private static Brush Brush(string name) => (Brush)App.Current.Resources[name];
}
