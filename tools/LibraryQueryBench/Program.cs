using System.Diagnostics;
using System.Globalization;
using System.Text;
using Nuvio.Application.Library;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Settings;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args is ["--continue"])
{
    Console.WriteLine("rows,output,median_us,min_us,max_us,median_bytes");
    foreach (var size in new[] { 1_000, 10_000 })
    {
        var entries = CreateEntries(size);
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry.Progress is { } progress)
                entries[i] = entry with { Progress = progress with { LastUpdatedEpochMs = entry.Title.AddedAt } };
        }
        IReadOnlyList<LibraryEntry> Query() => LibraryQuery.ContinueWatching(entries);
        // The fixture alternates completed, replaying, partially watched and untouched titles.
        var expected = entries.Where((_, i) => i % 4 is 1 or 2).OrderByDescending(e => e.Title.AddedAt);
        if (!Query().SequenceEqual(expected, ReferenceEqualityComparer.Instance))
            throw new InvalidOperationException("Continue Watching changed membership or order.");
        for (var warmup = 0; warmup < 5; warmup++) Measure(Query);
        var samples = Enumerable.Range(0, 15).Select(_ => Measure(Query)).ToArray();
        var times = samples.Select(s => s.Us).Order().ToArray();
        var bytes = samples.Select(s => s.Bytes).Order().ToArray();
        Console.WriteLine($"{size},{Query().Count},{times[7]:F2},{times[0]:F2},{times[^1]:F2},{bytes[7]}");
    }
    return;
}

if (args is ["--fixture"] or ["--orders"])
{
    // Emit only ASCII so that even a tab inside a title survives shell redirection.
    foreach (var size in new[] { 1_000, 10_000 })
    {
        var entries = CreateEntries(size);
        if (args[0] == "--fixture")
        {
            foreach (var entry in entries)
            {
                var title = entry.Title;
                var name = Convert.ToBase64String(Encoding.UTF8.GetBytes(title.Name));
                Console.WriteLine($"{size}\t{title.ContentId}\t{title.ContentType}\t{name}\t{title.AddedAt}\t{entry.WasWatched}");
            }
            continue;
        }
        foreach (var sort in Enum.GetValues<LibrarySort>())
        foreach (var filter in Enum.GetValues<LibraryFilter>())
        {
            var actual = LibraryQuery.Saved(entries, new(Sort: sort, Filter: filter));
            Console.WriteLine($"{size}\t{sort}\t{filter}\t{string.Join(',', actual.Select(e => e.Title.ContentId))}");
        }
    }
    return;
}
if (args.Length != 0) throw new ArgumentException("Use --fixture, --orders, --continue or no arguments for timings.");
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
            (LibrarySort.TitleDescending, LibraryFilter.All) or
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
    string[] words = ["North", "Harbour", "Σείριος", "İstanbul", "Isthmus", "Night", "Mañana",
        "City", "Alone", "Zebra", "Étoile", "L'été", "Память", "東京", "[lost]", "Journey", "The\u00a0Sea"];
    var random = new Random(12345);
    var entries = new List<LibraryEntry>(size);
    for (int i = 0; i < size; i++)
    {
        var id = $"tt{1_000_000 + (i * 3137 % size):D7}";
        var name = i % 47 == 0 ? " " : $"{prefixes[random.Next(prefixes.Length)]}{words[random.Next(words.Length)]} {random.Next(size / 50):D2}";
        var title = new LibraryTitle(id, i % 5 == 0 ? "series" : "movie", name)
            { AddedAt = 1_700_000_000_000 + 60_000L * random.Next(size / 3) };
        var session = new PlaybackSession(1, id, id, name) { IsCatalog = true };
        var progress = (i % 4) switch
        {
            0 => new PlaybackProgress(session, id, 180_000, 180_000, 1, true),
            1 => new PlaybackProgress(session, id, 30_000, 180_000, 1, false, Watched: new(1, 1)),
            2 => new PlaybackProgress(session, id, 30_000, 180_000, 1, false),
            _ => null
        };
        entries.Add(new LibraryEntry(title, null, progress));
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
    if (settings.Sort == LibrarySort.Default && entries.All(e => !e.InLibrary || e.Title.AddedAt == 0))
        return saved.ToArray();
    return saved.Order(Comparer<LibraryEntry>.Create((left, right) =>
    {
        if (settings.Sort is LibrarySort.TitleAscending or LibrarySort.TitleDescending)
        {
            var result = StringComparer.Ordinal.Compare(Key(left), Key(right));
            if (result != 0) return settings.Sort == LibrarySort.TitleAscending ? result : -result;
            return StringComparer.Ordinal.Compare(left.Title.ContentId, right.Title.ContentId);
        }
        var date = left.Title.AddedAt.CompareTo(right.Title.AddedAt);
        if (date != 0) return settings.Sort == LibrarySort.AddedAscending ? date : -date;
        var title = StringComparer.Ordinal.Compare(Name(left), Name(right));
        return title != 0 ? title : StringComparer.Ordinal.Compare(left.Title.ContentId, right.Title.ContentId);
    })).ToArray();

    static string Name(LibraryEntry e) =>
        (string.IsNullOrWhiteSpace(e.Title.Name) ? e.Title.ContentId : e.Title.Name)
            .ToLowerInvariant().Replace("İ", "i\u0307", StringComparison.Ordinal);
    static string Key(LibraryEntry e)
    {
        const string whitespace = " \t\r\n\f\v";
        var name = Name(e);
        var title = name.AsSpan().Trim();
        var length = title.IndexOfAny(whitespace);
        if (length is >= 1 and <= 3 && title[..length] is "the" or "an" or "a")
            title = title[length..].TrimStart(whitespace);
        return title.Length == name.Length ? name : title.ToString();
    }
}
