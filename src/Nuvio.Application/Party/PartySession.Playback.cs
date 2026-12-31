using Nuvio.Domain.Party;

namespace Nuvio.Application.Party;

public sealed partial class PartySession
{
    private long lastAdjustment;
    private bool nudging;
    private double speed = 1;
    private double personalRate = 1;
    private long? pendingRevision;
    private long? previousSeek;
    private long retrySeekAt;
    public bool Synchronizing => Connected && (pendingRevision != null || nudging);

    private void ResetPlayerTracking()
    {
        pendingRevision = null;
        nudging = false;
        lastAdjustment = 0;
        personalRate = speed = (player as IPartyRatePlayer)?.Rate ?? 1;
    }

    private void RestorePlayerRate()
    {
        pendingRevision = null;
        SetRate(personalRate);
    }

    public Task AdvanceEpisodeAsync(PartyMedia media) => RunAsync(async ct =>
    {
        var id = RequireHost();
        var room = Snapshot!.Party!;
        if (!media.IsLaterEpisodeOf(room.Media)) throw new PartyException("Choose a later episode of this series.");
        var state = new PartyPlayback((room.Playback?.Seq ?? 0) + 1, true, 0, RoomTime,
            Snapshot.MemberId, media.Key, Waiting: true);
        await ChangeAsync(new(RoomAction.AdvanceEpisode, identity, id, Media: media, Playback: state), ct);
    });

    public Task SetWaitingAsync(bool waiting) => UpdatePlaybackAsync(waiting, null, waiting);

    public Task PlaybackAsync(bool? paused = null, long? position = null) => UpdatePlaybackAsync(paused, position, null);

    private Task UpdatePlaybackAsync(bool? paused, long? position, bool? waiting)
    {
        var key = Snapshot?.Party?.Media.Key;
        return RunAsync(async ct =>
        {
            if (waiting.HasValue) RequireHost();
            if (!CanControl || Snapshot?.Party is not { } room)
                throw new PartyException("The host has restricted the controls.");
            // A seek queued before an episode change must never be applied to the new video.
            if (room.Media.Key != key) throw new PartyException("The room has changed episodes.");
            var current = room.Playback;
            var time = RoomTime;
            var target = position ?? current?.Position(time) ?? 0;
            bool hold = waiting ?? (current?.Waiting == true && paused != false);
            var state = new PartyPlayback((current?.Seq ?? 0) + 1, hold || (paused ?? current?.Paused ?? true),
                Math.Clamp(target, 0, 31536000000), time, Snapshot.MemberId, room.Media.Key, current?.Rate ?? 1, hold);
            await ChangeAsync(new(RoomAction.ChangePlayback, identity, room.Id, Playback: state), ct);
        });
    }

    /// <summary>Runs on the player thread. Remote corrections never publish another local command.</summary>
    public void Follow(bool force = false)
    {
        if (player == null) return;
        if (!Connected || Snapshot?.Party?.Playback is not { } active) return;
        var local = player.Snapshot;
        if (!local.IsReady || local.Error != null || !force && Now - lastAdjustment < 250) return;
        var duration = (long)local.Duration.TotalMilliseconds;
        var target = active.Position(RoomTime, duration);
        if (local.IsEnded && duration > 0 && target >= duration - 500) return;
        var correction = active.Correction((long)local.Position.TotalMilliseconds, RoomTime, duration, nudging);
        // A decoder can spend several ticks fetching a remote keyframe. Do not restart it
        // until completion, a new room command, or the recovery deadline.
        if (pendingRevision != active.Seq || previousSeek != local.LastSeek?.Sequence ||
            Now >= retrySeekAt || correction.Seek == null && !local.IsBuffering)
            pendingRevision = null;
        if (local.CanSeek && correction.Seek is long seek && pendingRevision == null)
        {
            pendingRevision = active.Seq;
            previousSeek = local.LastSeek?.Sequence;
            retrySeekAt = Now + 5000;
            player.Seek(TimeSpan.FromMilliseconds(seek));
        }
        bool pause = active.Paused || active.Waiting;
        if (pause != local.IsPaused) player.SetPaused(pause);
        SetRate(local.IsBuffering || pendingRevision != null ? active.Rate : correction.Rate);
        nudging = speed != active.Rate;
        lastAdjustment = Now;
    }

    private void SetRate(double rate)
    {
        if (speed != rate && player is IPartyRatePlayer adjustable) adjustable.SetRate(rate);
        speed = rate;
        nudging = false;
    }
}
