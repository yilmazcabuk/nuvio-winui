using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Localization;
using Nuvio.Domain.Usenet;

namespace Nuvio.Desktop.Downloads;

public sealed partial class DownloadsView
{
    private async Task AddUsenetAsync()
    {
        var field = DesignMetrics.Style("DialogTextBox");
        var check = DesignMetrics.Style("DialogCheck");
        var strings = UiStrings.Current;
        var title = new TextBox { Style = field, Header = strings[LabelKey.WindowsVideoTitle], MaxLength = 256 };
        var linksLabel = new TextBlock { Style = DesignMetrics.Style("BodyText"), Text = strings[LabelKey.WindowsNzbLinks] };
        var links = new TextBox
        {
            Style = field,
            AcceptsReturn = true, MaxHeight = 100, MaxLength = 32000
        };
        AutomationProperties.SetLabeledBy(links, linksLabel);
        var host = new TextBox { Style = field, Header = strings[LabelKey.WindowsNewsServer], MaxLength = 256 };
        var port = new TextBox { Style = field, Header = strings[LabelKey.WindowsTlsPort], Text = "563", MaxLength = 5 };
        var user = new TextBox { Style = field, Header = UiStrings.Current[LabelKey.ServersUsername], MaxLength = 256 };
        var password = new PasswordBox
        {
            Style = DesignMetrics.Style("DialogPasswordBox"), Header = UiStrings.Current[LabelKey.ComposeAuthPassword], MaxLength = 512
        };
        var fallback = new CheckBox { Style = check, Content = strings[LabelKey.WindowsReleaseFallback] };
        var rank = new CheckBox { Style = check, Content = strings[LabelKey.WindowsPreferResolution] };
        var form = new StackPanel
        {
            Spacing = DesignMetrics.Size("SpaceM"),
            Children =
            {
                new TextBlock
                {
                    Style = DesignMetrics.Style("SecondaryBody"),
                    Text = strings[LabelKey.WindowsUsenetHint]
                },
                title, linksLabel, links, host, port, user, password, rank, fallback
            }
        };
        int number = 0;
        try
        {
            await SubmitFormAsync("Usenet", form, strings[LabelKey.AudioSyncModelDownload], links, () =>
            {
                if (Required(title, links, host) is { } empty) return empty;
                return int.TryParse(port.Text, out number) && number is >= 1 and <= 65535
                    ? null : (port, LabelKey.WindowsInvalidPort);
            }, ct =>
            {
                var server = new NewsServer(host.Text.Trim(), number, true, user.Text, password.Password);
                var releases = links.Text.Split(['\n', '\r'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                    .Select(url => new UsenetRelease(Uri.UnescapeDataString(url.Split('?')[0]), url)).ToArray();
                if (rank.IsChecked == true) releases = UsenetSource.Rank(releases);
                var source = new UsenetSource(server, releases, AllowFallback: fallback.IsChecked == true);
                return queue.AddUsenetAsync(title.Text, source, ct);
            }, host);
        }
        finally { password.Password = ""; }
    }
}
