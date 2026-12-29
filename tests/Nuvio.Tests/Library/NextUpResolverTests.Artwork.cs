using Nuvio.Application.Library;
using Nuvio.Application.Streams;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Streams;

namespace Nuvio.Tests.Library;

public sealed partial class NextUpResolverTests
{
    private static LibraryEntry Resume(int season = 2)
    {
        var session = new PlaybackSession(1, "show", "original", "Drama", season, 7) { IsCatalog = true };
        var point = PlaybackProgress.Capture(session, 35000, 600000, false, 40)!;
        return Assert.Single(BrowseLibrary.Project([], [point], [new("show", "series", "Drama") { Background = "hero" }]));
    }

    [Fact]
    public async Task ResumingASpecialUsesItsOwnStillWithoutSeedingNextUp()
    {
        var special = Resume(0);
        source.Metadata = _ => [new("special", 0, 7, "Special") { Thumbnail = "special-still" },
            new("regular", 1, 7, "Regular") { Thumbnail = "regular-still" }];
        var catalog = new ProfileCatalog(new(source), source);
        await catalog.RestoreAsync();
        var resolver = new NextUpResolver(catalog, new Clock());
        var card = Assert.Single(await resolver.ResolveAsync([special], [], default, includeResumeArtwork: true).ToArrayAsync());
        Assert.Equal("special-still", card.ResumeMetadata?.Thumbnail);
        Assert.False(new NextUpKey("show", 0, 7).IsValid());
        Assert.Null(card.NextEpisode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ContinueWatchingPrefersSeriesMetadataOverAStreamOnlyFirstAddon(bool inCatalog)
    {
        var resume = Resume();
        source.Installed = new("streams", [])
        {
            Others = [new("metadata", inCatalog ? [resume.Title] : []) { Catalogs = [new("series", "top", false)] }]
        };
        source.ProviderEpisodes = (manifest, id) =>
        {
            Assert.Equal("metadata", manifest);
            Assert.Equal("show", id);
            return [new("other-season", 1, 7, "Wrong") { Thumbnail = "s1e7" },
                new("previous", 2, 6, "Wrong") { Thumbnail = "s2e6" },
                new("current", 2, 7, "Right") { Thumbnail = "s2e7" }];
        };
        var catalog = new ProfileCatalog(new(source), source);
        await catalog.RestoreAsync();
        var resolver = new NextUpResolver(catalog, new Clock());
        var card = Assert.Single(await resolver.ResolveAsync([resume], [], default, includeResumeArtwork: true).ToArrayAsync());
        Assert.Equal("s2e7", card.ResumeMetadata?.Thumbnail);
        Assert.Same(resume.Progress, card.Progress);
        Assert.Equal(1, source.Requests);

        // Disabling the second provider leaves the first provider's identity unchanged.
        await catalog.SetEnabledAsync(catalog.Installed[1], false);
        source.ProviderEpisodes = (manifest, _) => manifest == "streams" ? [] : throw new InvalidOperationException();
        Assert.Empty(await resolver.ResolveAsync([resume], [], default, includeResumeArtwork: true).ToArrayAsync());
    }

    [Fact]
    public async Task MissingArtworkUsesOnlyAnUnambiguousMatchingStillAndPreservesTheOriginalEpisode()
    {
        var resume = Resume();
        source.Installed = new("missing", [resume.Title])
        {
            Others = [new("disabled", []) { Enabled = false }, new("subtitles", []) { Subtitles = new([], true) },
                new("empty", []), new("wrong", []), new("ambiguous", []), new("primary", []), new("artwork", [])]
        };
        source.ProviderEpisodes = (manifest, _) => manifest switch
        {
            "missing" => throw new StreamDiscoveryException("Unavailable"),
            "empty" => [],
            "wrong" => [new("original", 1, 7, "Wrong season") { Thumbnail = "wrong" }],
            "ambiguous" => [new("a", 2, 7, "A") { Thumbnail = "a" }, new("b", 2, 7, "B") { Thumbnail = "b" }],
            "primary" => [new("primary-id", 2, 7, "Primary title") { Thumbnail = "hero" }],
            "artwork" => [new("different-id", 2, 7, "Other title") { Thumbnail = "still" }],
            _ => throw new InvalidOperationException("Unexpected provider")
        };
        var catalog = new ProfileCatalog(new(source), source);
        await catalog.RestoreAsync();
        var resolver = new NextUpResolver(catalog, new Clock());
        for (var i = 0; i < 2; i++)
        {
            var card = Assert.Single(await resolver.ResolveAsync([resume], [], default, includeResumeArtwork: true).ToArrayAsync());
            Assert.Equal(new Episode("primary-id", 2, 7, "Primary title") { Thumbnail = "still" }, card.ResumeMetadata);
            Assert.Same(resume.Progress, card.Progress);
        }
        Assert.Equal(6, source.Requests);
    }

    [Fact]
    public async Task EnablingThumbnailsFillsTheExistingNextEpisodeWithoutChangingTheSuggestion()
    {
        var show = Show("show");
        source.Installed = new("primary", [show.Title]) { Others = [new("secondary", [])] };
        source.ProviderEpisodes = (manifest, _) => manifest == "primary"
            ? [new("one", 1, 1, "One"), new("two", 1, 2, "Two")]
            : [new("alias", 1, 2, "Alternate") { Thumbnail = "second" }, new("three", 1, 3, "Third") { Thumbnail = "third" }];
        var catalog = new ProfileCatalog(new(source), source);
        await catalog.RestoreAsync();
        var resolver = new NextUpResolver(catalog, new Clock());
        var initial = Assert.Single(await resolver.ResolveAsync([show], [], default).ToArrayAsync());
        Assert.Null(initial.NextEpisode!.Thumbnail);
        Assert.Equal(1, source.Requests);
        var card = Assert.Single(await resolver.ResolveAsync([show], [], default, includeResumeArtwork: true).ToArrayAsync());
        Assert.Equal(initial.NextEpisode with { Thumbnail = "second" }, card.NextEpisode);
    }
}
