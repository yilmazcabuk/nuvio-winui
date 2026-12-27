namespace Nuvio.Domain.Usenet;

public sealed record NewsServer(string Host, int Port, bool Tls, string User = "", string Password = "")
{
    public override string ToString() => "News server";
}

public sealed record UsenetRelease(string Name, string Url, long Bytes = 0, bool Available = false, bool Failed = false)
{
    public override string ToString() => Name;
}

public sealed record UsenetSource(NewsServer Server, UsenetRelease[] Releases, int Selected = 0,
    bool AllowFallback = false)
{
    public override string ToString() => "Usenet";

    public static UsenetRelease[] Rank(IEnumerable<UsenetRelease> releases) => releases
        .OrderBy(item => item.Failed ? 2 : item.Available ? 0 : 1)
        .ThenByDescending(item => Resolution(item.Name))
        .ThenBy(item => item.Bytes == 0 ? long.MaxValue : item.Bytes)
        .DistinctBy(item => item.Url, StringComparer.Ordinal).ToArray();

    private static int Resolution(string title)
    {
        foreach (var size in new[] { 2160, 1440, 1080, 720, 576, 480, 360 })
            if (title.Contains($"{size}p", StringComparison.OrdinalIgnoreCase)) return size;
        return 0;
    }

    // The user's chosen item always goes first. Never retry a failed release or wrap around.
    public IEnumerable<UsenetRelease> Attempts()
    {
        if (Selected < 0 || Selected >= Releases.Length) yield break;
        var first = Releases[Selected];
        yield return first;
        if (!AllowFallback) yield break;
        foreach (var item in Releases.Skip(Selected + 1)
            .Where(candidate => !candidate.Failed && candidate.Url != first.Url)
            .DistinctBy(candidate => candidate.Url, StringComparer.Ordinal).Take(5))
            yield return item;
    }
}
