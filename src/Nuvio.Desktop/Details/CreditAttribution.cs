using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace Nuvio.Desktop.Details;

internal static class CreditAttribution
{
    internal static void AppendWikipedia(TextBlock target, long pageId)
    {
        if (target.Text.Length > 0) target.Inlines.Add(new Run { Text = "   ·   " });
        AddSource("Wikipedia", $"https://en.wikipedia.org/?curid={pageId}");
        target.Inlines.Add(new Run { Text = "  " });
        AddSource("CC BY-SA 4.0", "https://creativecommons.org/licenses/by-sa/4.0/");
        target.Visibility = Visibility.Visible;

        void AddSource(string label, string url)
        {
            var link = new Hyperlink
            {
                NavigateUri = new Uri(url), Foreground = (Brush)App.Current.Resources["SecondaryText"],
                FontSize = DesignMetrics.Size("CaptionSize")
            };
            link.Inlines.Add(new Run { Text = label });
            target.Inlines.Add(link);
        }
    }
}
