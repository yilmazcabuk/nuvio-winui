# Signed-in library and playback round trip

The packaged Kotlin client and the WinUI application services agreed on saved titles, episode checkpoints and watched marks after two client restarts, a provider ID change, an opaque key replacement and deletion from both clients. Each client signed in independently to the same synthetic account and checked the same profile UUID in slot 1. The last three server snapshots were empty. WinUI retained the hidden checkpoint locally with no active resume point.

## Observed sequence

The tuple lists the library, progress and watched event cursors in that order. Both clients compared their active records and saved cursors with fresh snapshots at each settled state. Cursor numbers below apply to a new database with this sequence as its only writer.

| Cursors | Action | Verified result |
| --- | --- | --- |
| 0 / 0 / 0 | WinUI signed up. Kotlin signed in and saved two titles, a 35-second checkpoint and a watched movie locally. | Server snapshots were empty. The Kotlin process exited with two pending library keys, one dirty progress key and one dirty watched key. |
| 2 / 1 / 1 | A fresh JVM loaded the same isolated Kotlin stores, signed in and pushed the four edits. | WinUI received the movie, series, genres, timestamp and movie mark. S1 E2 resumed at 35 seconds using a different video ID. |
| 4 / 2 / 3 | WinUI removed the movie, renamed the series, advanced S1 E2 to 62 seconds, cleared the movie mark and marked S1 E3 watched. It closed before upload. | The server still held 35 seconds. A new WinUI process found all five pending edits and uploaded them. Kotlin read the new title, new video ID, unchanged progress key, 62-second position and episode mark through the three delta feeds. |
| 6 / 4 / 5 | Kotlin removed the old progress key and episode mark, removed the series, restored the movie, marked it watched and wrote a replacement S1 E2 key at 81 seconds. | WinUI replayed both progress events in one pull. It resumed at 81 seconds, retained only the replacement key and showed exactly one movie watch. A full reconciliation agreed. |
| 7 / 5 / 6 | WinUI removed the movie and watch mark and hid S1 E2. | Kotlin consumed three deletions. Both clients found zero active rows and no pending uploads. A separate WinUI launch reconciled the same result. |

## Key collisions and batch boundaries

A second run paired WinUI `a4a07ef` with the same Kotlin release and a fresh native database. A padded key produced a stale Kotlin checkpoint, and the native server let a movie replace an episode with the same generated key. These results illustrate why [migrated guest copies](migration.md) stay separate from account sync. The following sequence used only a disposable profile.

1. Kotlin saved S1 E2 of `series-cross` at 35 seconds with a key consisting of U+00A0, `Wrapped  ID` (two interior spaces) and U+3000. The API stripped both end characters and preserved both interior spaces. After replaying its own upload Kotlin held two rows. WinUI rejected a PUT and DELETE using the padded key. The server cursor stayed at 1. WinUI then hid the canonical entry. Kotlin replayed the deletion and still had one stale row. A fresh snapshot cleared it.
2. The Kotlin test runner sent a blank key in the native request for the same episode at 41 seconds. The server generated `series-cross:1:2`. WinUI received that exact key and retired it. At 54 seconds a blank **local** Kotlin key became [`series-cross_s1e2`][generated] before transmission. WinUI saved a pending edit at 74 seconds on that key.
3. Kotlin uploaded a nine-second checkpoint for a movie whose ID was `series-cross_s1e2`. The [native upsert][upsert] replaced the episode with the movie. WinUI rejected the change through both delta replay and snapshot reconciliation. Its 74-second edit stayed pending and the server cursor did not advance. After the test client removed the synthetic movie, a fresh WinUI snapshot allowed the pending edit to upload. Kotlin confirmed the 74-second episode at cursors **0 / 8 / 0**.
4. Kotlin queued 501 saved movies and 501 checkpoints using IDs `bulk-1` through `bulk-501`, plus 501 independent movie marks using IDs `watched-1` through `watched-501`. A new JVM recovered those queues and uploaded each resource through the [500-item batching code][batches]. WinUI checked all 1,503 additions against fresh snapshots at **501 / 509 / 501**. It removed the last saved movie, moved its checkpoint to 62 seconds and cleared the last mark. Both clients matched fresh snapshots at **502 / 510 / 502**.

The [native delete event][delete] included the title and episode identity. A separate controlled response supplied only `progress_key` in the delete entry to the packaged Kotlin decoder and delta handler. It removed the clean checkpoint for `Opaque #42/?%ß`, retained a pending edit in a separate run and left another episode sharing the same video ID untouched. WinUI [decodes compact deletions](../tests/Nuvio.Tests/Accounts/NativeHistoryTests.cs) and [requires an existing server binding](../tests/Nuvio.Tests/Playback/HistoryMergeTests.cs) before hiding the matching checkpoint. These checks cover the native contract. Legacy sign-in remains read-only for library access.

