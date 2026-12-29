using Microsoft.UI.Xaml;
using Nuvio.Application.Details;
using Nuvio.Application.Library;
using Nuvio.Domain.Accounts;
using Nuvio.Infrastructure.Metadata;
using Nuvio.Infrastructure.Streams;
using Nuvio.Windows.Accounts;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    private static async Task CheckFeaturedAsync(Window window, ProfileServices profile, Func<Func<bool>, Task> until,
        Action<bool, string> check)
    {
        var source = new FeaturedSource();
        using var addons = new AddonStreamProvider(source);
        using var client = new HttpClient();
        var catalog = new ProfileCatalog(new(addons), source);
        await catalog.RestoreAsync();
        var service = new DetailService(catalog, new MetadataProvider(addons, client, "", ""),
            new ProtectedMetadataStore(profile.DirectoryPath, DpapiProtector.Protect, DpapiProtector.Unprotect), TimeProvider.System, Random.Shared);
        var sparse = new LibraryTitle("show", "series", "Saved show") { Status = "Planned", ImdbRating = 8.4f };
        var complete = new LibraryTitle("full", "movie", "Complete")
        {
            Description = "Already present", Runtime = "88", ReleaseInfo = "2024", Genres = ["Drama"], ImdbRating = 6
        };
        var model = new HomeViewModel(profile.Library, catalog, profile.Saved, profile.Settings, null, profile.NextUp,
            new LibraryTitle[] { sparse, new("slow", "movie", "Slow"), complete }, null, "Test", null, profile.Collections);
        var home = new HomeView(model, window.AppWindow.Id, service) { Width = 1040, Height = 650 };
        var reduced = DesktopMotion.Reduced;
        DesktopMotion.Reduced = true;
        try
        {
            await model.ReloadAsync();
            window.Content = home;
            await until(() => home.IsLoaded && home.Synopsis.Text == "Series overview");
            home.UpdateLayout();
            var card = model.Featured!;
            check(card.Metadata.Contains("Crime") && card.Metadata.Contains("53m") && card.Metadata.Contains("2026"),
                $"A sparse banner fills its metadata without hover or motion ({card.Metadata})");
            check(card.Rating == "8.4" && card.Name == sparse.Name && sparse.Description == null,
                $"Enrichment preserves the saved title and rating ({card.Name}, {card.Rating})");
            check(home.Synopsis.ActualHeight > 0 && source.Requests.Count == 1,
                $"The visible summary loads once ({home.Synopsis.ActualHeight} height, {string.Join(", ", source.Requests)})");
            home.SelectFeatured(1);
            await source.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
            var pending = home.featuredLoad!;
            home.SelectFeatured(2);
            source.Finish.TrySetResult();
            await pending.WaitAsync(TimeSpan.FromSeconds(3));
            check(source.SlowToken.IsCancellationRequested && home.Synopsis.Text == complete.Description &&
                home.featuredLoad == null && source.Requests.Count == 2,
                "Switching titles cancels the old request and skips an already complete banner");
            home.SetCovered(true);
            home.SelectFeatured(0);
            await model.ReloadAsync(preserveBanner: true);
            check(home.featuredLoad == null && model.Featured != card, "A covered Home defers the replacement banner");
            home.SetCovered(false);
            await until(() => home.Synopsis.Text == "Series overview");
            check(source.Requests.Count == 2, $"Returning to Home restores the summary from the profile metadata cache ({string.Join(", ", source.Requests)})");
        }
        finally
        {
            source.Finish.TrySetResult();
            model.Cancel();
            DesktopMotion.Reduced = reduced;
            window.Content = null;
        }
    }

    private sealed class FeaturedSource : HttpMessageHandler, IProfileCatalogStore
    {
        public readonly System.Collections.Concurrent.ConcurrentQueue<string> Requests = new();
        public CancellationToken SlowToken;
        public readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<SavedCatalog?> ReadAsync(CancellationToken ct) =>
            Task.FromResult<SavedCatalog?>(new("https://catalog.test/manifest.json", Array.Empty<LibraryTitle>())
                { ManifestLoaded = true });
        public Task ReplaceAsync(SavedCatalog? catalog, CancellationToken ct) => throw new NotSupportedException();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Enqueue(request.RequestUri!.AbsolutePath);
            if (request.RequestUri!.AbsolutePath == "/meta/series/show.json")
                return new() { Content = new StringContent("""
                    {"meta":{"id":"show","type":"series","name":"Provider title","description":"Series overview",
                      "genres":["Crime"],"runtime":"53 min","releaseInfo":"2026–","imdbRating":7.7,
                      "videos":[{"id":"show:1:1","season":1,"episode":1,"title":"Pilot"}]}}
                    """) };
            if (request.RequestUri.AbsolutePath != "/meta/movie/slow.json")
                throw new InvalidOperationException("Unexpected background request");
            SlowToken = ct;
            Started.TrySetResult();
            await Finish.Task;
            return new() { Content = new StringContent("""{"meta":{"id":"slow","description":"Late response"}}""") };
        }
    }
}
