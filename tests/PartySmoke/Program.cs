using Nuvio.Application.Accounts;
using Nuvio.Application.Party;
using Nuvio.Domain.Party;
using Nuvio.Domain.Playback;
using Nuvio.Infrastructure.Accounts;

if (args is not ["--run-disposable", _] and not ["--run-disposable", _, "--wsl-docker"])
{
    Console.Error.WriteLine("Usage: --run-disposable <path-to-nuvio-api> [--wsl-docker]");
    return 2;
}

var phase = "provisioning";
try
{
    await using var fixture = new DisposableApi(args.Length == 3);
    await fixture.StartAsync(args[1]);
    Check(await fixture.SqlAsync("SELECT count(*) FROM users;") == "0", "Expected a new database.");

    phase = "separate sign-ins";
    var exit = new InterruptHeartbeat(fixture.NewHandler());
    using var left = new HttpClient(exit);
    var outage = new InterruptHeartbeat(fixture.NewHandler());
    using var right = new HttpClient(outage);
    using var third = new HttpClient(fixture.NewHandler());
    var sessions = new List<(AccountService Service, IAccountSession Account)>();
    async Task<PartyService> LoginAsync(HttpClient client, SyntheticAudio audio)
    {
        var service = new AccountService(new NativeAccountGateway(client));
        var user = await service.LoginAsync(fixture.Address, $"party-{Guid.NewGuid():N}@example.invalid",
            Guid.NewGuid().ToString("N") + "pQ3!", signUp: true);
        sessions.Add((service, user));
        var profile = (await service.ProfilesAsync(user)).Single(p => p.ProfileIndex == 1);
        var unlocked = await service.UnlockAsync(user, profile, null);
        return unlocked.CreateParty(TimeProvider.System, () => audio) ?? throw new CheckFailed("No party support.");
    }

    var movie = new PlaybackSession(1, "tt1234567", "video", "Synthetic title") { IsCatalog = true };
    var local = new SyntheticPlayer();
    var follower = new SyntheticPlayer();
    var source = new SyntheticAudio();
    var sink = new SyntheticAudio();
    var hostProfile = await LoginAsync(left, source);
    var guestProfile = await LoginAsync(right, sink);
    await using var host = hostProfile.Open(movie, local);
    await using var guest = guestProfile.Open(movie, follower);
    await using var companion = (await LoginAsync(third, new SyntheticAudio())).Open();
    Check(await fixture.SqlAsync("SELECT count(*) FROM users;") == "3", "Sign-ins did not use the fixture.");

    phase = "read-only invitation preview";
    await host.CreateAsync();
    var code = host.Snapshot!.Party!.Code;
    var preview = await guest.PreviewAsync(code);
    Check(guest.Snapshot == null && preview.Code == code && preview.Media?.Key == host.Snapshot.Party.Media.Key &&
        preview.Members == 1 && preview.Participants is [var owner] && owner == preview.Host &&
        owner.Id == host.Snapshot.MemberId && owner.AvatarUrl == null && owner.AvatarColor is { Length: 7 },
        "Unexpected host preview.");
    Check(await fixture.SqlAsync("SELECT count(*) FROM watch_party_members;") == "1", "Preview joined the room.");
    await guest.JoinAsync(preview);
    var roster = await companion.PreviewAsync(code);
    Check(companion.Snapshot == null && roster.Members == 2 && roster.Participants is { Length: 2 } people &&
        people.Any(m => m.Id == guest.Snapshot!.MemberId) && people.All(m => m.AvatarUrl == null &&
        m.AvatarColor is { Length: 7 } && !string.IsNullOrWhiteSpace(m.DisplayName)), "Unexpected roster preview.");
    Check(await fixture.SqlAsync("SELECT count(*) FROM watch_party_members;") == "2", "Unexpected reserved seat.");
    await companion.JoinAsync(roster);
    Console.WriteLine("PASS read-only preview, public roster, independent player and companion joins");

    phase = "room and playback";
    await host.RefreshAsync();
    Check(host.Snapshot.Members.Length == 3 && host.Snapshot.IsHost, "Unexpected room seats.");
    await host.PlaybackAsync(false, 65_000);
    await guest.RefreshAsync();
    guest.Follow(force: true);
    Check(follower.Snapshot.Position.TotalMilliseconds is >= 65_000 and < 70_000 && !follower.Snapshot.IsPaused,
        "The guest did not follow the host's seek.");

    phase = "competing playback writes";
    var revision = host.Snapshot.Party!.Playback!.Seq;
    await Task.WhenAll(host.PlaybackAsync(true, 30_000), guest.PlaybackAsync(true, 90_000));
    await Task.WhenAll(host.RefreshAsync(), guest.RefreshAsync(), companion.RefreshAsync());
    Check(host.Snapshot.Party.Playback!.Seq == revision + 2 &&
        host.Snapshot.Party.Playback == guest.Snapshot!.Party!.Playback &&
        host.Snapshot.Party.Playback == companion.Snapshot!.Party!.Playback &&
        local.Snapshot.Position == follower.Snapshot.Position, "Clients disagreed after concurrent writes.");
    Console.WriteLine("PASS concurrent playback writes converge on one revision");

    phase = "live playback, chat and presence";
    var seat = guest.Snapshot!.MemberId!.Value;
    await UntilAsync(() => host.Readiness(seat) == PartyReadiness.Paused &&
        guest.Readiness(companion.Snapshot!.MemberId!.Value) == PartyReadiness.Companion, host, guest, companion);
    follower.Buffer(true);
    await UntilAsync(() => host.Readiness(seat) == PartyReadiness.Buffering, host, guest);
    follower.Buffer(false);
    await UntilAsync(() => host.Readiness(seat) == PartyReadiness.Paused, host, guest);
    await host.PlaybackAsync(true, 55_000);
    await UntilAsync(() => follower.Snapshot.Position.TotalSeconds == 55 &&
        companion.Snapshot!.Party!.Playback!.PositionMs == 55_000, guest, companion);
    var replacement = new SyntheticPlayer();
    guest.SuspendPlayer();
    await UntilAsync(() => host.Readiness(seat) == PartyReadiness.Buffering, host, guest);
    Check(guest.TryResumePlayer(movie, replacement) && replacement.Snapshot.Position.TotalSeconds == 55 &&
        guest.Snapshot.MemberId == seat, "Stream replacement lost playback or membership.");
    phase = "chat recovery";
    await guest.SendAsync("Synthetic guest");
    await host.SendAsync("Synthetic host");
    await UntilAsync(() => guest.Chat.Length == 2 && host.Chat.Length == 2 && companion.Chat.Length == 2,
        host, guest, companion);
    Console.WriteLine("PASS WebSocket playback, readiness, stream replacement and chat without polling");
    await host.RefreshAsync();
    await guest.RefreshAsync();
    await companion.RefreshAsync();
    Check(guest.Chat.Length == 2 && host.Chat.Length == 2 && companion.Chat.Length == 2, "Missing messages.");
    Check(guest.Chat[0].Mine && !guest.Chat[1].Mine, "Unexpected sender.");
    outage.DropNext = true;
    await ExpectFailureAsync(guest.RefreshAsync);
    Check(!guest.Connected && !guest.CanControl, "Controls remained active during the outage.");
    await host.PlaybackAsync(true, 77_000);
    await guest.RefreshAsync();
    Check(guest.Connected && seat == guest.Snapshot.MemberId && guest.Chat.Length == 2 &&
        replacement.Snapshot.Position.TotalSeconds == 77, "Missed a change during the outage.");
    await UntilAsync(() => guest.RealtimeConnected && guest.Readiness(host.Snapshot.MemberId!.Value) == PartyReadiness.Paused, host, guest);
    await host.PlaybackAsync(true, 83_000);
    await UntilAsync(() => replacement.Snapshot.Position.TotalSeconds == 83, guest);
    Console.WriteLine("PASS three accounts, seek correction, chat, heartbeat outage, seat recovery");

    phase = "voice relay";
    await host.JoinVoiceAsync();
    await guest.JoinVoiceAsync();
    Check(host.Voice!.Muted && guest.Voice!.Muted && !source.Opened && !sink.Opened, "Microphone opened on join.");
    await host.Voice.SetStateAsync(false, false);
    await sink.FirstPacket.Task.WaitAsync(TimeSpan.FromSeconds(4));
    Check(source.Opened && !sink.Opened && sink.Sender == host.Snapshot.MemberId, "Unexpected audio source.");
    phase = "speaking and silence on both peers";
    bool BothSeeHost(bool speaking, bool muted = false, bool deafened = false)
    {
        bool Matches(VoiceMember member) => member.MemberId == host.Snapshot.MemberId &&
            member.Speaking == speaking && member.Muted == muted && member.Deafened == deafened;
        return host.Voice!.Members.Any(Matches) && guest.Voice!.Members.Any(Matches);
    }
    await UntilAsync(() => BothSeeHost(true));
    source.Quiet = true;
    await UntilAsync(() => BothSeeHost(false));
    source.Quiet = false;
    await UntilAsync(() => BothSeeHost(true));
    await host.Voice.SetStateAsync(true, true);
    await UntilAsync(() => BothSeeHost(false, muted: true, deafened: true));
    await host.Voice.SetStateAsync(false, false);
    await UntilAsync(() => BothSeeHost(true));
    Console.WriteLine("PASS sender and listener speaking indications, silence, deafen and resume");

    phase = "voice relay during chat outage";
    outage.FailChat = true;
    await guest.RefreshAsync();
    Check(guest.ChatUnavailable && guest.CanControl && guest.Voice!.Connected, "Chat outage disrupted playback or voice.");
    await guest.Voice!.SetStateAsync(true, true);
    await Task.Delay(130);
    int quiet = sink.Played;
    await Task.Delay(160);
    Check(sink.Played == quiet, "Deafened client received audio.");
    await host.Voice.SetStateAsync(true, false);
    await UntilAsync(() => BothSeeHost(false, muted: true));
    await guest.Voice.SetStateAsync(true, false);
    await Task.Delay(160);
    Check(sink.Played == quiet && host.Voice.Connected && guest.Voice.Connected && !sink.Opened,
        "Un-deafening unexpectedly activated a microphone.");
    guest.StopVoice();
    Console.WriteLine("PASS native WebSocket relay, sender UUID, synthetic PCM, mute, deafen, leave");

    phase = "permissions and removal";
    await host.SetHostOnlyAsync(true);
    await guest.RefreshAsync();
    Check(!guest.CanControl, "Missing host-only restriction.");
    // The companion has not polled yet. Its stale permission must be rejected by the real server.
    Check(companion.CanControl, "Expected an older companion snapshot.");
    await ExpectFailureAsync(() => companion.PlaybackAsync(true));
    await host.SetHostOnlyAsync(false);
    await companion.RefreshAsync();
    await companion.PlaybackAsync(true, 80_000);
    await host.RefreshAsync();
    host.Follow(force: true);
    Check(local.Snapshot.IsPaused && local.Snapshot.Position.TotalMilliseconds == 80_000, "Companion controls failed.");
    await host.RemoveAsync(seat);
    await UntilAsync(() => guest.Snapshot == null, guest);
    phase = "immediate microphone stop before end";
    await host.Voice!.SetStateAsync(false, false);
    exit.HoldExit = true;
    var ending = host.LeaveAsync(end: true);
    await exit.ExitStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
    Check(host.Voice == null && !ending.IsCompleted, "A pending exit left the microphone live.");
    exit.ReleaseExit.TrySetResult();
    await ending;
    await UntilAsync(() => companion.Snapshot == null, companion);
    Check(guest.Snapshot == null && companion.Snapshot == null, "Expired seat retained.");
    Console.WriteLine("PASS isolated chat outage, immediate mic shutdown and live removal/end");

    phase = "abandoned host";
    await host.CreateAsync();
    await companion.JoinAsync(host.Snapshot!.Party!.Code);
    await host.SetHostOnlyAsync(true);
    await fixture.SqlAsync("UPDATE watch_party_members SET last_seen_at = NOW() - interval '1 day' WHERE is_host;");
    await companion.RefreshAsync();
    Check(companion.CanControl && companion.Snapshot!.IsHost && companion.Snapshot.Members.Length == 1,
        "An abandoned host retained control.");
    await ExpectFailureAsync(host.RefreshAsync, closed: true);
    await companion.LeaveAsync(end: true);
    Console.WriteLine("PASS host handoff after heartbeat grace period");

    phase = "live episode room";
    var episode = new PlaybackSession(1, "tt1234567", "episode-a", "Synthetic series", 1, 1) { IsCatalog = true };
    using var firstHost = new SyntheticPlayer();
    using var firstGuest = new SyntheticPlayer();
    await using var leader = hostProfile.Open(episode, firstHost);
    await using var viewer = guestProfile.Open(episode with { VideoId = "other-provider" }, firstGuest);
    await leader.CreateAsync();
    var seriesRoom = leader.Snapshot!.Party!;
    var ownerId = leader.Snapshot.MemberId!.Value;
    await viewer.JoinAsync(seriesRoom.Code);
    var viewerId = viewer.Snapshot!.MemberId!.Value;
    await companion.JoinAsync(seriesRoom.Code);
    await Task.WhenAll(leader.RefreshAsync(), viewer.RefreshAsync(), companion.RefreshAsync());
    await UntilAsync(() => leader.AllReady && viewer.AllReady && companion.AllReady, leader, viewer, companion);
    await leader.SendAsync("Keep this between episodes");
    await UntilAsync(() => viewer.Chat.Length == 1 && companion.Chat.Length == 1, leader, viewer, companion);

    phase = "ephemeral reactions and away";
    int localEcho = 0, received = 0, listened = 0;
    leader.ReactionReceived += (id, kind) => { if (id == viewerId && kind == PartyReaction.Clap) Interlocked.Increment(ref received); };
    viewer.ReactionReceived += (id, kind) => { if (id == viewerId && kind == PartyReaction.Clap) Interlocked.Increment(ref localEcho); };
    companion.ReactionReceived += (id, kind) => { if (id == viewerId && kind == PartyReaction.Clap) Interlocked.Increment(ref listened); };
    await viewer.SendReactionAsync(PartyReaction.Clap);
    await viewer.SendReactionAsync(PartyReaction.Clap);
    await UntilAsync(() => localEcho == 1 && received == 1 && listened == 1, leader, viewer, companion);
    viewer.Away = true;
    await UntilAsync(() => leader.Readiness(viewerId) == PartyReadiness.Away, leader, viewer);
    Check(!leader.AllReady && leader.ReadyCount == 2, "Away viewer counted as ready.");
    viewer.Away = false;
    await UntilAsync(() => leader.AllReady, leader, viewer);
    await leader.RefreshAsync();
    Check(localEcho == 1 && received == 1 && listened == 1 && leader.Chat.Length == 1,
        "Reaction was duplicated or entered message history.");
    Console.WriteLine("PASS transient reactions, sender attribution, cooldown, away and return");

    phase = "move to the next episode";
    var next = new PlaybackSession(1, "tt1234567", "episode-b", "Synthetic series", 1, 2) { IsCatalog = true };
    var nextMedia = PartyMedia.From(next)!;
    await leader.PlaybackAsync(false, 60_000);
    await UntilAsync(() => !firstGuest.Snapshot.IsPaused, leader, viewer);
    await ExpectFailureAsync(() => viewer.AdvanceEpisodeAsync(nextMedia));
    await leader.AdvanceEpisodeAsync(nextMedia);
    Check(firstHost.Snapshot.IsPaused && leader.NeedsEpisodeSource && !leader.AllReady,
        "Advancing did not suspend the old player.");
    await Task.WhenAll(viewer.RefreshAsync(), companion.RefreshAsync());
    Check(firstGuest.Snapshot.IsPaused && viewer.NeedsEpisodeSource && !companion.NeedsEpisodeSource &&
        viewer.Snapshot!.MemberId == viewerId && leader.Snapshot.MemberId == ownerId &&
        viewer.Snapshot.Party!.Id == seriesRoom.Id && companion.Snapshot!.Party!.Media.Key == nextMedia.Key &&
        viewer.Snapshot.Party.Playback is { Paused: true, Waiting: true, PositionMs: 0 } &&
        viewer.Chat.Length == 1 && companion.Chat.Length == 1, "Episode change lost state.");
    using var hostNext = new SyntheticPlayer();
    using var guestNext = new SyntheticPlayer();
    Check(leader.TryResumePlayer(next, hostNext) && !viewer.TryResumePlayer(episode, guestNext),
        "Source selection accepted the wrong episode.");
    await UntilAsync(() => leader.Readiness(viewerId) == PartyReadiness.Loading, leader, viewer, companion);
    Check(!leader.AllReady && !viewer.CanControl, "Stale readiness or controls carried over to the next episode.");
    Check(viewer.TryResumePlayer(next with { VideoId = "provider-b" }, guestNext), "Guest could not choose its own source.");
    await UntilAsync(() => leader.AllReady && viewer.AllReady && companion.AllReady, leader, viewer, companion);
    Check(hostNext.Snapshot.IsPaused && guestNext.Snapshot.IsPaused, "Playback started without a host command.");
    await leader.SetWaitingAsync(false);
    await UntilAsync(() => !guestNext.Snapshot.IsPaused && !hostNext.Snapshot.IsPaused, leader, viewer);
    Console.WriteLine("PASS continuous episode, independent source choice, retained chat and seats, host release");

    phase = "manual host transfer during a wait";
    await leader.SetWaitingAsync(true);
    await UntilAsync(() => guestNext.Snapshot.IsPaused && !viewer.CanControl, leader, viewer);
    await leader.TransferHostAsync(viewerId);
    await Task.WhenAll(viewer.RefreshAsync(), companion.RefreshAsync());
    Check(!leader.Snapshot.IsHost && viewer.Snapshot is { IsHost: true, Party.Playback.Waiting: true } &&
        companion.Snapshot?.Party?.HostMemberId == viewerId, "Host transfer failed to preserve wait state.");
    await ExpectFailureAsync(() => leader.SetWaitingAsync(false));
    await viewer.SetWaitingAsync(false);
    await UntilAsync(() => !hostNext.Snapshot.IsPaused, leader, viewer);
    await viewer.LeaveAsync(end: true);
    await UntilAsync(() => leader.Snapshot == null && companion.Snapshot == null, leader, companion);
    Console.WriteLine("PASS host transfer preserves the wait and hands control to the selected member");
    foreach (var (service, account) in sessions) await service.LogoutAsync(account);
    Console.WriteLine("PASS stale permissions, companion control, removal, end, logout");
    return 0;
}
catch (Exception error)
{
    // Do not print server payloads, tokens, room codes or the disposable database credentials.
    Console.Error.WriteLine($"Party smoke failed during {phase} ({error.GetType().Name}).");
    return 1;
}

static void Check(bool condition, string reason)
{
    if (!condition) throw new CheckFailed(reason);
}

static async Task UntilAsync(Func<bool> condition, params PartySession[] sessions)
{
    // Mimic dispatcher ticks, with no REST refresh to mask a missing socket event.
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    while (!condition())
    {
        foreach (var session in sessions)
        {
            session.Follow();
            session.MaintainRealtime();
        }
        await Task.Delay(20, deadline.Token);
    }
}

static async Task ExpectFailureAsync(Func<Task> operation, bool closed = false)
{
    try { await operation(); }
    catch (PartyException error) when (error.Closed == closed) { return; }
    throw new CheckFailed("Unexpected success.");
}

internal sealed class CheckFailed(string message) : Exception(message);
