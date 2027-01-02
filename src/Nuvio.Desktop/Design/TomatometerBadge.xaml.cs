using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Details;

namespace Nuvio.Desktop;

public sealed partial class TomatometerBadge : UserControl
{
    public TomatometerBadge() => InitializeComponent();

    public static readonly DependencyProperty ScoreProperty = DependencyProperty.Register(
        nameof(Score), typeof(Tomatometer), typeof(TomatometerBadge),
        new PropertyMetadata(null, (sender, _) => ((TomatometerBadge)sender).UpdateScore()));

    public Tomatometer? Score
    {
        get => (Tomatometer?)GetValue(ScoreProperty);
        set => SetValue(ScoreProperty, value);
    }

    private void UpdateScore()
    {
        if (Score is not { Percent: >= 0 and <= 100 } score)
        {
            Visibility = Visibility.Collapsed;
            SourceLink.NavigateUri = null;
            return;
        }
        Percentage.Text = $"{score.Percent}%";
        SourceLink.NavigateUri = new Uri("https://www.rottentomatoes.com/" + score.Path);
        var label = $"Rotten Tomatoes · Tomatometer {Percentage.Text}";
        var date = score.AsOf is { } day ? $" · {day:d}" : "";
        AutomationProperties.SetName(SourceLink, label);
        ToolTipService.SetToolTip(SourceLink, $"{label} · Wikidata{date}");
        Visibility = Visibility.Visible;
    }
}
