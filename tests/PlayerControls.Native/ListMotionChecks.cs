using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Nuvio.Application.Localization;
using Nuvio.Domain.Cloud;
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
            view.UpdateLayout();
            var loadingTop = view.Status.TransformToVisual(view.Panel).TransformPoint(default).Y;
            view._episodes = new Episode[] { new("one", 1, 1, "First"), new("two", 2, 1, "Second") };
            view.ShowSeasons(view._episodes);
            view.Seasons.SelectedIndex = 1;
            view.UpdateLayout();
            if (view.Choices.Items.Single() is not StreamChoice { Episode.Season: 2 } ||
                view.Spinner.IsActive || view.Status.Visibility == Visibility.Visible)
                throw new InvalidOperationException("Stale loading state or season after changing streams.");
            if (loadingTop <= 0 || view.Choices.TransformToVisual(view.Panel).TransformPoint(default).Y != loadingTop)
                throw new InvalidOperationException("The season selector moved the results area.");
            results.Add("The results area keeps its position when the season selector loads");
            var row = (Grid)((ListViewItem)view.Choices.ContainerFromIndex(0)).ContentTemplateRoot;
            DesignGallery.CheckHovers(view, "Stream seasons", results);
            var size = row.ActualSize;
            view.SetRowSurface(row, true);
            if ((row.BackgroundTransition != null) != DesktopMotion.Enabled || !ReferenceEquals(row.Background, view.Resources["RowHover"]))
                throw new InvalidOperationException("Unexpected hover policy.");
            view.LeaveRow(row, null!);
            view.UpdateLayout();
            if (!ReferenceEquals(row.Background, view.Resources["RowSurface"]) || size != row.ActualSize)
                throw new InvalidOperationException("A stream row shifted or stayed highlighted on exit.");
            view.SetRowSurface(row, true);
            view.ResetRow(row, new());
            if (row.BackgroundTransition != null) throw new InvalidOperationException("Hover survived recycling.");
            results.Add("Stream choices follow the latest season and release hover feedback on recycle");
            view.Search("first");
            if (view.Choices.Items.Count != 0 || view.Retry.Visibility == Visibility.Visible)
                throw new InvalidOperationException("A filtered season offered a provider retry.");
            view.Seasons.SelectedIndex = 0;
            if (view.Choices.Items.Single() is not StreamChoice { Episode.Season: 1 })
                throw new InvalidOperationException("Episode search did not follow the selected season.");
            view.Search("");
            var direct = new StreamChoice(new StreamOption("File", "", "https://example.test/video.mp4?token=abc"));
            var playlist = new StreamChoice(new StreamOption("HLS", "", "https://example.test/live.m3u8"));
            view.Seasons.Visibility = Visibility.Collapsed;
            view.ShowChoices([direct, playlist]);
            view.UpdateLayout();
            DesignGallery.CheckHovers(view, "Stream choices", results);
            var streamsTop = view.Choices.TransformToVisual(view.Panel).TransformPoint(default).Y;
            view.Search("token");
            view.UpdateLayout();
            if (streamsTop != loadingTop || view.Status.TransformToVisual(view.Panel).TransformPoint(default).Y != streamsTop)
                throw new InvalidOperationException("Autoplay moved the stream results area.");
            results.Add("Showing and hiding Autoplay keeps the results area in place");
            if (view.Choices.Items.Count != 0 || view.AutoPlay.Visibility == Visibility.Visible)
                throw new InvalidOperationException("Search matched a private stream URL.");
            view.Search(" hls ");
            StreamPlan? plan = null;
            view.PlayRequested += (request, _) => plan = request;
            view.StartAutomatic(view.AutoPlay, new());
            if (plan == null || plan.Current != playlist.Stream || plan.AdvanceAfterFailure())
                throw new InvalidOperationException("Autoplay included a hidden stream.");
            results.Add("Search follows season changes and limits autoplay to visible streams");
            view.NotifyDownload("Queued", true);
            DesignGallery.CheckHovers(view, "Stream download notice", results);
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
            DesignGallery.CheckHovers(view, "Paused download", results);
            var done = item with { Id = Guid.NewGuid(), Session = item.Session with { Title = "Finished" },
                Status = DownloadStatus.Completed };
            view.downloads = new[] { item, done };
            view.Search(" FINISH ");
            if (view.pending.Count != 0 || view.finished.Single().Item != done)
                throw new InvalidOperationException("Downloads search did not filter both sections.");
            view.UpdateLayout();
            DesignGallery.CheckHovers(view, "Completed download", results);
            view.SubmitSearch();
            if (FocusManager.GetFocusedElement(view.XamlRoot) is not Button { DataContext: DownloadRow match } || match.Item != done)
                throw new InvalidOperationException("Enter did not focus a matching download.");
            view.Search("missing");
            if (view.Empty.Visibility != Visibility.Visible || view.EmptyHint.Visibility == Visibility.Visible)
                throw new InvalidOperationException("Downloads search showed an empty-queue hint.");
            view.Search("");
            if (view.pending.Single().Item != item || view.finished.Single().Item != done)
                throw new InvalidOperationException("Clearing search lost a download.");
            results.Add("Search filters active and completed downloads without changing the queue");
            view.Width = 376;
            view.UpdateLayout();
            DesignGallery.CheckHovers(view, "Compact Downloads", results);
            if (view.MoreCommands.Visibility != Visibility.Visible || view.Fullscreen.Visibility != Visibility.Collapsed ||
                view.Header.Title != UiStrings.Current[LabelKey.ComposeSettingsRootDownloadsTitle])
                throw new InvalidOperationException("Downloads header did not adapt to a narrow window.");
            view.Width = 551;
            view.UpdateLayout();
            if (view.MoreCommands.Visibility != Visibility.Collapsed || view.ShowFolder.Visibility != Visibility.Visible)
                throw new InvalidOperationException("Downloads actions did not return at desktop width.");
            results.Add("Downloads exposes compact overflow and restores visible actions on resize");
            await view.CheckInvalidFieldAsync(false, results);
            await view.CheckInvalidFieldAsync(true, results);
            results.Add("Invalid torrent index and Usenet port keep the original draft open for correction");
            window.Content = null;
            await Cloud.CloudView.CheckSearchAsync(window, profile, results);
            await Servers.ServersView.CheckRetryAsync(window, results);
        }

        private async Task CheckInvalidFieldAsync(bool usenet, List<string> results)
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
                DesignGallery.CheckHovers(modal, usenet ? "Usenet form" : "Torrent form", results);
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

