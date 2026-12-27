using Nuvio.Application.Library;
using Nuvio.Domain.Calendar;
using Nuvio.Domain.Streams;

namespace Nuvio.Application.Details;

public sealed record CalendarRelease(LibraryEntry Entry, Episode Episode, DateOnly Day, bool Stale);
public sealed record CalendarResult(CalendarRelease[] Items, int Failed, int Unsaved);

public sealed partial class DetailService
{
    private sealed record Schedule(Episode[] Episodes, DateTimeOffset Fetched, DateTimeOffset Due, int Failures = 0);

    public async Task<CalendarResult> CalendarAsync(IEnumerable<LibraryEntry> entries, TimeZoneInfo zone,
        bool refresh, CancellationToken ct = default)
    {
        var now = Now;
        var releases = new List<CalendarRelease>();
        int failures = 0, unsaved = 0;
        var targets = entries.Where(e => e.File == null && e.Title.CatalogType() == "series" &&
            (e.InLibrary || e.Progress != null || e.HasNextUp)).DistinctBy(e => e.Title.ContentId).ToArray();
        var options = new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct };
        await Parallel.ForEachAsync(targets, options, async (entry, token) =>
        {
            var key = Key(entry.Title);
            var schedule = await ReadAsync<Schedule>(key, "calendar", token).ConfigureAwait(false);
            if (schedule != null && (schedule.Fetched > now || schedule.Episodes.Any(e => e == null))) schedule = null;
            var saved = true;
            if (refresh || schedule == null || schedule.Due <= now)
            {
                var result = await LoadAsync(entry.Title, key, refresh || schedule != null, token).ConfigureAwait(false);
                if (result.FetchedAt is { } fetched && !result.Offline)
                {
                    var episodes = result.Data.Episodes.Select(row => row.Video).ToArray();
                    var trimmed = CalendarPolicy.Window(episodes, now);
                    schedule = new(trimmed, fetched, CalendarPolicy.RefreshAt(trimmed, now,
                        episodes.Any(e => e.Released < now.AddDays(-62))));
                }
                else
                {
                    var previous = schedule ?? new Schedule(result.Data.Episodes.Select(row => row.Video).ToArray(),
                        result.FetchedAt ?? DateTimeOffset.MinValue, now);
                    int attempts = Math.Min(7, previous.Failures + 1);
                    schedule = previous with { Due = CalendarPolicy.RetryAt(attempts, now), Failures = attempts };
                }
                saved = await WriteAsync(key, "calendar", schedule, token).ConfigureAwait(false);
            }
            var rows = CalendarPolicy.Window(schedule.Episodes, now).Select(e => new CalendarRelease(entry, e,
                CalendarPolicy.Day(e.Released!.Value, zone), schedule.Fetched < now.AddDays(-60))).ToArray();
            lock (releases)
            {
                releases.AddRange(rows);
                if (schedule.Failures > 0) failures++;
                if (!saved) unsaved++;
            }
        }).ConfigureAwait(false);
        return new(releases.OrderBy(row => row.Episode.Released).ThenBy(row => row.Entry.Title.Name)
            .ThenBy(row => row.Episode.Season).ThenBy(row => row.Episode.Number).ToArray(), failures, unsaved);
    }
}
