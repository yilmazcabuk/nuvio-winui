using Microsoft.UI.Xaml.Controls;

namespace Nuvio.Desktop;

/// <summary>Shared leading area for secondary pages. Each page places its own commands alongside it.</summary>
public sealed partial class PageHeader : Grid
{
    private readonly TextBlock heading = new() { Style = DesignMetrics.Style("PageHeading") };

    public PageHeader()
    {
        Children.Add(heading);
        var regular = heading.FontSize;
        var compact = DesignMetrics.Size("CompactPageHeadingSize");
        SizeChanged += (_, args) => heading.FontSize = args.NewSize.Width < 390 ? compact : regular;
    }

    public string Title
    {
        get => heading.Text;
        set
        {
            heading.Text = value;
            ToolTipService.SetToolTip(heading, value);
        }
    }
}
