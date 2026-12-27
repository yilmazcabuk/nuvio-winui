using System.Diagnostics;
using System.Globalization;
using Nuvio.Application.Library;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Settings;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Console.WriteLine($"Runtime {Environment.Version}, {Environment.OSVersion}, {IntPtr.Size * 8}-bit");
Console.WriteLine("rows,sort,filter,output,variant,median_us,min_us,max_us,median_bytes,min_bytes,max_bytes");
foreach (var size in new[] { 1_000, 10_000 })
{
    var entries = CreateEntries(size);
    foreach (var sort in Enum.GetValues<LibrarySort>())
    foreach (var filter in Enum.GetValues<LibraryFilter>())
    {
        var settings = new ProfileSettings(Sort: sort, Filter: filter);
        var compare = CompareAtSortTime(entries, settings);
        var actual = LibraryQuery.Saved(entries, settings);
        if (!actual.SequenceEqual(compare, ReferenceEqualityComparer.Instance))
            throw new InvalidOperationException($"Ordering mismatch for {size}, {sort}, {filter}.");

        if ((sort, filter) is not (
            (LibrarySort.Default, LibraryFilter.Watched) or
            (LibrarySort.TitleAscending, LibraryFilter.All) or
            (LibrarySort.TitleDescending, LibraryFilter.Watched) or
            (LibrarySort.AddedDescending, LibraryFilter.All) or
            (LibrarySort.AddedAscending, LibraryFilter.Unwatched))) continue;

        Func<IReadOnlyList<LibraryEntry>>[] calls =
            [() => CompareAtSortTime(entries, settings), () => LibraryQuery.Saved(entries, settings)];
        var samples = new[] { new List<(double Us, long Bytes)>(), new List<(double Us, long Bytes)>() };
        foreach (var call in calls) Measure(call);
        for (int round = 0; round < 9; round++)
        for (int index = 0; index < calls.Length; index++)
        {
            var variant = (round + index) % 2;
            samples[variant].Add(Measure(calls[variant]));
        }
        for (int i = 0; i < samples.Length; i++)
        {
            var times = samples[i].Select(s => s.Us).Order().ToArray();
            var bytes = samples[i].Select(s => s.Bytes).Order().ToArray();
            var name = i == 0 ? "compare" : "saved";
            Console.WriteLine($"{size},{sort},{filter},{actual.Count},{name}," +
                $"{times[4]:F2},{times[0]:F2},{times[^1]:F2},{bytes[4]},{bytes[0]},{bytes[^1]}");
        }
    }
}

static (double Us, long Bytes) Measure(Func<IReadOnlyList<LibraryEntry>> query)
{
    var bytes = GC.GetAllocatedBytesForCurrentThread();
    var start = Stopwatch.GetTimestamp();
    int calls = 0;
    TimeSpan elapsed;
    do
    {
        GC.KeepAlive(query());
        calls++;
        elapsed = Stopwatch.GetElapsedTime(start);
    } while (elapsed.TotalMilliseconds < 20);
    return (elapsed.TotalMicroseconds / calls, (GC.GetAllocatedBytesForCurrentThread() - bytes) / calls);
}

static List<LibraryEntry> CreateEntries(int size)
{
    string[] prefixes = ["The ", "An  ", "a ", " THE\t", "", "", "", ""];
    var random = new Random(12345);
    var entries = new List<LibraryEntry>(size);
    for (int i = 0; i < size; i++)
    {
        var id = $"local:{i:D5}";
        var name = i % 47 == 0 ? " " : $"{prefixes[random.Next(prefixes.Length)]}Chapter {random.Next(size / 4):D4}";
        var title = new LibraryTitle(id, "movie", name) { AddedAt = random.Next(30) };
        var session = new PlaybackSession(1, id, id, name) { IsCatalog = true };
        var progress = (i % 4) switch
        {
            0 => new PlaybackProgress(session, id, 180_000, 180_000, 1, true),
            1 => new PlaybackProgress(session, id, 30_000, 180_000, 1, false, Watched: new(1, 1)),
            2 => new PlaybackProgress(session, id, 30_000, 180_000, 1, false),
            _ => null
        };
        entries.Add(new LibraryEntry(title, null, progress) { InLibrary = i % 10 != 0 });
    }
    return entries;
}

// Keep the same stable LINQ sort and filters. Derive the keys again on each comparison.
static IReadOnlyList<LibraryEntry> CompareAtSortTime(IReadOnlyList<LibraryEntry> entries, ProfileSettings settings)
{
    var saved = entries.Where(entry => entry.InLibrary && settings.Filter switch
    {
        LibraryFilter.Watched => entry.WasWatched,
        LibraryFilter.Unwatched => !entry.WasWatched,
        _ => true
    });
    if (settings.Sort == LibrarySort.Default) return saved.ToArray();
    return saved.Order(Comparer<LibraryEntry>.Create((left, right) =>
    {
        if (settings.Sort is LibrarySort.TitleAscending or LibrarySort.TitleDescending)
        {
            var result = StringComparer.OrdinalIgnoreCase.Compare(Key(left), Key(right));
            return settings.Sort == LibrarySort.TitleAscending ? result : -result;
        }
        var date = left.Title.AddedAt.CompareTo(right.Title.AddedAt);
        if (date != 0) return settings.Sort == LibrarySort.AddedAscending ? date : -date;
        var title = StringComparer.OrdinalIgnoreCase.Compare(Name(left), Name(right));
        return title != 0 ? title : StringComparer.Ordinal.Compare(left.Title.ContentId, right.Title.ContentId);
    })).ToArray();

    static string Name(LibraryEntry e) => string.IsNullOrWhiteSpace(e.Title.Name) ? e.Title.ContentId : e.Title.Name;
    static string Key(LibraryEntry e)
    {
        var title = Name(e).Trim();
        var length = 0;
        while (length < title.Length && !char.IsWhiteSpace(title[length])) length++;
        if (length == title.Length || length > 3) return title;
        var prefix = title.AsSpan(0, length);
        return prefix.Equals("the", StringComparison.OrdinalIgnoreCase) ||
               prefix.Equals("an", StringComparison.OrdinalIgnoreCase) ||
               prefix.Equals("a", StringComparison.OrdinalIgnoreCase)
            ? title.AsSpan(length).TrimStart().ToString() : title;
    }
}
