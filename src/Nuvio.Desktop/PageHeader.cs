using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Nuvio.Desktop;

/// <summary>Shared leading area for secondary pages. Each page places its own commands alongside it.</summary>
public sealed partial class PageHeader : Grid
{
    private readonly TextBlock heading = new()
    {
        VerticalAlignment = VerticalAlignment.Center, FontSize = 24, TextWrapping = TextWrapping.Wrap,
        TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 2
    };

    public PageHeader()
    {
        var resources = Microsoft.UI.Xaml.Application.Current.Resources;
        heading.FontFamily = (FontFamily)resources["DisplayFace"];
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level1);
        Children.Add(heading);
        SizeChanged += (_, args) => heading.FontSize = args.NewSize.Width < 390 ? 21 : 24;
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
