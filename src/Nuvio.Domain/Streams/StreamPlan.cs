namespace Nuvio.Domain.Streams;

/// <summary>A deliberate choice is final. Automatic startup can try each distinct URL once.</summary>
public sealed class StreamPlan
{
    private readonly StreamOption[] options;
    private int index;
    private bool started;
    public StreamOption Current => options[index];

    private StreamPlan(StreamOption[] options)
    {
        if (options.Length == 0) throw new ArgumentException("Choose an available stream.");
        this.options = options;
    }

    public static StreamPlan Manual(StreamOption selected) => new([selected]);
    public static StreamPlan Automatic(IEnumerable<StreamOption> items) => new(Rank(items));
    public static StreamOption[] Rank(IEnumerable<StreamOption> items) => items
        .DistinctBy(item => item.Url, StringComparer.Ordinal).OrderByDescending(Quality).ToArray();

    private static int Quality(StreamOption item)
    {
        var text = item.Name + " " + item.Description;
        bool Has(string tag) => text.Contains(tag, StringComparison.OrdinalIgnoreCase);
        if (Has("CAMRip") || Has("HDCAM") || Has("TELESYNC")) return -1;
        if (Has("2160p") || Has("4K")) return 2160;
        if (Has("1080p")) return 1080;
        if (Has("720p")) return 720;
        return Has("480p") ? 480 : 0;
    }

    public void Started() => started = true;

    public bool AdvanceAfterFailure()
    {
        if (started || index + 1 >= options.Length) return false;
        index++;
        return true;
    }
}
