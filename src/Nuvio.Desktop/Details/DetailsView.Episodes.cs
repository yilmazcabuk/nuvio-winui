using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Nuvio.Desktop.Details;

public sealed partial class DetailsView
{
    private void SizeEpisodes(double width)
    {
        if (width <= 0) return;
        var scale = DesktopMotion.SystemSettings.TextScaleFactor;
        var inline = Compact && HasEpisodeSection && width >= 540 * scale;
        Grid.SetColumnSpan(SectionCaption, inline ? 1 : 2);
        SectionCaption.MinHeight = inline ? DesignMetrics.Size("CommandHeight") : 0;
        SectionCaption.MaxWidth = inline ? width / 3 : double.PositiveInfinity;
        Grid.SetRow(Seasons, inline ? 0 : 1);
        Grid.SetColumn(Seasons, inline ? 1 : 0);
        Grid.SetColumnSpan(Seasons, inline ? 1 : 3);
        Seasons.Margin = new Thickness(0, inline ? 0 : Supplement.Spacing, 0, 0);

        var gap = EpisodeGrid.MinColumnSpacing;
        var minimum = (Compact ? 224 : 240) * scale;
        var columns = Math.Max(1, (int)((width + gap) / (minimum + gap)));
        var cardWidth = (width + gap) / columns - gap;
        // Reserve a 16:9 frame, the title and date, then the visible lines of synopsis.
        // The first episode can have no description or thumbnail at all.
        EpisodeGrid.MaximumRowsOrColumns = columns;
        EpisodeGrid.MinItemHeight = Math.Ceiling(cardWidth * 9 / 16 + 16 + (36 + 18 * EpisodeSummaryLines) * scale);
    }

    private void TrackEpisodeHover()
    {
        // Use the full width through the scrollbar gutter. Moving onto the thumb
        // must not hide it, even when the page moves under a stationary pointer.
        double? pointerY = null;
        SetEpisodeHover(null);
        PageScroll.PointerEntered += TrackPointer;
        PageScroll.AddHandler(PointerMovedEvent, new PointerEventHandler(TrackPointer), true);
        PageScroll.AddHandler(PointerPressedEvent, new PointerEventHandler(TrackPointer), true);
        PageScroll.AddHandler(PointerReleasedEvent, new PointerEventHandler(TrackPointer), true);
        PageScroll.PointerExited += (_, _) =>
        {
            pointerY = null;
            SetEpisodeHover(null);
        };
        PageScroll.ViewChanged += (_, _) => UpdateHover();
        Episodes.SizeChanged += (_, _) => UpdateHover();

        void TrackPointer(object sender, PointerRoutedEventArgs args)
        {
            if (args.Pointer.PointerDeviceType == PointerDeviceType.Touch) return;
            // Keep the current state throughout a drag.
            pointerY = args.Pointer.IsInContact ? null : args.GetCurrentPoint(PageScroll).Position.Y;
            UpdateHover();
        }

        void UpdateHover()
        {
            if (pointerY.HasValue) SetEpisodeHover(pointerY);
        }
    }

    private void SetEpisodeHover(double? pointerY)
    {
        var hovered = pointerY is double y && Episodes.Visibility == Visibility.Visible &&
            y >= Section.TransformToVisual(PageScroll).TransformPoint(default).Y &&
            y < Episodes.TransformToVisual(PageScroll).TransformPoint(default).Y + Episodes.ActualHeight;
        var visibility = hovered ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden;
        if (PageScroll.VerticalScrollBarVisibility != visibility) PageScroll.VerticalScrollBarVisibility = visibility;
    }
}
