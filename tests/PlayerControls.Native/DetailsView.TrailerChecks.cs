using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Domain.Metadata;
using Nuvio.Media.Player;

namespace Nuvio.Desktop.Details;

public sealed partial class DetailsView
{
    internal void ShowSampleTrailer()
    {
        // Layout only. No video or external URL is opened by this fixture.
        if (preview == null) EnableTrailers(new(new FlyleafPlayerFactory(muted: true)));
        titleDetails = (titleDetails ?? new TitleDetails(Entry.Title, [])) with { Trailer = Trailer.YouTube("abcdefghijk") };
        UpdateTrailer();
    }

    private void CheckTrailerLayout(Action<bool, string> check)
    {
        var original = titleDetails;
        var width = Width;
        var direction = FlowDirection;
        var primary = Play.Visibility == Visibility.Visible ? Play : Save;
        global::Windows.Foundation.Rect Bounds(FrameworkElement control) => control.TransformToVisual(this)
            .TransformBounds(new(0, 0, control.ActualWidth, control.ActualHeight));
        var viewport = PageScroll.ViewportHeight;
        ShowSampleTrailer();
        UpdateLayout();
        check(Math.Abs(PageScroll.ViewportHeight - viewport) < 1 &&
            AutomationProperties.GetName(TrailerToggle).Contains("YouTube") &&
            ToolTipService.GetToolTip(TrailerToggle) as string == AutomationProperties.GetName(TrailerToggle),
            "The YouTube action identifies the destination without reserving a strip over the backdrop");
        foreach (var size in new[] { 1268, 640, 400, 320 })
        {
            Width = size;
            FlowDirection = size == 400 ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            UpdateLayout();
            var trailer = Bounds(TrailerToggle);
            var action = Bounds(primary);
            var info = Bounds(Info);
            check(trailer.Width > 0 && trailer.Left >= info.Left - 1 && trailer.Right <= info.Right + 1 &&
                trailer.Top >= Bounds(TitleArtwork).Bottom - 1 && trailer.Bottom <= info.Bottom + 1 &&
                (trailer.Top >= action.Bottom - 1 || trailer.Left >= action.Right - 1 || trailer.Right <= action.Left + 1) &&
                PageScroll.ScrollableWidth < 1, $"{primary.Name} and Trailer stay clear of the logo and each other at {size}");
            if (size == 1268)
                check(Math.Abs((action.Top + action.Bottom) - (trailer.Top + trailer.Bottom)) <= 2,
                    $"Trailer sits alongside {primary.Name} on desktop");
            if (More.Visibility == Visibility.Visible)
            {
                MoreActions(More, new());
                StopActionMotion();
                UpdateLayout();
                var commands = Bounds(Actions);
                trailer = Bounds(TrailerToggle);
                check(trailer.Top >= commands.Bottom - 1 || trailer.Left >= commands.Right - 1 ||
                    trailer.Right <= commands.Left + 1, $"Expanded movie controls stay clear of Trailer at {size}");
                CloseActions();
                StopActionMotion();
                UpdateLayout();
            }
        }
        titleDetails = original;
        Width = width;
        FlowDirection = direction;
        UpdateTrailer();
        UpdateLayout();
        check(TrailerControls.Visibility == Visibility.Collapsed && Math.Abs(PageScroll.ViewportHeight - viewport) < 1,
            "Removing the trailer leaves the full viewport available");
    }
}