## Repeating the check

Use a disposable PostgreSQL database and a private loopback instance of [Nuvio API at `1d6b9d1`][api]. The run used PostgreSQL 17 Alpine on temporary storage, a fresh server storage directory and secret, and an unused loopback port. Validate discovery version 2, API version `v1` and the exact local backend origin before signing in. Use an invented address under `example.invalid` and a generated password. Keep credentials out of logs. Use separate empty client directories, redirect Kotlin AppData, LocalAppData and Java home, and verify its storage root before loading any store. Log out after each process and remove the disposable server and database.

The client inputs below reproduce the identity and encoding cases.

- Save `series-cross` as **Ocean ⇄ Bridge** with genre **Mystery** and timestamp `1720000000000`. Save `movie-cross` as **Film** at `1720000001000`. Rename the series to **Renamed in WinUI** and restore the movie as **Film restored** at `1720000003000`.
- Use a 180,000 ms duration for S1 E2. Start with video ID `stream-original` and progress key `opaque:É S01/E02?x=1#%+`. Switch to `stream-redirected` without changing the key. For the replacement, delete the original key first, then use `stream-final` and the literal key `new:雪/s01e02?ref=%2F+`. Compare the complete strings after each read. The characters `%2F` remain three characters.
- Keep the clients offline between saving the initial pending edits and the next process launch. Check the queues before the next upload, then verify that the queues clear and all three local cursors match the server. Use a separate authentication exchange on every launch.

The local test runners are disposable development artifacts. To rebuild the check, use the following client entry points with the sequence above.

- **WinUI `aa776e1`** used Release builds of [AccountService](../src/Nuvio.Application/Accounts/AccountService.cs), [SavedLibraryService](../src/Nuvio.Application/Library/SavedLibraryService.cs), [PlaybackProgressService](../src/Nuvio.Application/Playback/PlaybackProgressService.cs) and [HistorySyncService](../src/Nuvio.Application/Playback/HistorySyncService.cs) with the native gateway, protected library store and JSON history store. The runner rejected non-loopback requests and redirects. Account storage was memory-only.
- **Kotlin 0.1.44-beta** used the [packaged release image](reference/README.md#kotlin-reference-setup) with desktop sources matching `ad7db437`. An isolated JVM runner compiled with Kotlin 2.4.10 and JDK 25 called the packaged [session manager][auth], [library adapter][library], [progress adapter][progress] and [watched adapter][watched] on their native API branches. It used the packaged property stores, serializers, [library state][state], [delta polling][pull] and merge functions. The Kotlin session file used the existing Windows protection and was cleared on logout. Java and the old client are unnecessary for running WinUI.

This exercise drove the actual transport and storage modules headlessly. The runners scheduled calls and stopped before upload at explicit boundaries. It does not test the installed UI, automatic background scheduling, abrupt process termination, live accounts, third-party providers or settings sync. The [native API trims surrounding whitespace][key]. The two tested keys include reserved characters and Unicode but no leading or trailing whitespace. Keep [offline copies](migration.md) separate from signed-in profiles.

[api]: https://github.com/yilmazcabuk/nuvio-api/tree/1d6b9d1f94fb75a673167765e3caf52d2ce46edd
[key]: https://github.com/yilmazcabuk/nuvio-api/blob/1d6b9d1f94fb75a673167765e3caf52d2ce46edd/crates/domain/src/sync.rs#L158-L170
[upsert]: https://github.com/yilmazcabuk/nuvio-api/blob/1d6b9d1f94fb75a673167765e3caf52d2ce46edd/crates/infrastructure/src/postgres/sync_repo.rs#L129-L142
[delete]: https://github.com/yilmazcabuk/nuvio-api/blob/1d6b9d1f94fb75a673167765e3caf52d2ce46edd/crates/infrastructure/src/postgres/sync_repo.rs#L213-L249
[generated]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/domain/src/commonMain/kotlin/com/nuvio/app/features/watchprogress/ProgressDeltaPolicy.kt#L10-L19
[batches]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/core/sync/NuvioSyncApi.kt#L52-L64
[auth]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/core/auth/NuvioSession.kt
[library]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/library/sync/SupabaseLibrarySyncAdapter.kt
[progress]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/watching/sync/SupabaseProgressSyncAdapter.kt
[watched]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/watching/sync/SupabaseWatchedSyncAdapter.kt
[state]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/application/src/commonMain/kotlin/com/nuvio/app/features/library/LibraryLocalState.kt
[pull]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/application/src/commonMain/kotlin/com/nuvio/app/features/watching/sync/PullHistory.kt
