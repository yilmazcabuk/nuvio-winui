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
        var inline = HasEpisodeSection && (Compact && width >= 540 * scale ||
            Seasons.Children.Count == 1 && width >= 360 * scale);
        Grid.SetColumnSpan(SectionCaption, inline ? 1 : 2);
        SectionCaption.MinHeight = inline ? DesignMetrics.Size("CommandHeight") +
            SeasonGroup.Padding.Top + SeasonGroup.Padding.Bottom + SeasonGroup.BorderThickness.Top + SeasonGroup.BorderThickness.Bottom : 0;
        SectionCaption.MaxWidth = inline ? width / 3 : double.PositiveInfinity;
        Grid.SetRow(SeasonGroup, inline ? 0 : 1);
        Grid.SetColumn(SeasonGroup, inline ? 1 : 0);
        Grid.SetColumnSpan(SeasonGroup, inline ? 1 : 3);
        SeasonGroup.Margin = new Thickness(0, inline ? 0 : Supplement.Spacing, 0, 0);

        var gap = EpisodeGrid.MinColumnSpacing;
        var minimum = (Compact ? 224 : 272) * scale;
        var columns = Math.Max(1, (int)((width + gap) / (minimum + gap)));
        var cardWidth = (width + gap) / columns - gap;
        // The title and metadata sit inside the frame. Only the synopsis needs space below it.
        // The first episode can have no description or thumbnail at all.
        EpisodeGrid.MaximumRowsOrColumns = columns;
        EpisodeGrid.MinItemHeight = Math.Ceiling(cardWidth * 9 / 16 + DesignMetrics.Size("SpaceS") + 18 * EpisodeSummaryLines * scale);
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
