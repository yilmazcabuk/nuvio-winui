namespace Nuvio.Domain.Party;

public readonly record struct PartyCorrection(long? Seek, double Rate);

/// <summary>PartySync compatibility. Times are milliseconds in the room server's clock.</summary>
public sealed record PartyPlayback(long Seq, bool Paused, long PositionMs, long At,
    Guid? MemberId = null, string? MediaKey = null, double Rate = 1, bool Waiting = false)
{
    public bool ValidFor(string key) =>
        (MediaKey == null || MediaKey == key) && Rate is >= 0.25 and <= 4 && At is > 0 and < 253402300800000 &&
        Seq is >= 0 and < long.MaxValue && PositionMs is >= 0 and <= 31536000000;

    public bool IsNewerThan(PartyPlayback? previous) =>
        previous == null || Seq > previous.Seq || Seq == previous.Seq &&
        string.CompareOrdinal(MemberId?.ToString(), previous.MemberId?.ToString()) > 0;

    public long Position(long now, long duration = 0)
    {
        var elapsed = Paused || Waiting ? 0 : Math.Max(0, now - At);
        return Math.Clamp(PositionMs + (long)(elapsed * Rate), 0, duration > 0 ? duration : 31536000000);
    }

    public PartyCorrection Correction(long local, long now, long duration, bool nudging)
    {
        long target = Position(now, duration);
        long drift = local - target;
        if (Math.Abs(drift) > (Paused || Waiting ? 500 : 1500)) return new(target, Rate);
        if (!Paused && !Waiting && Math.Abs(drift) > (nudging ? 80 : 250))
            return new(null, Rate * (drift > 0 ? .95 : 1.05));
        return new(null, Rate);
    }
}
