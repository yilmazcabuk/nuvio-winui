using System.Net.Http.Json;
using System.Text.Json;
using Nuvio.Application.Accounts;
using Nuvio.Application.Library;
using Nuvio.Application.Playback;
using Nuvio.Application.Settings;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Playback;
using Nuvio.Infrastructure.Accounts;
using Nuvio.Infrastructure.Library;
using Nuvio.Infrastructure.Playback;
using Nuvio.Infrastructure.Settings;
using static Nuvio.Application.Accounts.ProfileResources;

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
    phase = "synthetic sessions";
    Check(await fixture.SqlAsync("SELECT count(*) FROM users;") == "0", "Expected a fresh database.");
    var wireB = fixture.NewHandler();
    using var httpA = new HttpClient(fixture.NewHandler());
    using var httpB = new HttpClient(wireB);
    var a = new AccountService(new NativeAccountGateway(httpA));
    var b = new AccountService(new NativeAccountGateway(httpB));
    var email = $"race-{Guid.NewGuid():N}@example.invalid";
    var password = Guid.NewGuid().ToString("N") + "aB6!";
    var owner = await a.LoginAsync(fixture.Address, email, password, true);
    var peer = await b.LoginAsync(fixture.Address, email, password, false);
    Check(owner.UserId == peer.UserId && !owner.IsRemembered && !peer.IsRemembered &&
        Guid.TryParse(owner.UserId, out var accountId) &&
        await fixture.SqlAsync($"SELECT count(*) FROM users WHERE id = '{accountId:D}';") == "1",
        "Unexpected test account.");
    var left = await a.UnlockAsync(owner, (await a.ProfilesAsync(owner)).Single(), null);
    var right = await b.UnlockAsync(peer, (await b.ProfilesAsync(peer)).Single(), null);
    var clock = new Clock();
    var root = Path.Combine(fixture.DirectoryPath, "primary");
    // Fixture titles are synthetic. Identity delegates avoid a Windows account dependency.
    static ProtectedLibraryStore Store(string path) => new(path, bytes => bytes, bytes => bytes);
    SavedLibraryService Saved(string path, UnlockedProfile remote) =>
        new(Store(path), remote.Profile.ProfileIndex, clock, remote);
    ProfileSyncCoordinator Open(string path, UnlockedProfile remote) =>
        new(new ProfileSyncService(new ProfileSettingsService(new JsonProfileSettingsStore(path)),
            Saved(path, remote), new HistorySyncService(new JsonHistoryStore(path), remote.Profile.ProfileIndex, remote)),
            default, clock);
    var sync = Open(root, right);
    var playback = new PlaybackProgressService(new AccountPlaybackStore(new JsonHistoryStore(root), clock), clock);
    static LibraryTitle Movie(string id) => new(id, "movie", id) { AddedAt = 1000 };
    static PlaybackSession Session(string id) => new(1, id, id, id) { IsCatalog = true };
    static ProgressEntry Progress(string id) => new(id, id, "movie", id, null, null, 17000, 180000, 1000);
    async Task Refresh(ProfileResources resources, ProfileResources expected)
    {
        var result = await sync.RequestAsync(resources);
        Check(result is { Failed: None } && result.Changed == expected, "Unexpected sync result.");
    }

    phase = "temporary transaction gate";
    // Hold the API AFTER sequence assignment, before commit. A different title remains writable.
    await fixture.SqlAsync("""
        CREATE TABLE qa_pause (gate int PRIMARY KEY);
        CREATE FUNCTION qa_hold() RETURNS trigger LANGUAGE plpgsql AS $$
        DECLARE deadline timestamptz := clock_timestamp() + interval '20 seconds';
        BEGIN
          IF NEW.content_id = 'late' THEN
            PERFORM pg_advisory_xact_lock(851230);
            WHILE EXISTS (SELECT 1 FROM qa_pause) LOOP
              IF clock_timestamp() > deadline THEN RAISE EXCEPTION 'gate timed out'; END IF;
              PERFORM pg_sleep(0.04);
            END LOOP;
          END IF;
          RETURN NEW;
        END $$;
        CREATE TRIGGER qa_library AFTER INSERT ON library_item_events FOR EACH ROW EXECUTE FUNCTION qa_hold();
        CREATE TRIGGER qa_progress AFTER INSERT ON watch_progress_events FOR EACH ROW EXECUTE FUNCTION qa_hold();
        """);

    async Task Race(ProfileResources resource, bool delete)
    {
        phase = $"{resource} delayed {(delete ? "delete" : "upsert")}";
        await fixture.SqlAsync("INSERT INTO qa_pause VALUES (1);");
        var blocked = resource == Library
            ? delete ? left.DeleteAsync(1, "late", default) : left.PushAsync(1, [Movie("late")], default)
            : delete ? left.DeleteProgressAsync(1, "late", default) : left.PushProgressAsync(1, [Progress("late")], default);
        try
        {
            for (int i = 0; ; i++)
            {
                if (await fixture.SqlAsync("""
                    SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND granted
                    AND classid = 0 AND objid = 851230;
                    """) == "1") break;
                Check(i < 30 && !blocked.IsCompleted, "First transaction did not reach gate.");
                await Task.Delay(100);
            }
            var fast = delete ? "fast-2" : "fast-1";
            if (resource == Library) await right.PushAsync(1, [Movie(fast)], default);
            else await right.PushProgressAsync(1, [Progress(fast)], default);
            await Refresh(resource, resource);
            Check(!blocked.IsCompleted, "Second event did not commit first.");
        }
        finally
        {
            await fixture.SqlAsync("DELETE FROM qa_pause;");
            await blocked;
        }
        await Refresh(resource, None);
        var onServer = resource == Library
            ? (await left.SnapshotAsync(1, default)).Items.Any(t => t.ContentId == "late")
            : (await left.ProgressSnapshotAsync(1, default)).Items.Any(t => t.ContentId == "late");
        var inCache = resource == Library
            ? (await Saved(root, right).ListAsync()).Any(t => t.ContentId == "late")
            : await playback.ResumeAsync(Session("late"), 0) > 0;
        Check(onServer != delete && inCache == delete, "Missing evidence of a delayed commit behind the cursor.");
        Console.WriteLine($"Reproduced {phase} behind a higher committed event.");
    }

    const ProfileResources both = Library | History;
    await Refresh(both, both);
    await Race(Library, false);
    await Race(History, false);
    phase = "fresh profile repair";
    Check(wireB.Snapshots == 3, "Incremental pass re-downloaded snapshots.");
    sync = Open(root, right);
    await Refresh(both, both);
    Check((await Saved(root, right).ListAsync()).Count == 2 &&
        await playback.ResumeAsync(Session("late"), 0) == 17000, "Reopening missed a late insertion.");
    Console.WriteLine("PASS profile reopen recovered both inserts.");

    await Race(Library, true);
    await Race(History, true);
    phase = "long-running session repair";
    clock.Advance(29);
    await Refresh(both, None);
    Check(wireB.Snapshots == 6, "Unexpected early snapshot.");
    await Saved(root, right).AddAsync(Movie("pending"));
    await playback.RecordAsync(Session("pending"), 32000, 180000);
    clock.Advance(1);
    await Refresh(both, both);
    await Refresh(both, None);
    Check(wireB.Snapshots == 9 && (await Saved(root, right).ListAsync()).All(x => x.ContentId != "late")
        && await playback.ResumeAsync(Session("late"), 0) == 0, "Delayed removal was missed.");
    Check((await left.SnapshotAsync(1, default)).Items.Any(t => t.ContentId == "pending") &&
        (await left.ProgressSnapshotAsync(1, default)).Items.Any(t => t.ContentId == "pending" && t.Position == 32000),
        "Snapshot discarded a pending edit.");
    Console.WriteLine("PASS on-demand repair recovered both deletes and published both pending edits.");

    phase = "settings competition";
    var firstSettings = new ProfileSettingsService(new JsonProfileSettingsStore(Path.Combine(root, "first")), left);
    var secondStore = new JsonProfileSettingsStore(Path.Combine(root, "second"));
    var secondSettings = new ProfileSettingsService(secondStore, right);
    var hidden = new NextUpKey("synthetic", 1, 2);
    await firstSettings.SaveAsync(new(RotationSeconds: 20));
    await firstSettings.SetNextUpHiddenAsync(hidden, true);
    await secondSettings.SaveAsync(new(StartFullscreen: true));
    int previous = wireB.SyncWrites;
    // Hold B's initial GET response until A has committed its document. B must rebase before writing.
    wireB.PauseSettingsAfter = HttpMethod.Get;
    wireB.WhilePaused = () => firstSettings.SyncAsync();
    await secondSettings.SyncAsync();
    await firstSettings.SyncAsync();
    Check(wireB.SyncWrites == previous + 1 && !secondSettings.HasPendingChanges &&
        firstSettings.Current == secondSettings.Current && firstSettings.Current is { RotationSeconds: 20, StartFullscreen: true }
        && secondSettings.HiddenNextUp.SequenceEqual([hidden]), "Concurrent settings failed to merge.");
    Console.WriteLine("PASS competing settings before PUT merged disjoint edits with one write.");

    // A changes another field before B can verify its successful PUT. B must retain pending work.
    await firstSettings.SaveAsync(firstSettings.Current with { RotationSeconds = 30 });
    await secondSettings.SaveAsync(secondSettings.Current with { StartFullscreen = false });
    wireB.PauseSettingsAfter = HttpMethod.Put;
    wireB.WhilePaused = () => firstSettings.SyncAsync();
    bool uncertain = false;
    try { await secondSettings.SyncAsync(); }
    catch (AccountException error) when (error is not SettingsChangedBeforeWriteException) { uncertain = true; }
    Check(uncertain && secondSettings.HasPendingChanges, "Unverified settings were acknowledged.");
    secondSettings = new ProfileSettingsService(secondStore, right);
    await secondSettings.SyncAsync();
    Check(wireB.SyncWrites == previous + 2 && !secondSettings.HasPendingChanges &&
        secondSettings.Current is { RotationSeconds: 30, StartFullscreen: false }, "Redundant settings retry.");
    Console.WriteLine("PASS competing replacement after PUT stayed pending until re-read, with no duplicate upload.");

    phase = "account switch";
    await secondSettings.SaveAsync(secondSettings.Current with { RotationSeconds = 12 });
    await b.LogoutAsync(peer);
    var alternate = await b.LoginAsync(fixture.Address, $"other-{Guid.NewGuid():N}@example.invalid",
        Guid.NewGuid().ToString("N") + "aB6!", true);
    var other = await b.UnlockAsync(alternate, (await b.ProfilesAsync(alternate)).Single(), null);
    bool refused = false;
    try { await secondSettings.SyncAsync(); }
    catch (AccountException) { refused = true; }
    var foreign = await other.ReadSettingsAsync(1, default);
    Check(refused && secondSettings.HasPendingChanges && foreign.Value == null && foreign.HiddenNextUp.Count == 0
        && wireB.SyncWrites == previous + 2, "Settings crossed account owners.");
    await b.LogoutAsync(alternate);
    peer = await b.LoginAsync(fixture.Address, email, password, false);
    right = await b.UnlockAsync(peer, (await b.ProfilesAsync(peer)).Single(), null);
    secondSettings = new ProfileSettingsService(secondStore, right);
    await secondSettings.SyncAsync();
    await firstSettings.SyncAsync();
    Check(firstSettings.Current.RotationSeconds == 12 && !secondSettings.HasPendingChanges &&
        wireB.SyncWrites == previous + 3, "Original account did not recover its settings.");
    Console.WriteLine("PASS switching accounts rejected stale uploads, original account recovered pending settings.");

    foreach (bool reuse in new[] { false, true })
    {
        phase = reuse ? "slot reassignment" : "profile deletion";
        await a.ProfilesAsync(owner);
        await a.SaveProfileAsync(owner, null, new("Synthetic", "#112233"), null);
        var original = (await a.ProfilesAsync(owner)).Single(p => p.ProfileIndex == 2);
        var old = await b.UnlockAsync(peer, (await b.ProfilesAsync(peer)).Single(p => p.ProfileIndex == 2), null);
        var path = Path.Combine(fixture.DirectoryPath, $"secondary-{Guid.NewGuid():N}");
        var stale = Open(path, old);
        Check((await stale.RequestAsync(both))?.Failed == None, "Could not sync secondary profile.");
        await Saved(path, old).AddAsync(Movie("queued"));
        await a.DeleteProfileAsync(owner, original, null);
        if (reuse)
        {
            await a.ProfilesAsync(owner);
            await a.SaveProfileAsync(owner, null, new("Replacement", "#112233"), null);
        }
        int writes = wireB.SyncWrites;
        Check((await stale.RequestAsync(both))?.ProfileRetired == true && await stale.RequestAsync(both) == null &&
            wireB.SyncWrites == writes && (await Store(path).ReadAsync(2,default)).Pending.ContainsKey("queued"),
            "Old profile sent or lost a pending edit.");
        if (reuse)
        {
            var current = (await a.ProfilesAsync(owner)).Single(p => p.ProfileIndex == 2);
            var fresh = await a.UnlockAsync(owner, current, null);
            Check(current.Id != original.Id && (await fresh.SnapshotAsync(2, default)).Items.Count == 0,
                "Data crossed slot owners.");
        }
        Console.WriteLine($"PASS {phase} retired the stale client without sending its edit.");
    }

    phase = "synthetic account deletion";
    var primary = await b.UnlockAsync(peer, (await b.ProfilesAsync(peer)).Single(p => p.ProfileIndex == 1), null);
    sync = Open(root, primary);
    await Refresh(both, both);
    await Saved(root, primary).AddAsync(Movie("last-edit"));
    using var login = await httpA.PostAsJsonAsync(fixture.Address + "/v1/auth/login", new { email, password });
    using var tokens = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
    Check(tokens.RootElement.GetProperty("user").GetProperty("id").GetString() == owner.UserId,
        "Unexpected synthetic account.");
    using var request = new HttpRequestMessage(HttpMethod.Delete, fixture.Address + "/v1/auth/me");
    request.Headers.Authorization = new("Bearer", tokens.RootElement.GetProperty("access_token").GetString());
    using var deleted = await httpA.SendAsync(request);
    Check(deleted.IsSuccessStatusCode, "Synthetic account deletion failed.");
    var before = wireB.SyncWrites;
    Check((await sync.RequestAsync(Library))?.Failed == Library && wireB.SyncWrites == before &&
        (await Store(root).ReadAsync(1, default)).Pending.ContainsKey("last-edit"), "Stale account edit was not preserved.");
    Console.WriteLine("PASS deleted account could not publish pending edits from its other session.");
    return 0;
}
catch (Exception e)
{
    Console.Error.WriteLine($"FAIL {phase} ({e.GetType().Name})");
    if (e is CheckFailed) Console.Error.WriteLine(e.Message);
    return 1;
}

static void Check(bool condition, string error)
{
    if (!condition) throw new CheckFailed(error);
}
internal sealed class CheckFailed(string message) : Exception(message);
internal sealed class Clock : TimeProvider
{
    private long ticks;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => ticks;
    public void Advance(int minutes) => ticks += TimeSpan.FromMinutes(minutes).Ticks;
}
