using System.Globalization;
using Nuvio.Domain.Accounts;

namespace Nuvio.Application.Localization;

public sealed record FeaturedMetadata(string Summary, string Status, string Rating, bool InlineRating)
{
    public static FeaturedMetadata From(LibraryTitle title, UiStrings labels, bool local = false)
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
            kind, title.Genres.FirstOrDefault(), title.Runtime, title.ReleaseInfo
        }.Where(value => !string.IsNullOrWhiteSpace(value)));
        var status = StatusLabel(title.Status?.Trim() ?? "", type == "series", labels);
        var rating = title.ImdbRating is > 0 and <= 10
            ? title.ImdbRating.Value.ToString("0.0", CultureInfo.InvariantCulture) : "";
        return new(summary, status, rating, rating.Length > 0 && status.Length == 0 && type == "movie");
    }

    private static string StatusLabel(string status, bool series, UiStrings labels)
    {
        if (status.Length == 0 || status.Contains("://")) return "";
        var code = status.ToLowerInvariant();
        // Library labels keep their localized casing, separate from production status badges.
        if (code is "plantowatch" or "plan to watch" or "plan_to_watch" or "plan-to-watch")
            return labels[LabelKey.LibraryStatusPlanToWatch];
        LabelKey? key = code switch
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
