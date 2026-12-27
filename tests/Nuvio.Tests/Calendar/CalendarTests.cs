using Nuvio.Application.Library;
using Nuvio.Domain.Calendar;
using Nuvio.Domain.Streams;
using Nuvio.Tests.Details;

namespace Nuvio.Tests.Calendar;

public sealed class CalendarTests
{
    [Fact]
    public void DatedWindowKeepsRecentPastReservesUpcomingAndIgnoresDuplicatePositions()
    {
        var now = DateTimeOffset.UnixEpoch;
        var episodes = Enumerable.Range(0, 180).Select(n => new Episode(n.ToString(), 1, n, "Title")
            { Released = now.AddDays(n - 90) }).ToArray();
        var rows = CalendarPolicy.Window([.. episodes, .. episodes, new("undated", 1, 999, "Unknown")], now);
        Assert.Equal(60, rows.Length);
        Assert.Equal(30, rows.Count(e => e.Released > now));
        Assert.Equal(61, rows[0].Number);
        Assert.Equal(120, rows[^1].Number);
        Assert.Equal(now.AddHours(27), CalendarPolicy.RefreshAt(rows, now, true));
        Assert.Equal(28, Assert.Single(CalendarPolicy.Window([episodes[27], episodes[28]], now)).Number);
        Assert.Equal(now.AddDays(2), CalendarPolicy.RefreshAt([episodes[90]], now, false));
        Assert.Equal(now.AddDays(7), CalendarPolicy.RefreshAt([episodes[120]], now, false));
        Assert.Equal(now.AddDays(14), CalendarPolicy.RefreshAt([], now, false));
        Assert.Equal(now.AddDays(30), CalendarPolicy.RefreshAt([], now, true));
        Assert.Equal(now.AddMinutes(30), CalendarPolicy.RetryAt(1, now));
        Assert.Equal(now.AddDays(1), CalendarPolicy.RetryAt(12, now));
    }

    [Fact]
    public void CalendarDayUsesReleaseInstantAndLocalMonthAcrossMidnightAndDst()
    {
        var pacific = TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time");
        var time = new DateTimeOffset(2026, 11, 1, 6, 45, 0, TimeSpan.Zero);
        Assert.Equal(new DateOnly(2026, 10, 31), CalendarPolicy.Day(time, pacific));
        Assert.Equal(new DateOnly(2026, 11, 1), CalendarPolicy.Day(time, TimeZoneInfo.Utc));
        Assert.Equal(new DateOnly(2026, 11, 1), CalendarPolicy.Day(time.AddMinutes(15), pacific));
        Assert.Equal(new DateOnly(2026, 11, 1), CalendarPolicy.Day(time.AddHours(2), pacific));
        Assert.Equal(new DateOnly(2026, 11, 1), CalendarPolicy.Day(time.AddHours(3), pacific));
    }

    [Fact]
    public async Task CacheRecoveryPreservesDatesWithBackoffUntilManualRefresh()
    {
        using var f = new MetadataFixture();
        await f.ConnectAsync();
        var target = new LibraryEntry(f.Title, null, null);
        var zone = TimeZoneInfo.Utc;
        var first = await f.Service().CalendarAsync([target, target,
            new(f.Title with { ContentId = "ignored" }, null, null) { InLibrary = false },
            new(f.Title with { ContentType = "movie" }, null, null)], zone, false);
        Assert.Equal(2, first.Items.Length);
        Assert.Equal(2, f.Requests.Count);
        Assert.Equal(new DateOnly(2026, 11, 1), first.Items[0].Day);
        var saved = f.Payload;
        f.Payload = null;
        f.Now = f.Now.AddDays(1);
        var offline = await f.Service().CalendarAsync([target], TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time"), false);
        Assert.Equal(new DateOnly(2026, 10, 31), offline.Items[0].Day);
        Assert.Equal(2, f.Requests.Count);
        f.Now = f.Now.AddDays(4);
        var failed = await f.Service().CalendarAsync([target], zone, false);
        Assert.Equal(1, failed.Failed);
        Assert.Equal(2, failed.Items.Length);
        f.Now = f.Now.AddMinutes(29);
        Assert.Equal(1, (await f.Service().CalendarAsync([target], zone, false)).Failed);
        Assert.Equal(3, f.Requests.Count);
        f.Payload = saved!.Replace("2026-11-05", "2026-11-18");
        var recovered = await f.Service().CalendarAsync([target], zone, true);
        Assert.Equal(0, recovered.Failed);
        Assert.Equal(18, recovered.Items.Last().Day.Day);
        Assert.Equal(4, f.Requests.Count);
    }
}
