using Nuvio.Windows.Artwork;

namespace Nuvio.Tests.Artwork;

public sealed class LandscapeArtworkTests
{
    private const string Poster = "https://images.metahub.space/poster/small/tt1234567/img";
    private const string Medium = "https://images.metahub.space/background/medium/tt1234567/img";
    private const string Large = "https://images.metahub.space/background/large/tt1234567/img";

    [Fact]
    public void EpisodeStillsPrecedeLandscapeArtWithoutRetryingDuplicateUrls()
    {
        var art = new LandscapeArtwork(Medium, Poster, Medium, Poster, "episode");
        Assert.Equal(["episode", Medium, Poster], art.Candidates(692));
        Assert.Equal(["episode", Large, Medium, Poster], art.Candidates(1920));
    }

    [Fact]
    public void PosterOnlyTitlesPreferTheMatchingWideImage()
    {
        var art = new LandscapeArtwork(" ", Poster);
        Assert.Equal([Medium, Poster], art.Candidates(692));
        Assert.Equal([Large, Poster], art.Candidates(1920));
        Assert.Equal(["catalog", Large, Poster], (art with { CatalogBackdrop = "catalog" }).Candidates(1920));
        Assert.Empty(new LandscapeArtwork(null, null).Candidates(1920));
    }

    [Theory]
    [InlineData(Poster + "?token=private")]
    [InlineData("https://other.test/poster/small/tt1234567/img")]
    [InlineData("https://images.metahub.space/poster/small/opaque/img")]
    [InlineData("https://images.metahub.space/private/small/tt1234567/img")]
    [InlineData("file:///C:/catalog/cover.png")]
    public void NeverDerivesNewRequestsFromArbitraryPosterAddresses(string poster) =>
        Assert.Equal([poster], new LandscapeArtwork(null, poster).Candidates(1920));
}
