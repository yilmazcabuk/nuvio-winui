using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Downloads;
using Nuvio.Application.Localization;
using Nuvio.Domain.Torrents;

namespace Nuvio.Desktop.Downloads;

public sealed partial class DownloadsView
{
    private async Task AddTorrentAsync()
    {
        var title = new TextBox { Header = "Title", MaxLength = 256 };
        var url = new TextBox { Header = "Torrent URL or magnet link", MaxLength = 8192 };
        var index = new TextBox { Header = "File index (optional)", PlaceholderText = "Largest video", MaxLength = 5 };
        var stream = new CheckBox { Content = "Stream now instead of saving offline" };
        var consent = new CheckBox
        {
            Content = new TextBlock
            {
                Text = "I agree to share pieces of this video. Other peers can see my IP address.",
                TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap
            }
        };
        var form = new StackPanel { Spacing = 12, Children = { title, url, index, stream, consent } };
        int? selected = null;
        if (!await ConfirmAsync("Peer-to-peer video", form, "Continue", () =>
        {
            if (string.IsNullOrWhiteSpace(index.Text)) return null;
            if (!int.TryParse(index.Text, out var number) || number < 0)
                return (index, UiStrings.Current[LabelKey.WindowsInvalidFileIndex]);
            selected = number;
            return null;
        })) return;
        var source = new TorrentSource(url.Text.Trim(), selected);
        Execute(async ct =>
        {
            if (stream.IsChecked != true)
            {
                await queue.AddTorrentAsync(title.Text, source, consent.IsChecked == true, ct);
                return;
            }
            Alert.IsOpen = false;
            var request = await queue.PreviewAsync(title.Text, source, consent.IsChecked == true, ct);
            if (!ct.IsCancellationRequested && PlayRequested != null) PlayRequested(request);
            else await queue.EndPreviewAsync();
        });
    }
}
