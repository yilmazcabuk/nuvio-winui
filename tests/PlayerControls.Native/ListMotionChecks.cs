using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Localization;
using Nuvio.Domain.Downloads;
using Nuvio.Domain.Streams;

namespace Nuvio.Desktop.Streams
{
    public sealed partial class StreamsView
    {
        internal static async Task CheckMotionAsync(Window window, List<string> results, ProfileServices profile)
        {
            var view = new StreamsView(new(new("fixture", "series", "Test"), null, null),
                new(profile.Catalog, profile.Plugins, TimeProvider.System), null);
            var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            view.Loaded += (_, _) => loaded.TrySetResult();
            window.Content = view;
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(5));
            // Start from an offline provider error, then simulate an episode list arriving.
            view.ShowStatus("Loading", loading: true);
            view._episodes = new Episode[] { new("one", 1, 1, "First"), new("two", 2, 1, "Second") };
            view.ShowSeasons(view._episodes);
            view.Seasons.SelectedIndex = 1;
            view.UpdateLayout();
            if (view.Choices.Items.Single() is not StreamChoice { Episode.Season: 2 } ||
                view.Spinner.IsActive || view.Status.Visibility == Visibility.Visible)
                throw new InvalidOperationException("Stale loading state or season after changing streams.");
            var row = (Grid)((ListViewItem)view.Choices.ContainerFromIndex(0)).ContentTemplateRoot;
            view.SetRowSurface(row, true);
            if ((row.BackgroundTransition != null) != DesktopMotion.Enabled)
                throw new InvalidOperationException("Unexpected hover policy.");
            view.ResetRow(row, new());
            if (row.BackgroundTransition != null) throw new InvalidOperationException("Hover survived recycling.");
            results.Add("Stream choices follow the latest season and release hover feedback on recycle");
            var direct = new StreamChoice(new StreamOption("File", "", "https://example.test/video.mp4?token=abc"));
            var playlist = new StreamChoice(new StreamOption("HLS", "", "https://example.test/live.m3u8"));
            view.NotifyDownload("Queued", true);
            if (direct.CanDownload != Visibility.Visible || direct.StreamingOnly == Visibility.Visible ||
                playlist.CanDownload == Visibility.Visible || playlist.StreamingOnly != Visibility.Visible ||
                view.DownloadNotice.Severity != InfoBarSeverity.Success || view.OpenDownloads.Visibility != Visibility.Visible)
                throw new InvalidOperationException("Stream eligibility or queue confirmation is incorrect.");
            view.NotifyDownload("Failed", false);
            if (view.DownloadNotice.Severity != InfoBarSeverity.Error || view.OpenDownloads.Visibility == Visibility.Visible)
                throw new InvalidOperationException("A failed download was presented as accepted.");
            results.Add("Files and playlists expose distinct download actions and feedback");
            view.Cancel();
            window.Content = null;
        }
    }
}

namespace Nuvio.Desktop.Downloads
{
    public sealed partial class DownloadsView
    {
        internal static async Task CheckMotionAsync(Window window, List<string> results, ProfileServices profile)
        {
            var view = new DownloadsView(profile.Downloads);
            var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            view.Loaded += (_, _) => loaded.TrySetResult();
            window.Content = view;
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(5));
            for (var i = 0; i < 150 && view.refreshing; i++) await Task.Delay(20);
            if (view.refreshing) throw new TimeoutException("The initial download queue did not load.");
            view.ContentList.Visibility = view.Pending.Visibility = Visibility.Visible;
            var item = new Download(Guid.NewGuid(), new(1, "fixture", "one", "Test"), DownloadKind.Direct,
                DownloadStatus.Downloading, 10, 100);
            Update(view.Active, view.pending, new[] { item });
            view.UpdateLayout();
            var row = view.Active.ContainerFromIndex(0);
            Update(view.Active, view.pending, new[] { item with { Bytes = 20 } });
            Update(view.Active, view.pending, new[] { item with { Status = DownloadStatus.Paused, Bytes = 20 } });
            view.UpdateLayout();
            if (row == null || row != view.Active.ContainerFromIndex(0) || view.pending[0].Percent != 20 ||
                !view.pending[0].Item.CanResume) throw new InvalidOperationException("Download row lost its identity or progress.");
            results.Add("Progress and status changes reuse a download row and preserve its new action");
            view.Width = 376;
            view.UpdateLayout();
            if (view.MoreCommands.Visibility != Visibility.Visible || view.Fullscreen.Visibility != Visibility.Collapsed ||
                view.Header.Title != UiStrings.Current[LabelKey.ComposeSettingsRootDownloadsTitle])
                throw new InvalidOperationException("Downloads header did not adapt to a narrow window.");
            view.Width = 551;
            view.UpdateLayout();
            if (view.MoreCommands.Visibility != Visibility.Collapsed || view.ShowFolder.Visibility != Visibility.Visible)
                throw new InvalidOperationException("Downloads actions did not return at desktop width.");
            results.Add("Downloads exposes compact overflow and restores visible actions on resize");
            await view.CheckInvalidFieldAsync(false);
            await view.CheckInvalidFieldAsync(true);
            results.Add("Invalid torrent index and Usenet port keep the original draft open for correction");
            window.Content = null;
            await Servers.ServersView.CheckRetryAsync(window, results);
        }

        private async Task CheckInvalidFieldAsync(bool usenet)
        {
            var showing = usenet ? AddUsenetAsync() : AddTorrentAsync();
            var modal = dialog ?? throw new InvalidOperationException("Transfer form did not open.");
            try
            {
                var form = (StackPanel)((ScrollViewer)modal.Content).Content;
                var boxes = form.Children.OfType<TextBox>().ToArray();
                var field = boxes[usenet ? 3 : 2];
                boxes[0].Text = "Keep this title";
                field.Text = "abc";
                for (int i = 0; i < 80 && !field.IsLoaded; i++) await Task.Delay(25);
                var button = (Button)DialogPresentation.Part(modal, "PrimaryButton")!;
                ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
                var message = UiStrings.Current[usenet ? LabelKey.WindowsInvalidPort : LabelKey.WindowsInvalidFileIndex];
                for (int i = 0; i < 80 && !form.Children.OfType<TextBlock>().Any(t => t.Text == message); i++)
                    await Task.Delay(25);
                if (showing.IsCompleted || boxes[0].Text != "Keep this title" ||
                    !form.Children.OfType<TextBlock>().Any(t => t.Text == message))
                    throw new InvalidOperationException("The transfer form dropped the draft or failed to show its error.");
                field.Text = usenet ? "563" : "0";
            }
            finally
            {
                // Never add a download or contact a provider during this UI check.
                modal.Hide();
                await showing.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }
    }
}
