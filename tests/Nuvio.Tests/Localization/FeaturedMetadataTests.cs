using Nuvio.Application.Localization;
using Nuvio.Domain.Accounts;

namespace Nuvio.Tests.Localization;

public sealed class FeaturedMetadataTests
{
    private static readonly UiStrings English = new("en");

    [Theory]
    [InlineData("WATCHING", "Watching", "İzleniyor")]
    [InlineData("hold", "On Hold", "Beklemede")]
    [InlineData("ONHOLD", "On Hold", "Beklemede")]
    [InlineData(" on_hold ", "On Hold", "Beklemede")]
    [InlineData("On hold", "On Hold", "Beklemede")]
    [InlineData("on-hold", "On Hold", "Beklemede")]
    [InlineData("CoMpLeTeD", "Completed", "Tamamlandı")]
    [InlineData("DROPPED", "Dropped", "Bırakıldı")]
    public void WatchStatusesUseLocalizedCasingForMoviesAndSeries(string status, string english, string turkish)
    {
        var title = new LibraryTitle("id", "series", "Example") { Status = status };
        Assert.Equal(english, FeaturedMetadata.From(title, English).Status);
        Assert.Equal(turkish, FeaturedMetadata.From(title with { ContentType = "movie" }, new("tr")).Status);
        Assert.Equal(status, title.Status);
    }

    [Theory]
    [InlineData("series", "PLANTOWATCH")]
    [InlineData("movie", "planToWatch")]
    [InlineData("series", " plan_to_watch ")]
    [InlineData("movie", "Plan to watch")]
    [InlineData("series", "plan-to-watch")]
    public void PlanToWatchKeepsLibraryLabelCasing(string type, string status)
    {
        var title = new LibraryTitle("id", type, "Example") { Status = status };
        Assert.Equal("Plan to Watch", FeaturedMetadata.From(title, English).Status);
        Assert.Equal("İzlenecekler", FeaturedMetadata.From(title, new("tr")).Status);
        Assert.Equal(status, title.Status);
        Assert.Equal("PLANNED", FeaturedMetadata.From(title with { Status = "planned" }, English).Status);
    }

    [Fact]
    public void SeriesKeepTheYearRangeWithTheRuntimeAboveTheStatusAndScore()
    {
        var series = new LibraryTitle("show", "Series", "Example")
        {
            Genres = ["Drama", "Comedy"], Runtime = "65", ReleaseInfo = "2016–2025",
            Status = " ended ", ImdbRating = 8.6f
        };
        var text = FeaturedMetadata.From(series, English);
        Assert.Equal("Series  •  Drama  •  1h 5m  •  2016–2025", text.Summary);
        Assert.Equal("ENDED", text.Status);
        Assert.Equal("8.6", text.Rating);
        Assert.False(text.InlineRating);
        Assert.Equal("SONA ERDİ", FeaturedMetadata.From(series, new("tr")).Status);
        Assert.Equal("ONGOING", FeaturedMetadata.From(series with { Status = "Returning Series" }, English).Status);
        Assert.False(FeaturedMetadata.From(series with { Status = null }, English).InlineRating);
    }

    [Fact]
    public void AFilmWithoutAStatusKeepsItsScoreInline()
    {
        var movie = new LibraryTitle("film", "movie", "Example") { ImdbRating = 7, ReleaseInfo = "2025" };
        var text = FeaturedMetadata.From(movie, English);
        Assert.Equal("Movie  •  2025", text.Summary);
        Assert.Equal("7.0", text.Rating);
        Assert.Empty(text.Status);
        Assert.True(text.InlineRating);
        var cancelled = FeaturedMetadata.From(movie with { Status = "Canceled" }, English);
        Assert.Equal("CANCELLED", cancelled.Status);
        Assert.False(cancelled.InlineRating);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(10.1f)]
    [InlineData(float.NaN)]
    public void InvalidRatingsHideTheWholeScore(float rating)
    {
        var film = new LibraryTitle("film", "movie", "Example") { ImdbRating = rating };
        var text = FeaturedMetadata.From(film, English);
        Assert.Empty(text.Rating);
        Assert.False(text.InlineRating);
    }
}
