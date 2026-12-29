using System.Net;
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
    var wireA = fixture.NewHandler();
    var wireB = fixture.NewHandler();
    using var httpA = new HttpClient(wireA);
    using var httpB = new HttpClient(wireB);
    var a = new AccountService(new NativeAccountGateway(httpA));
    var b = new AccountService(new NativeAccountGateway(httpB));
    var email = $"race-{Guid.NewGuid():N}@example.invalid";
    var password = Guid.NewGuid().ToString("N") + "aB6!";
    var owner = await a.LoginAsync(fixture.Address, email, password, true);
    var peer = await b.LoginAsync(fixture.Address, email, password, false);
    Check(Guid.TryParse(owner.UserId, out var accountId) &&
        owner.UserId == peer.UserId && !owner.IsRemembered && !peer.IsRemembered &&
        await fixture.SqlAsync($"SELECT count(*) FROM users WHERE id = '{accountId:D}';") == "1",
        "Unexpected test account.");
    var left = await a.UnlockAsync(owner, (await a.ProfilesAsync(owner)).Single(), null);
    var right = await b.UnlockAsync(peer, (await b.ProfilesAsync(peer)).Single(), null);
    wireA.ExpectedProfileId = left.Profile.Id;
    wireB.ExpectedProfileId = right.Profile.Id;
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
    // Hold one API write after sequence assignment. Current servers serialize writes by profile,
    // so only this disposable database simulates a legacy writer that skipped the profile lock.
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
            await fixture.SqlAsync(resource == Library ? $"""
                WITH change AS (
                  INSERT INTO library_items (user_id, profile_id, content_id, content_type, name, added_at)
                  VALUES ('{accountId:D}', 1, '{fast}', 'movie', '{fast}', 1000) RETURNING *
                )
                INSERT INTO library_item_events (user_id, profile_id, operation, content_id, content_type, name, added_at)
                SELECT user_id, profile_id, 'upsert', content_id, content_type, name, added_at FROM change;
                """ : $"""
                WITH change AS (
                  INSERT INTO watch_progress (user_id, profile_id, progress_key, content_id, content_type,
                                              video_id, position, duration, last_watched)
                  VALUES ('{accountId:D}', 1, '{fast}', '{fast}', 'movie', '{fast}', 17000, 180000, 1000) RETURNING *
                )
                INSERT INTO watch_progress_events (user_id, profile_id, operation, progress_key, content_id, content_type,
                                                   video_id, position, duration, last_watched)
                SELECT user_id, profile_id, 'upsert', progress_key, content_id, content_type,
                       video_id, position, duration, last_watched FROM change;
                """);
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
        Console.WriteLine($"Simulated legacy {phase} behind a higher committed event.");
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

    phase = "unchanged and stale playback checkpoints";
    var checkpoint = Progress("retry");
    await left.PushProgressAsync(1, [checkpoint], default);
    var cursor = (await left.ProgressSnapshotAsync(1, default)).Cursor;
    await right.PushProgressAsync(1, [checkpoint], default);
    await right.PushProgressAsync(1, [checkpoint with { LastWatched = 999, Position = 5000 }], default);
    var currentProgress = await left.ProgressSnapshotAsync(1, default);
    Check(currentProgress.Cursor == cursor && currentProgress.Items.Single(p => p.ProgressKey == "retry") == checkpoint,
        "An identical or stale checkpoint changed the server position or cursor.");
    Console.WriteLine("PASS the server kept the newest playback checkpoint and the client accepted both no-ops.");

    phase = "settings competition";
    var firstSettings = new ProfileSettingsService(new JsonProfileSettingsStore(Path.Combine(root, "first")), left);
    var secondStore = new JsonProfileSettingsStore(Path.Combine(root, "second"));
    var secondSettings = new ProfileSettingsService(secondStore, right);
    var hidden = new NextUpKey("synthetic", 1, 2);
    await firstSettings.SaveAsync(new(RotationSeconds: 20));
    await firstSettings.SetNextUpHiddenAsync(hidden, true);
    await secondSettings.SaveAsync(new(StartFullscreen: true));
    int previous = wireB.SyncWrites;
    // Commit A's changes after B has already built its PUT against the empty document.
    wireB.BeforeNextSyncWrite = () => firstSettings.SyncAsync();
    await secondSettings.SyncAsync();
    await firstSettings.SyncAsync();
    Check(wireB.SettingsReads == 2 && wireB.SyncResponses.Skip(previous).SequenceEqual(
        [HttpStatusCode.PreconditionFailed, HttpStatusCode.NoContent]) && !secondSettings.HasPendingChanges &&
        firstSettings.Current == secondSettings.Current && firstSettings.Current is { RotationSeconds: 20, StartFullscreen: true }
        && secondSettings.HiddenNextUp.SequenceEqual([hidden]), "Concurrent settings failed to merge.");
    Console.WriteLine("PASS stale settings PUT returned 412 and a single rebase preserved both edits.");

    // Repeated conflicts must leave the local edit pending.
    phase = "repeated settings competition";
    await firstSettings.SaveAsync(firstSettings.Current with { RotationSeconds = 30 });
    await secondSettings.SaveAsync(secondSettings.Current with { StartFullscreen = false });
    previous = wireB.SyncWrites;
    wireB.BeforeNextSyncWrite = async () =>
    {
        await firstSettings.SyncAsync();
        await firstSettings.SaveAsync(firstSettings.Current with { RotationSeconds = 5 });
        wireB.BeforeNextSyncWrite = () => firstSettings.SyncAsync();
    };
    bool conflict = false;
    try { await secondSettings.SyncAsync(); }
    catch (SettingsChangedBeforeWriteException) { conflict = true; }
    Check(conflict && secondSettings.HasPendingChanges && wireB.SettingsReads == 4 &&
        wireB.SyncResponses.Skip(previous).SequenceEqual([HttpStatusCode.PreconditionFailed, HttpStatusCode.PreconditionFailed]) &&
        (await left.ReadSettingsAsync(1, default)).Value is { RotationSeconds: 5, StartFullscreen: true },
        "A repeated conflict overwrote the remote document or lost the pending edit.");
    secondSettings = new ProfileSettingsService(secondStore, right);
    await secondSettings.SyncAsync();
    await firstSettings.SyncAsync();
    Check(wireB.SettingsReads == 5 && wireB.SyncWrites == previous + 3 && !secondSettings.HasPendingChanges &&
        firstSettings.Current == secondSettings.Current && secondSettings.Current is { RotationSeconds: 5, StartFullscreen: false },
        "Reopened settings did not recover with a single conditional write.");
    Console.WriteLine("PASS a second conflict stayed pending and reopening merged it without extra reads.");

    phase = "account switch";
    previous = wireB.SyncWrites;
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
        && wireB.SyncWrites == previous, "Settings crossed account owners.");
    await b.LogoutAsync(alternate);
    peer = await b.LoginAsync(fixture.Address, email, password, false);
    right = await b.UnlockAsync(peer, (await b.ProfilesAsync(peer)).Single(), null);
    secondSettings = new ProfileSettingsService(secondStore, right);
    await secondSettings.SyncAsync();
    await firstSettings.SyncAsync();
    Check(firstSettings.Current.RotationSeconds == 12 && !secondSettings.HasPendingChanges &&
        wireB.SyncWrites == previous + 1, "Original account did not recover its settings.");
    Console.WriteLine("PASS switching accounts rejected stale uploads, original account recovered pending settings.");

    foreach (bool reuse in new[] { false, true })
    {
        phase = reuse ? "slot reassignment" : "profile deletion";
        await a.ProfilesAsync(owner);
        await a.SaveProfileAsync(owner, null, new("Synthetic", "#112233"), null);
        var original = (await a.ProfilesAsync(owner)).Single(p => p.ProfileIndex == 2);
        var old = await b.UnlockAsync(peer, (await b.ProfilesAsync(peer)).Single(p => p.ProfileIndex == 2), null);
        wireB.ExpectedProfileId = original.Id;
        var path = Path.Combine(fixture.DirectoryPath, $"secondary-{Guid.NewGuid():N}");
        var stale = Open(path, old);
        Check((await stale.RequestAsync(both))?.Failed == None, "Could not sync secondary profile.");
        await Saved(path, old).AddAsync(Movie("queued"));
        // B has already checked the directory and issued a write for the original UUID.
        // Change the slot immediately before that request reaches the API.
        wireB.BeforeNextSyncWrite = async () =>
        {
            await a.DeleteProfileAsync(owner, original, null);
            if (!reuse) return;
            await a.ProfilesAsync(owner);
            await a.SaveProfileAsync(owner, null, new("Replacement", "#112233"), null);
        };
        int writes = wireB.SyncWrites;
        Check((await stale.RequestAsync(both))?.ProfileRetired == true && await stale.RequestAsync(both) == null &&
            wireB.SyncWrites == writes + 1 && wireB.SyncResponses[^1] == (reuse ? HttpStatusCode.Conflict : HttpStatusCode.NotFound) &&
            (await Store(path).ReadAsync(2, default)).Pending.ContainsKey("queued"),
            "An ownership change during upload failed to retire the old profile or retain the pending edit.");
        if (reuse)
        {
            var current = (await a.ProfilesAsync(owner)).Single(p => p.ProfileIndex == 2);
            var fresh = await a.UnlockAsync(owner, current, null);
            Check(current.Id != original.Id && (await fresh.SnapshotAsync(2, default)).Items.Count == 0,
                "Data crossed slot owners.");
        }
        Console.WriteLine($"PASS {phase} after the owner check rejected the write and kept the edit pending.");
    }

    phase = "synthetic account deletion";
    var primary = await b.UnlockAsync(peer, (await b.ProfilesAsync(peer)).Single(p => p.ProfileIndex == 1), null);
    wireB.ExpectedProfileId = primary.Profile.Id;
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
