using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Localization;
using Nuvio.Application.Playback;
using Nuvio.Domain.Torrents;

namespace Nuvio.Desktop.Downloads;

public sealed partial class DownloadsView
{
    private async Task AddTorrentAsync()
    {
        var field = DesignMetrics.Style("DialogTextBox");
        var check = DesignMetrics.Style("DialogCheck");
        var strings = UiStrings.Current;
        var title = new TextBox { Style = field, Header = strings[LabelKey.WindowsVideoTitle], MaxLength = 256 };
        var url = new TextBox { Style = field, Header = strings[LabelKey.WindowsTorrentLink], MaxLength = 8192 };
        var index = new TextBox { Style = field, Header = strings[LabelKey.WindowsFileIndex],
            PlaceholderText = strings[LabelKey.WindowsLargestVideo], MaxLength = 5 };
        var stream = new CheckBox { Style = check, Content = strings[LabelKey.WindowsStreamNow] };
        var consent = new CheckBox { Style = check, Content = strings[LabelKey.WindowsPeerConsent] };
        var form = new StackPanel { Spacing = DesignMetrics.Size("SpaceM"), Children = { title, url, index, stream, consent } };
        int? selected = null;
        PlaybackRequest? request = null;
        var accepted = await SubmitFormAsync(strings[LabelKey.WindowsTorrent], form, strings[LabelKey.ActionNext], url, () =>
        {
            if (Required(title, url) is { } empty) return empty;
            selected = null;
            if (!string.IsNullOrWhiteSpace(index.Text))
            {
                if (!int.TryParse(index.Text, out var number) || number < 0)
                    return (index, LabelKey.WindowsInvalidFileIndex);
                selected = number;
            }
            return consent.IsChecked == true ? null : (consent, LabelKey.WindowsRequiredField);
        }, async ct =>
        {
            var source = new TorrentSource(url.Text.Trim(), selected);
            if (stream.IsChecked == true) request = await queue.PreviewAsync(title.Text, source, consent.IsChecked == true, ct);
            else await queue.AddTorrentAsync(title.Text, source, consent.IsChecked == true, ct);
        });
        if (request == null) return;
        if (accepted && IsLoaded && PlayRequested != null) PlayRequested(request);
        else await queue.EndPreviewAsync();
    }
}
