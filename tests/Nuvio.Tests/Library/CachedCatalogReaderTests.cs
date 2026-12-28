using System.Text.Json;
using Nuvio.Infrastructure.Library;

namespace Nuvio.Tests.Library;

public sealed class CachedCatalogReaderTests
{
    [Fact]
    public async Task OfflineCatalogPreservesTitleOrderWithLocalArtwork()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Nuvio.slnx")))
            root = root.Parent;
        Assert.NotNull(root);
        var directory = Path.Combine(root.FullName, "tests", "VisualFixtures");
        var catalog = await new CachedCatalogReader(directory).ReadAsync();
        Assert.Equal("Featured documentaries - Movies", catalog.Name);
        var titles = catalog.Titles;
        Assert.Equal(10, titles.Count);
        var first = titles[0];
        Assert.Equal("movie-0", first.ContentId);
        Assert.Equal("movie", first.ContentType);
        Assert.Equal("The Last Eclipse", first.Name);
        Assert.Equal("2025", first.ReleaseInfo);
        Assert.Equal("1h 33m", first.Runtime);
        Assert.Equal(8.1f, first.ImdbRating);
        Assert.Equal(["Nature", "Documentary"], first.Genres);
        Assert.Equal("Plum Season", titles[^1].Name);
        Assert.All(titles, item =>
        {
            Assert.Equal(item.Poster, item.Background);
            Assert.NotNull(item.Poster);
            var uri = new Uri(item.Poster);
            Assert.True(uri.IsFile);
            Assert.Equal(directory, Path.GetDirectoryName(uri.LocalPath));
            Assert.True(File.Exists(uri.LocalPath));
        });
    }

    [Fact]
    public async Task LocalLogosUseTheSameDirectoryBoundaryAsPosters()
    {
        var folder = Directory.CreateTempSubdirectory("nuvio-catalog-");
        try
        {
            var file = Path.Combine(folder.FullName, "films.json");
            var logo = Path.Combine(folder.FullName, "title.png");
            await File.WriteAllBytesAsync(logo, [1]);
            const string catalog = """
                {"metas":[{"id":"show","type":"series","name":"Show","status":"Ended","logo":"title.png"}]}
                """;
            await File.WriteAllTextAsync(file, catalog);
            var reader = new CachedCatalogReader(folder.FullName);
            var title = Assert.Single((await reader.ReadAsync()).Titles);
            Assert.Equal(new Uri(logo).AbsoluteUri, title.Logo);
            Assert.Equal("Ended", title.Status);
            await File.WriteAllTextAsync(file, catalog.Replace("title.png", "https://outside.test/title.png"));
            await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadAsync());
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("../outside.jpg")]
    [InlineData(@"..\outside.jpg")]
    [InlineData(@"C:\outside.jpg")]
    [InlineData("https://example.org/image.jpg")]
    [InlineData("file:///C:/outside.jpg")]
    [InlineData("missing.jpg")]
    [InlineData("films.json")]
    public async Task RejectsArtworkOutsideTheLocalCache(string poster)
    {
        var folder = Directory.CreateTempSubdirectory("nuvio-catalog-");
        try
        {
            var cache = folder.CreateSubdirectory("cache");
            await File.WriteAllBytesAsync(Path.Combine(folder.FullName, "outside.jpg"), [1]);
            var source = new { metas = new[] { new { id = "id", name = "film", type = "movie", poster } } };
            await File.WriteAllTextAsync(Path.Combine(cache.FullName, "films.json"), JsonSerializer.Serialize(source));
            var reader = new CachedCatalogReader(cache.FullName);
            await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadAsync());
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