namespace Nuvio.Desktop.Cloud
{
    public sealed partial class CloudView
    {
        internal static async Task CheckSearchAsync(Window window, ProfileServices profile, List<string> results)
        {
            var view = new CloudView(profile.Cloud);
            view.Loaded -= view.Opened; // Use the fixture listing instead of refreshing a real account.
            var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            view.Loaded += (_, _) => loaded.TrySetResult();
            window.Content = view;
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var file = new CloudFile(CloudProvider.Torbox, CloudKind.File, "1", "1", "First", "Test", 100);
            var other = file with { FileId = "2", Collection = "Second", Name = "Another" };
            var listing = new Application.Cloud.CloudListing(file.Provider, true, new[] { file, other }, null,
                new[] { file.Provider }, true, false);
            view.Render(listing);
            DesignGallery.CheckHovers(view, "Cloud library", results);
            view.Search("SECOND");
            if (view.Files.Items.Single() is not CloudRow row || row.File != other)
                throw new InvalidOperationException("Cloud search missed the matching folder.");
            view.Render(listing, [file]);
            if (view.SearchText.Length != 0 || view.Files.Items.Count != 1)
                throw new InvalidOperationException("Cached files inherited a previous folder filter.");
            view.Render(listing with { Connected = false });
            DesignGallery.CheckHovers(view, "Connected services", results);
            if (view.SearchPlaceholder.Length != 0)
                throw new InvalidOperationException("Search remained available in connected services.");
            results.Add("Cloud search matches folders and resets when the source changes");
        }
    }
}
