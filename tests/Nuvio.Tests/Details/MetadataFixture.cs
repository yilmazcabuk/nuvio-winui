using System.Net;
using Nuvio.Application.Details;
using Nuvio.Application.Library;
using Nuvio.Domain.Accounts;
using Nuvio.Infrastructure.Metadata;
using Nuvio.Infrastructure.Streams;
using Nuvio.Windows.Accounts;

namespace Nuvio.Tests.Details;

internal sealed class MetadataFixture : TimeProvider, IDisposable
{
    private readonly DirectoryInfo temp = Directory.CreateTempSubdirectory("nuvio-detail-");
    private readonly AddonStreamProvider addons;
    private readonly HttpClient tmdb;
    private readonly ProfileCatalog catalog;
    public DateTimeOffset Now { get; set; } = DateTimeOffset.Parse("2026-11-01T06:00:00Z");
    public override DateTimeOffset GetUtcNow() => Now;
    public Action? OnDelay { get; set; }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        Now += dueTime;
        OnDelay?.Invoke();
        return base.CreateTimer(callback, state, TimeSpan.Zero, period);
    }

    public List<Uri> Requests { get; } = [];
    public string Root => temp.FullName;
    public LibraryTitle Title { get; } = new("tt1234567", "Series", "Catalog")
    {
        Background = "https://images.example/art.jpg", Poster = "https://images.example/movie.jpg"
    };
    public string? Payload { get; set; } = """
        {"meta":{"id":"tt1234567","type":"series","name":"Provider","description":"Provider synopsis",
          "imdbRating":"8.5","cast":["One","Two"],"director":"Director",
          "videos":[{"id":"V:A","season":1,"episode":1,"title":"Pilot","overview":"A secret",
                    "thumbnail":"https://images.example/pilot.jpg","released":"2026-11-01T04:30:00Z","rating":"7.2"},
                    {"id":"V:B","season":2,"episode":2,"title":"Finale","released":"2026-11-05T06:00:00Z"}]}}
        """;
    public Func<Uri, string?> Tmdb { get; set; } = _ => null;

    public MetadataFixture()
    {
        addons = new(new Handler(request =>
        {
            Assert.Null(request.Headers.Authorization);
            Requests.Add(request.RequestUri!);
            return request.RequestUri!.AbsolutePath.EndsWith("manifest.json", StringComparison.Ordinal)
                ? """{"resources":["stream"]}""" : Payload;
        }));
        tmdb = new(new Handler(request =>
        {
            var uri = request.RequestUri!;
            Assert.Equal("api.themoviedb.org", uri.Host);
            Assert.Equal("https", uri.Scheme);
            Assert.Equal("Bearer test-token", request.Headers.Authorization?.ToString());
            Requests.Add(uri);
            return Tmdb(uri);
        }));
        catalog = new(new(addons), new MemoryCatalog());
    }

    public Task ConnectAsync(string name = "test") => catalog.ConnectAsync($"https://fixture.example/{name}/manifest.json");
    public Task InstallAsync(string manifest) => catalog.InstallAsync(manifest);

    public DetailService Service(string language = "", string profile = "one", ICreditPortraits? portraits = null,
        IPersonFilmography? filmography = null, IImdbRatings? ratings = null, ITomatometerSource? tomatoes = null) => new(catalog,
        new MetadataProvider(addons, tmdb, language == "" ? "" : "test-token", language),
        new ProtectedMetadataStore(Path.Combine(Root, profile), DpapiProtector.Protect, DpapiProtector.Unprotect), this,
        new Random(121), portraits, filmography, ratings, tomatoes);

    public void Dispose()
    {
        tmdb.Dispose();
        addons.Dispose();
        temp.Delete(true);
    }

    private sealed class Handler(Func<HttpRequestMessage, string?> read) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string? text = read(request);
            return Task.FromResult(new HttpResponseMessage(text == null ? HttpStatusCode.BadGateway : HttpStatusCode.OK)
            {
                Content = new StringContent(text ?? "")
            });
        }
    }

    private sealed class MemoryCatalog : IProfileCatalogStore
    {
        public Task<SavedCatalog?> ReadAsync(CancellationToken ct) => Task.FromResult<SavedCatalog?>(null);
        public Task ReplaceAsync(SavedCatalog? catalog, CancellationToken ct) => Task.CompletedTask;
    }
}
