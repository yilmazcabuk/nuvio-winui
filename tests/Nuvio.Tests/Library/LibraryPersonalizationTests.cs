using Nuvio.Application.Library;
using Nuvio.Application.Streams;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Library;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Settings;
using Nuvio.Infrastructure.Storage;
using Nuvio.Windows.Artwork;

namespace Nuvio.Tests.Library;

public sealed class LibraryPersonalizationTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nuvio-personal-library-");
    private static SavedLibraryView View() => new(Guid.NewGuid(), "Friday night", LibrarySort.TitleAscending,
        LibraryFilter.Unwatched, "movie", "Drama", 2021, 2024, false, PosterStyle.Square, 164, true);

    private static LibraryEntry Drama(string id, string? year, string kind = "movie") =>
        new(new LibraryTitle(id, kind, id) { Genres = ["drama"], ReleaseInfo = year }, null, null);

    private PersonalLibrary Open(string id = "one") =>
        new(new ProtectedProfileSnapshot<LibraryPersonalization>(Path.Combine(root.FullName, id), "personalLibrary",
            bytes => bytes.ToArray(), bytes => bytes.ToArray()));

    [Fact]
    public void RulesReevaluateWhenMoviesAreSavedWatchedOrRemoved()
    {
        var view = View();
        var newest = Drama("Zulu", "2024");
        var oldest = Drama("Amber", "2021–2023");
        var seen = Drama("Tide", "2022") with { Progress = PlaybackProgress.Capture(
            new PlaybackSession(1, "Tide", "Tide", "Tide"), 149000, 150000, false, 1) };
        LibraryEntry[] library = [newest, oldest, seen, Drama("No date", null), Drama("Too early", "2020"),
            Drama("Future", "2025"), Drama("Series", "2022", "series"),
            Drama("Browse only", "2022") with { InLibrary = false }];
        Assert.Equal([oldest, newest], LibraryQuery.SavedView(library, view));
        var added = Drama("Echo", "2023");
        Assert.Equal([added, newest], LibraryQuery.SavedView([.. library.Except([oldest]), added], view));
        Assert.Equal([seen], LibraryQuery.SavedView(library, view with { Filter = LibraryFilter.Watched }));
    }

    [Fact]
    public async Task PersonalArtworkFollowsIdentityWithoutChangingPublicMetadataOrOtherProfiles()
    {
        var editor = Open();
        var movie = Drama("one", "2023");
        var series = Drama("one", "2023", "series");
        var video = new LocalVideo(@"C:\Videos\one.mp4", "one");
        var local = movie with { File = video };
        var images = new TitleArtworkChoice(@"C:\Art\one.png", @"C:\Art\one.jpg", @"C:\Art\logo.webp");
        await editor.ChooseArtworkAsync(movie, images, default);
        await editor.ChooseArtworkAsync(local, images with { Logo = null }, default);
        var reloaded = Open();
        await reloaded.LoadAsync(default);
        Assert.Equal(images, reloaded.ArtworkFor(movie));
        Assert.Null(movie.Title.Poster);
        Assert.Null(movie.Preview().Logo);
        Assert.Null(reloaded.ArtworkFor(series));
        Assert.Equal(images with { Logo = null }, reloaded.ArtworkFor(local with { File = video with { Path = @"c:\videos\one.mp4" } }));
        var other = Open("two");
        await other.LoadAsync(default);
        Assert.Null(other.ArtworkFor(movie));
        await reloaded.ChooseArtworkAsync(movie, new(), default);
        Assert.Null(reloaded.ArtworkFor(movie));
        Assert.Single(reloaded.Current.Artwork);
    }

    [Fact]
    public async Task InvalidAndDuplicateViewNamesCannotReplaceWorkingViews()
    {
        var editor = Open();
        var view = View();
        await editor.EditAsync(data => data.Save(view), default);
        foreach (var invalid in new[] { View() with { Name = view.Name.ToLowerInvariant() }, view with { Name = " " },
            view with { Kind = "tv" }, view with { FromYear = 2026 }, view with { ThroughYear = 10000 },
            view with { Style = (PosterStyle)200 }, view with { PosterWidth = 400 } })
            await Assert.ThrowsAsync<InvalidDataException>(() => editor.EditAsync(data => data.Save(invalid), default));
        var reloaded = Open();
        await reloaded.LoadAsync(default);
        Assert.Equal(view, Assert.Single(reloaded.Current.Views));
        var edited = view with { Name = "Drama", PinToHome = false, ListView = true };
        await reloaded.EditAsync(data => data.Save(edited), default);
        Assert.Equal(edited, Assert.Single(reloaded.Current.Views));
        await reloaded.EditAsync(data => data.Delete(view.Id), default);
        Assert.Empty(reloaded.Current.Views);
    }

    [Fact]
    public async Task UserArtworkDoesNotRelaxCatalogImagePolicy()
    {
        var file = Path.Combine(root.FullName, "sample.jpg");
        await File.WriteAllBytesAsync(file, [1, 2]);
        using var local = await CoverSource.OpenUserImageAsync(file, default);
        Assert.NotNull(local);
        Assert.Null(await CoverSource.OpenPictureAsync(new Uri(file).AbsoluteUri, default));
        Assert.Null(await CoverSource.OpenUserImageAsync(@"\\server\images\art.png", default));
        Assert.Null(await CoverSource.OpenUserImageAsync("https://example.org/art.png", default));
        Assert.Null(await CoverSource.OpenUserImageAsync(file + ":hidden.png", default));
    }

    [Fact]
    public void PostersRespectKnownResolutionTagsAndValidatedSettings()
    {
        Assert.Equal(2160, StreamMetadata.ResolutionTag("Title_4K"));
        Assert.Equal(1080, StreamMetadata.ResolutionTag("Movie.1080p.mkv"));
        Assert.Null(StreamMetadata.ResolutionTag("2012"));
        Assert.True(new LibraryCustomization().IsValid());
        Assert.True(new LibraryCustomization(PosterStyle.Minimal, 96, PosterHover.Lift, PosterProgress.Circle).IsValid());
        Assert.True(new LibraryCustomization(PosterStyle.Landscape, 320).IsValid());
        Assert.False(new LibraryCustomization(PosterWidth: 95).IsValid());
        Assert.False(new LibraryCustomization(Hover: (PosterHover)(-1)).IsValid());
        Assert.False(new LibraryCustomization(Progress: (PosterProgress)99).IsValid());
    }

    public void Dispose() => root.Delete(recursive: true);
}
