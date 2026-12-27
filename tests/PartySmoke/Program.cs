using Nuvio.Application.Accounts;
using Nuvio.Application.Party;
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
    using var left = new HttpClient(fixture.NewHandler());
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
    await using var host = (await LoginAsync(left, source)).Open(movie, local);
    await using var guest = (await LoginAsync(right, sink)).Open(movie, follower);
    await using var companion = (await LoginAsync(third, new SyntheticAudio())).Open();
    Check(await fixture.SqlAsync("SELECT count(*) FROM users;") == "3", "Sign-ins did not use the fixture.");

    phase = "room and playback";
    await host.CreateAsync();
    var code = host.Snapshot!.Party!.Code;
    await guest.JoinAsync(code);
    await companion.JoinAsync(code);
    await host.RefreshAsync();
    Check(host.Snapshot.Members.Length == 3 && host.Snapshot.IsHost, "Unexpected room seats.");
    await host.PlaybackAsync(false, 65_000);
    await guest.RefreshAsync();
    guest.Follow(force: true);
    Check(follower.Snapshot.Position.TotalMilliseconds is >= 65_000 and < 70_000 && !follower.Snapshot.IsPaused,
        "The guest did not follow the host's seek.");

    phase = "chat recovery";
    await guest.SendAsync("Synthetic guest");
    await host.SendAsync("Synthetic host");
    await host.RefreshAsync();
    await guest.RefreshAsync();
    await companion.RefreshAsync();
    Check(guest.Chat.Length == 2 && host.Chat.Length == 2 && companion.Chat.Length == 2, "Missing messages.");
    Check(guest.Chat[0].Mine && !guest.Chat[1].Mine, "Unexpected sender.");
    var seat = guest.Snapshot!.MemberId;
    outage.DropNext = true;
    await ExpectFailureAsync(guest.RefreshAsync);
    Check(!guest.Connected && !guest.CanControl, "Controls remained active during the outage.");
    await guest.RefreshAsync();
    Check(guest.Connected && seat == guest.Snapshot.MemberId && guest.Chat.Length == 2, "Seat or history changed.");
    Console.WriteLine("PASS three accounts, seek correction, chat, heartbeat outage, seat recovery");

    phase = "voice relay";
    await host.JoinVoiceAsync();
    await guest.JoinVoiceAsync();
    Check(host.Voice!.Muted && guest.Voice!.Muted && !source.Opened && !sink.Opened, "Microphone opened on join.");
    await host.Voice.SetStateAsync(false, false);
    await sink.FirstPacket.Task.WaitAsync(TimeSpan.FromSeconds(4));
    Check(source.Opened && !sink.Opened && sink.Sender == host.Snapshot.MemberId, "Unexpected audio source.");
    await guest.Voice!.SetStateAsync(true, true);
    await Task.Delay(130);
    int quiet = sink.Played;
    await Task.Delay(160);
    Check(sink.Played == quiet, "Deafened client received audio.");
    await host.Voice.SetStateAsync(true, false);
    await guest.Voice.SetStateAsync(true, false);
    await Task.Delay(160);
    Check(sink.Played == quiet && host.Voice.Connected && guest.Voice.Connected && !sink.Opened,
        "Un-deafening unexpectedly activated a microphone.");
    host.StopVoice();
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
    await host.RemoveAsync(seat!.Value);
    await ExpectFailureAsync(guest.RefreshAsync, closed: true);
    await host.LeaveAsync(end: true);
    await ExpectFailureAsync(companion.RefreshAsync, closed: true);
    Check(guest.Snapshot == null && companion.Snapshot == null, "Expired seat retained.");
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

static async Task ExpectFailureAsync(Func<Task> operation, bool closed = false)
{
    try { await operation(); }
    catch (PartyException error) when (error.Closed == closed) { return; }
    throw new CheckFailed("Unexpected success.");
}

internal sealed class CheckFailed(string message) : Exception(message);
