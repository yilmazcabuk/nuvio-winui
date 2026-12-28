using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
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
            window.Content = null;
        }
    }
}
