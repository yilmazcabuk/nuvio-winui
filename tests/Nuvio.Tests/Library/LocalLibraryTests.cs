using Nuvio.Application.Library;
using Nuvio.Domain.Library;
using Nuvio.Infrastructure.Library;

namespace Nuvio.Tests.Library;

public sealed class LocalLibraryTests : IDisposable
{
    private readonly DirectoryInfo preview = Directory.CreateTempSubdirectory("nuvio-library-");
    private LocalLibraryService Open() => new(new JsonLocalLibraryStore(preview.FullName));

    [Fact]
    public async Task DisconnectedFilesKeepTheirTitlesAndOriginalPathSpelling()
    {
        var path = Path.Combine(preview.FullName, "unmounted", "Summer.Été.MKV");
        var saved = await Open().AddAsync(1, path);
        var alias = Path.Combine(preview.FullName, "unmounted", ".", "summer.été.mkv");
        Assert.Equal(saved, await Open().AddAsync(1, alias));
        Assert.Equal(new LocalVideo(path, "Summer.Été"), Assert.Single(await Open().ListAsync(1)));
        Assert.False(File.Exists(path));
        await Open().RemoveAsync(1, alias);
        Assert.Empty(await Open().ListAsync(1));
    }

    [Fact]
    public async Task RemovingAReferenceLeavesTheVideoAndOtherProfilesUntouched()
    {
        var path = Path.Combine(preview.FullName, "Film.mp4");
        await File.WriteAllTextAsync(path, "fixture");
        var first = await Open().AddAsync(1, path);
        Assert.Empty(await Open().ListAsync(2));
        await Open().AddAsync(2, path);
        await Open().RemoveAsync(1, path);
        await Open().RemoveAsync(1, path);
        Assert.Empty(await Open().ListAsync(1));
        Assert.Equal(first, Assert.Single(await Open().ListAsync(2)));
        Assert.Equal("fixture", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task PickerExtensionsWorkWithoutScanningForMedia()
    {
        foreach (var extension in LocalVideo.SupportedExtensions)
        {
            var path = Path.Combine(preview.FullName, "Movie" + extension.ToUpperInvariant());
            Assert.Equal("Movie", (await Open().AddAsync(1, path)).Title);
        }
        Assert.Equal(LocalVideo.SupportedExtensions.Count, (await Open().ListAsync(1)).Count);
    }

    [Fact]
    public async Task RejectsUnsupportedOrAmbiguousInputBeforeCreatingStorage()
    {
        foreach (var path in new[]
        {
            "relative.mp4", "https://example.org/film.mkv", Path.Combine(preview.FullName, "Film.mp4.exe"),
            Path.Combine(preview.FullName, ".mp4"), Path.Combine(preview.FullName, "Film")
        })
        {
            await Assert.ThrowsAsync<ArgumentException>(() => Open().AddAsync(1, path));
        }
        Assert.Empty(preview.GetFiles());
    }

    [Fact]
    public async Task ConcurrentAdditionsRetainEveryDistinctPathOnce()
    {
        var videos = Enumerable.Range(1, 8).Select(i => Path.Combine(preview.FullName, i.ToString(), "Film.m4v"));
        await Task.WhenAll(videos.Concat(videos).Select(path => Open().AddAsync(1, path)));
        var saved = await Open().ListAsync(1);
        Assert.Equal(videos.Order(), saved.Select(item => item.Path).Order());
        Assert.Single(preview.GetFiles());
    }

    [Fact]
    public async Task InvalidLibraryIsPreservedOnDisk()
    {
        var file = Path.Combine(preview.FullName, "library-1.json");
        await File.WriteAllTextAsync(file, "[null]");
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Open().AddAsync(1, Path.Combine(preview.FullName, "Film.mp4")));
        Assert.Equal("[null]", await File.ReadAllTextAsync(file));
        Assert.Single(preview.GetFiles());
    }

    public void Dispose() => preview.Delete(recursive: true);
}
