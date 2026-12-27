using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Downloads;
using Nuvio.Domain.Usenet;

namespace Nuvio.Desktop.Downloads;

public sealed partial class DownloadsView
{
    private async Task AddUsenetAsync()
    {
        var title = new TextBox { Header = "Title", MaxLength = 256 };
        var links = new TextBox
        {
            Header = "NZB links in preferred order", PlaceholderText = "One HTTPS link per line",
            AcceptsReturn = true, MaxHeight = 100, MaxLength = 32000
        };
        var host = new TextBox { Header = "News server", PlaceholderText = "Host name", MaxLength = 256 };
        var port = new TextBox { Header = "TLS port", Text = "563", MaxLength = 5 };
        var user = new TextBox { Header = "Username", MaxLength = 256 };
        var password = new PasswordBox { Header = "Password", MaxLength = 512 };
        var fallback = new CheckBox { Content = "Try the next release if unavailable" };
        var rank = new CheckBox { Content = "Prefer higher resolutions" };
        var form = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = "For unarchived yEnc video. Windows protects the saved login for your news server.", TextWrapping = TextWrapping.Wrap },
                title, links, host, port, user, password, rank, fallback
            }
        };
        if (!await ConfirmAsync("Usenet", new ScrollViewer { Content = form }, "Download")) return;
        if (!int.TryParse(port.Text, out var number))
        {
            Report(new DownloadException("Enter a valid server port."));
            return;
        }
        var server = new NewsServer(host.Text.Trim(), number, true, user.Text, password.Password);
        password.Password = "";
        var releases = links.Text.Split(['\n', '\r'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(url => new UsenetRelease(Uri.UnescapeDataString(url.Split('?')[0]), url)).ToArray();
        if (rank.IsChecked == true) releases = UsenetSource.Rank(releases);
        var source = new UsenetSource(server, releases, AllowFallback: fallback.IsChecked == true);
        Execute(ct => queue.AddUsenetAsync(title.Text, source, ct));
    }
}
