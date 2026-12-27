using Nuvio.Domain.Playback;

namespace Nuvio.Domain.Settings;

/// <summary>A restore is an explicit edit too. Unrelated changes from another device must survive a refresh.</summary>
public sealed record NextUpVisibility(IReadOnlyList<NextUpKey> Hidden, IReadOnlyList<NextUpKey> Pending)
{
    public static NextUpVisibility Empty { get; } = new([], []);

    public static bool Valid(IReadOnlyList<NextUpKey>? keys) => keys is { Count: <= 300 } &&
        keys.All(k => k.IsValid()) && keys.Distinct().Count() == keys.Count;

    public NextUpVisibility Edit(NextUpKey key, bool hide, bool sync)
    {
        if (!key.IsValid()) throw new ArgumentException("Invalid episode identity.", nameof(key));
        if (Hidden.Contains(key) == hide) return this;
        var hidden = hide ? Hidden.Append(key) : Hidden.Where(k => k != key);
        return new(hidden.ToArray(), sync ? Pending.Append(key).Distinct().ToArray() : []);
    }

    public IReadOnlyList<NextUpKey> Merge(IReadOnlyList<NextUpKey> remote)
    {
        if (Pending.Count == 0) return remote;
        var merged = remote.ToHashSet();
        var hidden = Hidden.ToHashSet();
        foreach (var key in Pending)
        {
            if (hidden.Contains(key)) merged.Add(key);
            else merged.Remove(key);
        }
        return merged.ToArray();
    }

    public NextUpVisibility RestoreSeries(IReadOnlyList<string> seriesIds, bool sync)
    {
        if (Hidden.Count == 0 || seriesIds.Count == 0) return this;
        var series = seriesIds.ToHashSet(StringComparer.Ordinal);
        var restored = Hidden.Where(k => series.Contains(k.ContentId)).ToArray();
        if (restored.Length == 0) return this;
        return new(Hidden.Except(restored).ToArray(), sync ? Pending.Union(restored).ToArray() : []);
    }

    public NextUpVisibility Acknowledge(NextUpVisibility sent, IReadOnlyList<NextUpKey> accepted)
    {
        if (Pending.Count == 0 && Hidden.SequenceEqual(accepted)) return this;
        var sentKeys = sent.Pending.ToHashSet();
        var sentHidden = sent.Hidden.ToHashSet();
        var currentHidden = Hidden.ToHashSet();
        var remaining = Pending.Where(k => !sentKeys.Contains(k) || sentHidden.Contains(k) != currentHidden.Contains(k));
        var current = this with { Pending = remaining.ToArray() };
        return current with { Hidden = current.Merge(accepted) };
    }
}
