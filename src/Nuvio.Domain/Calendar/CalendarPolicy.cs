using Nuvio.Domain.Streams;

namespace Nuvio.Domain.Calendar;

public static class CalendarPolicy
{
    public static DateOnly Day(DateTimeOffset release, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(release, zone).DateTime);

    public static Episode[] Window(IEnumerable<Episode> episodes, DateTimeOffset now)
    {
        var cutoff = now.AddDays(-62);
        var dated = episodes.Where(e => e.Released >= cutoff)
            .OrderBy(e => e.Released).DistinctBy(e => (e.Season, e.Number)).ToArray();
        int aired = dated.TakeWhile(e => e.Released <= now).Count();
        int upcoming = Math.Min(dated.Length - aired, Math.Max(30, 60 - aired));
        int past = Math.Min(aired, 60 - upcoming);
        return dated[(aired - past)..(aired + upcoming)];
    }

    public static DateTimeOffset RefreshAt(Episode[] episodes, DateTimeOffset now, bool hasOlder)
    {
        if (episodes.Where(e => e.Released > now).Min(e => e.Released) is { } next)
            return next >= now.AddDays(7).AddHours(-3) ? now.AddDays(7) : next.AddHours(3);
        if (episodes.Max(e => e.Released) is { } latest) return now.AddDays(latest >= now.AddDays(-14) ? 2 : 7);
        return now.AddDays(hasOlder ? 30 : 14);
    }

    public static DateTimeOffset RetryAt(int attempts, DateTimeOffset now) =>
        now.AddMinutes(Math.Min(30 << Math.Clamp(attempts - 1, 0, 6), 1440));
}
