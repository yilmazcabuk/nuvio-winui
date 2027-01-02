using System.Globalization;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Settings;

namespace Nuvio.Application.Localization;

public sealed record FeaturedMetadata(string Summary, string Status, string Rating, bool InlineRating)
{
    public static FeaturedMetadata From(LibraryTitle title, UiStrings labels, bool local = false, HomeCustomization? options = null)
    {
        var type = title.CatalogType();
        var kind = type switch
        {
            "movie" => labels[LabelKey.MediaMovie],
            "series" => labels[LabelKey.MediaSeries],
            _ => local ? labels[LabelKey.WindowsLocalVideo] : title.ContentType
        };
        var summary = string.Join("  •  ", new[]
        {
            kind, options?.ShowGenres == false ? null : title.Genres.FirstOrDefault(),
            options?.ShowRuntime == false ? null : title.Runtime,
            options?.ShowYear == false ? null : title.ReleaseInfo
        }.Where(value => !string.IsNullOrWhiteSpace(value)));
        var status = StatusLabel(title.Status?.Trim() ?? "", type == "series", labels);
        var rating = options?.ShowRatings != false && title.ImdbRating is > 0 and <= 10
            ? title.ImdbRating.Value.ToString("0.0", CultureInfo.InvariantCulture) : "";
        return new(summary, status, rating, rating.Length > 0 && status.Length == 0 && type == "movie");
    }

    private static string StatusLabel(string status, bool series, UiStrings labels)
    {
        if (status.Length == 0 || status.Contains("://")) return "";
        // Library labels keep their localized casing, separate from production status badges.
        if (labels.WatchStatus(status) is { } watchStatus) return watchStatus;
        LabelKey? key = status.ToLowerInvariant() switch
        {
            "ended" => series ? LabelKey.SeriesStatusEnded : LabelKey.MovieStatusEnded,
            "continuing" or "returning series" => series ? LabelKey.SeriesStatusContinuing : LabelKey.MovieStatusContinuing,
            "current" => series ? LabelKey.SeriesStatusCurrent : LabelKey.MovieStatusCurrent,
            "cancelled" or "canceled" => series ? LabelKey.SeriesStatusCancelled : LabelKey.MovieStatusCancelled,
            "released" => series ? LabelKey.SeriesStatusReleased : LabelKey.MovieStatusReleased,
            "planned" => series ? LabelKey.SeriesStatusPlanned : LabelKey.MovieStatusPlanned,
            "rumored" => series ? LabelKey.SeriesStatusRumored : LabelKey.MovieStatusRumored,
            "in production" => series ? LabelKey.SeriesStatusInProduction : LabelKey.MovieStatusInProduction,
            "post production" => series ? LabelKey.SeriesStatusPostProduction : LabelKey.MovieStatusPostProduction,
            _ => null
        };
        return (key is { } known ? labels[known] : status).ToUpper(CultureInfo.GetCultureInfo(labels.Locale));
    }
}
