using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Library;
using Nuvio.Domain.Accounts;
using Nuvio.Infrastructure.Library;
using Nuvio.Infrastructure.Playback;
using Nuvio.Infrastructure.Streams;

namespace Nuvio.Desktop.Details;

public sealed partial class DetailsView
{
    internal static async Task CheckMotionAsync(Window window, List<string> results)
    {
        var title = new LibraryTitle("tt0000001", "movie", "Motion test")
        {
            Description = string.Concat(Enumerable.Repeat("A long description wraps across several lines. ", 16))
        };
        var view = new DetailsView(new LibraryEntry(title, null, null), editable: true) { Width = 1024, Height = 720 };
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        view.Loaded += (_, _) => loaded.TrySetResult();
        var reduced = DesktopMotion.Reduced;
        try
        {
            DesktopMotion.Reduced = false;
            window.Content = new Grid { Children = { view } };
            window.Activate();
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10));
            // Text trimming is reported after the first layout and font pass.
            for (var i = 0; i < 50 && view.Expand.Visibility != Visibility.Visible; i++) await Task.Delay(30);
            view.UpdateLayout();
            var height = view.Synopsis.ActualHeight;
            var width = view.Play.ActualWidth;
            Check(height > 0 && view.Expand.Visibility == Visibility.Visible && width > 0,
                $"Details starts with a trimmed synopsis and accessible Play action ({height}, {view.Expand.Visibility}, {width})");

            view.ToggleSynopsis(view.Expand, new());
            view.MoreActions(view.More, new());
            Check((view.synopsisMotion != null) == DesktopMotion.Enabled && (view.actionMotion != null) == DesktopMotion.Enabled,
                "Details respects Windows motion settings");
            await Settle();
            Check(view.Synopsis.ActualHeight > height && view.SynopsisRotation.Angle == 180 && double.IsNaN(view.Synopsis.Height),
                "Expanded synopsis returns to automatic height");
            Check(view.SecondaryActions.ActualWidth > 0 && view.ActionClip.Rect.Width > 0 &&
                view.Play.ActualWidth < width && view.MoreRotation.Angle == 90,
                $"Actions open beside Play ({view.SecondaryActions.ActualWidth}, {view.Play.ActualWidth}, {view.MoreRotation.Angle})");

            view.MoreActions(view.More, new());
            await Task.Delay(45);
            view.MoreActions(view.More, new());
            await Settle();
            Check(view.SecondaryActions.Visibility == Visibility.Visible && view.SecondaryActions.IsHitTestVisible &&
                view.Save.IsTabStop, "Reopening actions during close keeps the latest controls interactive");

            DesktopMotion.Reduced = true;
            view.ToggleSynopsis(view.Expand, new());
            view.MoreActions(view.More, new());
            view.UpdateLayout();
            Check(view.synopsisMotion == null && view.actionMotion == null && view.Synopsis.ActualHeight == height &&
                view.SecondaryActions.Visibility == Visibility.Collapsed && view.Play.ActualWidth == width,
                "Reduced motion restores both controls immediately");

            DesktopMotion.Reduced = false;
            view.Width = 400;
            view.UpdateLayout();
            view.MoreActions(view.More, new());
            await Settle();
            Check(Grid.GetRow(view.SecondaryActions) == 1 && view.SecondaryActions.ActualHeight > 0 &&
                double.IsNaN(view.SecondaryActions.Height), "Compact actions open on a separate row");
            view.CheckDetailActions(Check);
            await CheckCatalogPreviewAsync(Check);
        }
        finally
        {
            DesktopMotion.Reduced = reduced;
            window.Content = null;
        }

        async Task Settle()
        {
            for (var i = 0; i < 100 && (view.synopsisMotion != null || view.actionMotion != null); i++)
                await Task.Delay(30);
            view.UpdateLayout();
            if (view.synopsisMotion != null || view.actionMotion != null)
                throw new TimeoutException("Details transitions did not settle.");
        }

        void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException(label);
            results.Add(label);
        }
    }

    private static async Task CheckCatalogPreviewAsync(Action<bool, string> check)
    {
        var saved = new LibraryTitle("tt123", "series", "Saved show") { ImdbRating = 8.4f };
        var cached = saved with
        {
            Name = "Catalog name", Genres = ["Drama"], ReleaseInfo = "2026–", Runtime = "45", Description = "Cached overview"
        };
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var library = new BrowseLibrary(new(new JsonLocalLibraryStore(root)),
            new(new JsonPlaybackProgressStore(root), TimeProvider.System), 1);
        var collection = new SavedLibraryService(new ProtectedLibraryStore(root, b => b, b => b), 1, TimeProvider.System);
        using var provider = new AddonStreamProvider();
        var catalog = new ProfileCatalog(new(provider), new PreviewCatalog(cached));
        await catalog.RestoreAsync();
        var entry = (await library.LoadProfileAsync(catalog, collection, new[] { saved }, default)).Single();
        var view = new DetailsView(entry, true);
        check(view.Heading.Text == saved.Name && view.Synopsis.Text == cached.Description &&
            view.Genres.Text == "Drama" && view.Metadata.Text.Contains("2026") && view.Metadata.Text.Contains("45m"),
            "Details shows cached catalog fields before a provider responds");

        view.ApplyTitle(saved with { Runtime = "52", Description = "Fresh overview" });
        check(view.Synopsis.Text == "Fresh overview" && view.Genres.Text == "Drama" &&
            view.Metadata.Text.Contains("2026") && view.Metadata.Text.Contains("52m") && ReferenceEquals(view.Entry.Title, saved),
            "Sparse details override only supplied fields and preserve the saved title");
    }

    private sealed class PreviewCatalog(LibraryTitle cached) : IProfileCatalogStore
    {
        public Task<SavedCatalog?> ReadAsync(CancellationToken ct) =>
            Task.FromResult<SavedCatalog?>(new("https://catalog.test/manifest.json", new[] { cached }));
        public Task ReplaceAsync(SavedCatalog? catalog, CancellationToken ct) => throw new NotSupportedException();
    }
}
