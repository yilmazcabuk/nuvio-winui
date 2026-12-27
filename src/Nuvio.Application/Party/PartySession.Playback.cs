using Nuvio.Domain.Party;

namespace Nuvio.Application.Party;

public sealed partial class PartySession
{
    private long lastAdjustment;

    public Task PlaybackAsync(bool? paused = null, long? position = null) => RunAsync(async ct =>
    {
        if (!CanControl || Snapshot?.Party is not { } room)
            throw new PartyException("The host has restricted the controls.");
        var current = room.Playback;
        var time = RoomTime;
        var target = position ?? current?.Position(time) ?? 0;
        var state = new PartyPlayback((current?.Seq ?? 0) + 1, Snapshot.MemberId, paused ?? current?.Paused ?? true,
            Math.Clamp(target, 0, 31536000000), time, room.Media.Key, current?.Rate ?? 1);
        await ChangeAsync(new(RoomAction.ChangePlayback, identity, room.Id, Playback: state), ct);
        Follow(force: true);
    });

    /// <summary>Runs on the player thread. Remote corrections never publish another local command.</summary>
    public void Follow(bool force = false)
    {
        if (player == null) return;
        if (!Connected || Snapshot?.Party?.Playback is not { } active)
        {
            SetRate(1);
            return;
        }
        var local = player.Snapshot;
        if (!local.IsReady || local.Error != null || !force && Now - lastAdjustment < 250) return;
        var duration = (long)local.Duration.TotalMilliseconds;
        var target = active.Position(RoomTime, duration);
        if (local.IsEnded && duration > 0 && target >= duration - 500) return;
        var correction = active.Correction((long)local.Position.TotalMilliseconds, RoomTime, duration, nudging);
        if (correction.Seek is long seek) player.Seek(TimeSpan.FromMilliseconds(seek));
        bool pause = active.Paused || active.Waiting;
        if (pause != local.IsPaused) player.SetPaused(pause);
        SetRate(correction.Rate);
        nudging = correction.Rate != active.Rate;
        lastAdjustment = Now;
    }

    private void SetRate(double rate)
    {
        if (speed != rate && player is IPartyRatePlayer adjustable) adjustable.SetRate(rate);
        speed = rate;
        nudging = false;
    }
}
