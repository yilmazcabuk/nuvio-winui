namespace Nuvio.Application.Player.Controls;

public enum PlaybackDelayKind { None, Opening, Buffering, Seeking }

/// <summary>Tracks a single source using monotonic time, independently of the UI refresh rate.</summary>
public sealed class PlaybackWait
{
    private long? since;
    private PlaybackDelayKind previousReason;
    private long? stationary;
    private long lastSample;
    private TimeSpan? position;
    private long? bufferingSince;
    private long completedMs;
    public PlaybackDelayKind Kind { get; private set; }
    public bool OfferRecovery { get; private set; }
    public int Interruptions { get; private set; }
    public long BufferingMs(long now) => completedMs + Math.Max(0, now - (bufferingSince ?? now));

    public void Update(PlaybackSnapshot state, long now, bool waitingForRoom = false)
    {
        bool moving = position != state.Position;
        position = state.Position;
        bool stopped = waitingForRoom || state.IsEnded || state.Error != null;
        // A suspended window or a sleeping PC is not evidence of a decoder stall.
        bool gap = now < lastSample || now - lastSample > 1000;
        lastSample = now;
        if (stopped || moving || gap || state.IsPaused || state.IsSeeking || !state.IsReady) stationary = null;
        else stationary ??= now;

        // A connection can stop returning bytes without the decoder raising a buffering event.
        bool frozen = stationary.HasValue && now - stationary >= 3000;
        var reason = stopped ? PlaybackDelayKind.None :
            !state.IsReady ? PlaybackDelayKind.Opening :
            state.IsSeeking ? PlaybackDelayKind.Seeking :
            !state.IsPaused && (state.IsBuffering || frozen) ? PlaybackDelayKind.Buffering :
            PlaybackDelayKind.None;

        if (reason != previousReason)
        {
            since = reason == PlaybackDelayKind.None ? null : frozen ? stationary : now;
            previousReason = reason;
        }
        var elapsed = now - since.GetValueOrDefault(now);
        Kind = reason == PlaybackDelayKind.Opening || elapsed >= 450 ? reason : PlaybackDelayKind.None;
        OfferRecovery = Kind != PlaybackDelayKind.None && elapsed >= 10000;
        if (Kind == PlaybackDelayKind.Buffering)
        {
            if (bufferingSince == null)
            {
                Interruptions++;
                bufferingSince = since;
            }
        }
        else if (bufferingSince.HasValue)
        {
            completedMs = BufferingMs(now);
            bufferingSince = null;
        }
    }
}
