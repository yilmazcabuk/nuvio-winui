# Nuvio for Windows rewrite roadmap

**Rebuild the complete Windows client in C# and WinUI 3 while preserving how Nuvio looks and behaves.** Keep the client core, Windows adapters, native playback integration, views and tests in [one .NET solution](../Nuvio.slnx) in `nuvio-winui`. Optimize where measurements expose a problem. Keep the existing API independently deployed.

The release target is one self-contained Windows x64 MSI. The Kotlin release remains the reference and recovery option until the [34-area checklist](rewrite-checklist.md) passes.

## Where the preview stands

- [Sign-in](../src/Nuvio.Desktop/Accounts/SignInView.xaml) and the [profile picker](../src/Nuvio.Desktop/Profiles/ProfilePicker.xaml) support native discovery v2, password and device-code flows, opt-in account restore, profile management, PIN verification and saved library sync. [Session tests](../tests/Nuvio.Tests/Accounts/RememberedSessionTests.cs) cover token rotation, cancellation and error recovery. Restoration needs a reachable server. [Deployment checks](#stage-3-exit-evidence) used isolated servers.
- Each [profile catalog](../src/Nuvio.Application/Library/ProfileCatalog.Addons.cs) keeps ordered add-ons with independent shelves, cached pages and remote search. The [stream chooser](../src/Nuvio.Desktop/Streams/StreamsView.xaml) combines direct sources and enabled scripts. It resolves episode IDs per provider, skips ambiguous matches and supports manual choice or ranked autoplay.
- [Library projection](../src/Nuvio.Application/Library/BrowseLibrary.cs) shares playback data across Home, Details and the episode picker. A [single coordinator](../src/Nuvio.Application/Playback/PlaybackCoordinator.cs) handles local files and direct streams. Native profiles store changes to streaming history with the checkpoint for later upload. [Kotlin copies](migration.md) open as isolated guests.
- The [reference captures](reference/README.md) cover Kotlin sign-in, guest Home and the original profile, history and settings controls. The [offline catalog](../tests/VisualFixtures/films.json) supplies ten titles for repeatable comparisons. It does not exercise live add-ons or establish visual parity.
- [Windows CI](../.github/workflows/windows-ci.yml) runs locked restore, Release build, headless tests, self-contained publish, MSI inspection, a forced failure, installation, repair and removal. Manual dispatch adds a disposable WinUI successor to the [upgrade checks](windows-installer.md#actual-installation-on-disposable-systems). The [Kotlin recovery MSI](legacy-recovery.md) remains local.

### Stage 6 verification

[Installed Windows checks](stage6.md) passed clean installation, repair, rollback from an interrupted WinUI upgrade, a successful successor, offline Flyleaf resume, protocol activation and uninstall. The preview includes the [update banner and channel preferences](updates.md). Of 34 feature rows, the remaining open row is the full player acceptance matrix. The [distribution hold](stage6.md#before-release) also covers direct Kotlin migration, a clean offline machine, signing and live feed verification.

The [Windows 11 preview](stage6.md#local-verification-at-d2bbf99) passed the offline component comparison, forced-exit resume and private activation checks. The [visual comparison](stage6.md#visual-comparison) records per-screen pixel differences against the earlier WinUI build.

### Stage 5 preview evidence

[Stage 5](stage5.md) replaces the old player with Flyleaf in the WinUI client. The preview supports dual captions, local timing and speech alignment, trailers, chapter navigation, source changes, next episode, external handoff for local files, picture in picture and Windows integration. See the [player evidence](player-controls.md), [Windows checks](windows-integration.md), [language coverage](localization.md) and [x64 MSI procedure](windows-installer.md). Keep the beta on hold for the remaining [device and release checks](stage5.md#remaining-release-checks).

### Stage 4 exit evidence

**Stage 4 is complete for all 22 browsing and provider demonstrations.** The [evidence table](stage4.md) links implementation commits, repeatable C# tests, recovery scenarios and visual comparisons. Local Windows x64 verification through `da02fff` passed locked restore, 811 tests and 47 published file checks with no skipped tests or build warnings.

Use the [provider guide](../README.md#more-ways-to-browse-and-watch) for collections, calendar, optional metadata, tracking, plugins, private servers, cloud files, transfers and native parties. The [operating limits](stage4.md#visual-checks-and-operating-limits) distinguish synthetic provider checks from the public catalog probe and the three-account native server rehearsal. The [Stage 5 report](stage5.md) records the replacement player and MSI checks.

### Stage 3 progress

**Stage 3 met the accounts and data exit criteria.** See the [results](#stage-3-exit-evidence) and [compatibility limits](#compatibility-limits). [Try the preview](../README.md#profiles-saved-titles-and-preferences) with a disposable account. Native profile edits, saved titles, streaming positions, watched status and WinUI settings reach the selected server. Guest playback, local files, play counts and search terms stay on this PC.

The Windows x64 Release build at `30a015e` passed locked restore, **667 tests** with none skipped and **28 published file checks** with zero build warnings or errors. Git LFS and the native player hash passed verification. The earlier [Windows CI run at 8435922](https://github.com/yilmazcabuk/nuvio-winui/actions/runs/52056740328) also passed on a fresh runner. The checks below used isolated guest folders or disposable accounts. Full-window captures use 150% display scaling.

| Check | Observed result |
| --- | --- |
| Launch recovery · `b7941bb` | Started the local clip with a damaged launch hint. Closing the window while paused replaced the hint. The [one-time prompt](reference/winui/resume-prompt.png) resumed the clip at 00:19. Closing the player normally left no prompt on the following launch. |
| Preference transfer · `908a458` | Exported all 22 fields through the Windows picker. Previewed a file with four changed languages and cancelled without changing the guest. Applying the import saved the four choices. Reset restored the defaults. [Kotlin storage checks](migration.md#compatibility-evidence) covered the 18 mapped preferences. |
| Playback languages · `142ff3b` | The [WinUI controls](reference/winui/playback-languages.png) retained the four choices after reopening Settings. [Player tests](../tests/Nuvio.Tests/Player/TrackLanguageTests.cs) checked the actual selected audio tag on a [three-track clip](../tests/Nuvio.Tests/Fixtures/README.md) and verified subtitle choice in rendered frames. The silent clip tests selection only. |
| Two installations · `142ff3b` with API `1d6b9d1` | Client A selected Czech and English audio, Traditional Chinese and Dutch subtitles. The server stored `cs`, `en`, `zh-TW` and `nl`. A fresh sign-in in client B showed all four selected values and the same premiere, blur and launch choices. |
| Manual watched changes · `142ff3b` | Used Details in two successive guest copies to mark a movie watched and then unwatched. The packaged Kotlin reader saw one mark, then zero. The unrelated pending key and cursor survived. Both rollbacks matched the input hashes. |
| Saved titles · `181ad08` | [All 110,000 ordered IDs](library-performance.md) agreed with Kotlin across 30 queries on timestamped fixtures. Undated local shelves keep their input order under Default. The [Continue Watching benchmark](library-performance.md#continue-watching) verifies stable order separately. |
| First episode · `b7941bb` with API `1d6b9d1` | Client A saved an unstarted series and hid its premiere. The server held one hidden entry and zero watched marks. Client B received all three new preferences, restored the suggestion and opened the S1 E1 stream chooser from the Home card. Marking it watched left one watched mark and zero hidden entries. |
| [Guest migration](migration.md#compatibility-evidence) · `f518eb7` | All eight synthetic stores passed rollback by hash. Packaged Kotlin storage read the exported preferences, watched marks, opaque key, cursors and pending sets. A second import showed the Kotlin edits, including the 55-second position. |

#### Interrupted synchronization

Two isolated runs used the compiled API at `1d6b9d1`, disposable PostgreSQL databases and two independent native sessions. The C# service harness interrupted requests and reopened local stores within the process. It did not simulate a machine crash.

- **Library** — Client B saw 500 of 501 saved titles after an upload interruption. Reopening A sent only the missing title. An interrupted download on B resumed at cursor 500. Deleting a title with an encoded ID left 500 matching rows. A newer local removal during a delayed acknowledgement and a concurrent addition on B both survived. The refreshed snapshots agreed on 501 titles.
- **History** — After an interruption at 500 progress records, one progress edit and all 501 watched edits remained queued. The final watched response was lost after the server committed. The next pull confirmed it without another write. The two watched uploads contained 500 and 1 items. Both clients counted each completion once. Unmarking one episode left 500 completions on both clients and the server with no stale resume point.
- **Preferences** — [Controlled response tests](../tests/Nuvio.Tests/Accounts/NativeSettingsSyncTests.cs) verify the document before replacement and again after a changed PUT. A competing edit, cancellation or failed confirmation keeps the local changes pending. Unknown fields on existing dismissals survive updates. The API still lacks an atomic conditional write.

The native API rehearsal also covered two episodes with the same provider video ID and different opaque keys. The keys shared a prefix containing Unicode and reserved URL characters. Hiding the 21-second checkpoint left the 41-second checkpoint intact. Restore reused the original key. The client rejected a whitespace variant before deletion.

When client B had a pending unmark for `tv` and A replaced that watched record with `Series`, B preserved the replacement. When both aliases coexisted, sync reported the conflict and kept its cursor. After A removed only the old alias, a snapshot refresh recovered both clients. Older caches take one fresh snapshot to index unsupported server records. A [pending edit](../tests/Nuvio.Tests/Playback/HistorySyncTests.cs) that collides with a reserved key stays local until ownership is resolved.

#### Previous profile checks

| Build and fixture | Observed result |
| --- | --- |
| `0edc3e5` · simulated native server | A slot changed owner or gained a PIN while the picker was open. Selecting the old card triggered an ownership check and a fresh directory read. Home stayed closed. The new PIN prompt appeared when required. |
| `d1b1fa7` · simulated native server | In each of the same two cases, the change occurred after Home opened. **Sync now** with a local edit pending closed the old profile, refreshed the picker and sent no writes to the changed slot. |
| `50ce088` · API `1d6b9d1` with disposable PostgreSQL | Client B resumed S1 E2 after the provider changed its video ID. Clearing the watched mark preserved the 16,083 ms checkpoint. The Wide card received the episode title and opened the current stream chooser. Signing out and switching accounts on the same installation showed an empty library, default Card layout and no selected provider. |
| `d1b1fa7` · same API with two clients | A selected Wide, a separate Upcoming row, details for upcoming episodes, most recent completion and no thumbnails. B received the preferences and restored A's hidden suggestion. S2 E1, due in two days, appeared in Upcoming and opened Details on selection. A separate run checked an already released premiere. Both runs preserved the watched record. |
| `d1b1fa7` · offline guests and simulated legacy server | [Card, Wide and Poster](reference/README.md#reproduce-the-continue-watching-fixture) kept the four movie checkpoints in order. The [seven-store guest copy](migration.md) preserved the episode position, exported edits to layout and library order and recovered all seven input hashes. The legacy client signed in, loaded read-only titles, selected Jade locally and signed out. |

The [application coordinator](../src/Nuvio.Application/Accounts/ProfileSyncCoordinator.cs) runs one sync pass per profile at a time. A burst of edits schedules a combined follow-up pass. [Concurrency tests](../tests/Nuvio.Tests/Accounts/ProfileSyncCoordinatorTests.cs) check 256 requests, continuous edits, cancellation, retries and failed resources. [Profile lifetime tests](../tests/Nuvio.Tests/Accounts/ProfileLifetimeTests.cs) cover a replaced slot, failed PIN and delayed callbacks. Temporary directory failures leave the active unlock retryable.

#### Continue Watching behavior

[Next Up](../src/Nuvio.Application/Library/NextUpResolver.cs) shares four concurrent requests and a 300-series limit across suggestions, artwork and premieres. It prioritizes the first 32 lookups. Hidden suggestions require no lookup. Ordinary cache entries last up to five minutes. Dated pilots can be reused for 12 hours. Home reevaluates release windows as time passes. Changing providers clears the cache. [Resolver tests](../tests/Nuvio.Tests/Library/NextUpResolverTests.cs) cover large catalogs, cancellation and the separation of display metadata from playback identity. The chooser still checks the current provider before playback.

[Premieres](../tests/Nuvio.Tests/Library/NextUpResolverTests.Premieres.cs) use up to 50 remaining slots for recently saved, unstarted series after ongoing shows. The window spans seven days on either side of S1 E1. Future dates require the unaired option. Dismissal uses a synthetic season 1, episode 0 settings key and leaves playback history alone. Eligibility checks known aliases in local history. External tracker lists and sibling IDs remain outside this check.

[Spoiler protection](../tests/Nuvio.Tests/Library/ThumbnailTests.cs) applies to unwatched episode art on Card and Wide. The Windows decoder scales the image before [blurring](../tests/Nuvio.Tests/Artwork/SpoilerBlurTests.cs) a buffer of at most 96 × 96 pixels. [Rendered comparisons](artwork-checks.md) checked both cards with a controlled provider. The public image check exercised the same loader separately.

The [episode rules](../tests/Nuvio.Tests/Library/NextUpTests.cs) preserve newer partial replays and reject ambiguous matches. Next Up can follow the furthest completion or the most recent one. New seasons require a known release date. When upcoming episodes are enabled, the new-season preview window extends seven calendar days. The add-on adapter skips episodes explicitly marked unavailable. Hiding a suggestion records its completed season and episode in the WinUI settings document. These IDs stay out of portable JSON.

#### Earlier add-on checks

Build `ed204d7` passed 443 tests and 28 published file checks.

| Journey | Evidence at `ed204d7` |
| --- | --- |
| Profile add-ons | Two fresh WinUI clients used a disposable PostgreSQL database and API `1d6b9d1` on loopback. The API supplied an enabled add-on and a plugin repository. The synthetic add-on received no requests until the first client confirmed its selection. Neither client changed the server lists. |
| Next Up | Client A marked S1 E2 watched. Details offered S2 E1. Hiding it preserved the watched record and saved a single hidden key. Client B signed in separately, selected its add-on and restored the suggestion. The chooser requested the correct S2 E1 stream. Home displayed **Next Up** and the API retained one watched record with zero hidden keys. |
| Resume after replay | Repeated the two-client episode test below. A second client resumed the correct episode after its provider ID changed. Unmarking it preserved the 16,083 ms checkpoint. |
| Guest and legacy profiles | The [four-movie fixture](reference/README.md#reproduce-the-continue-watching-fixture) exercised the landscape cards. A synthetic legacy service verified server selection, sign-in, read-only titles, local theme selection and logout. The separate [migration rehearsal](migration.md) restored the hashes of all three source files. |

The [server selection tests](../tests/Nuvio.Tests/Accounts/ServerSelectionTests.cs) check discovery before switching, changed backends and rejection of credential-bearing app URLs. The original [deep-link handler](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/domain/src/commonMain/kotlin/com/nuvio/app/core/deeplink/AppDeepLink.kt#L66) ignores the auth route. The [renewal tests](../tests/Nuvio.Tests/Accounts/SessionRenewalTests.cs) exercise token rotation, cancellation, temporary outages and logout. [Protected copies](migration.md#separate-session-recovery-rehearsal) recover encrypted storage for the original Windows user. Each client requires its own login.

#### Previous profile checks

Build `61cc796` passed 378 tests and 28 published file checks.

| Journey | Observed result |
| --- | --- |
| Two clients using API `1d6b9d1` | Started a disposable PostgreSQL database and compiled API on loopback. Client A selected Gold, hid Continue Watching, saved a series, marked episode 2 watched, played it and paused. The server stored Gold and a 16,083 ms checkpoint. Client B signed in separately, received the settings and title, and offered **Resume S1 E2 at 00:16**. It resolved a changed provider episode ID and cleared the watched mark. The server retained the checkpoint. |
| Legacy discovery v1 | A simulated same-origin Supabase server handled temporary password sign-in, profile selection, library reads and logout. The legacy profile selected Jade locally. [Legacy tests](../tests/Nuvio.Tests/Accounts/LegacyAccountTests.cs) cover PINs, pagination, identity checks and session cleanup. |
| Appearance and search | An offline guest selected all 12 themes in the picker and saved Gold. A separate guest saved Arctic Blue and pure black. Opening a search result with recording enabled stored the query. Restart restored it. Clearing recent searches removed it. The same profile saved audio and subtitle choices. |
| Language preferences | [Rendered-frame tests](../tests/Nuvio.Tests/Player/TrackLanguageTests.cs) verified regional subtitle fallback, device language and disabled subtitles. |
| Profile copy | Imported the [synthetic slot 2 workspace](migration.md), checked the episode resume point in WinUI, edited library order and exported it. Rollback recovered all three input hashes. |

The [profile sync service](../src/Nuvio.Application/Accounts/ProfileSyncService.cs) loads settings, effective add-on and repository lists, then library and history. A failure in one resource leaves the others available. **Settings → Profile → Sync now** reconciles snapshots. [History tests](../tests/Nuvio.Tests/Playback/HistorySyncTests.cs) cover independent cursors, interrupted uploads, retries and stale acknowledgements. The client skips superseded edits and changes already confirmed by the server. [Settings tests](../tests/Nuvio.Tests/Accounts/NativeSettingsSyncTests.cs) cover validation, preserving unknown fields and checking for external edits before replacing the WinUI preferences document.

#### Earlier stage 3 checks

Windows x64 Release builds at `13c4de0` and `9c0d468` passed locked restore, 257 tests and 28 publish checks including the libmpv hash. Published WinUI runs at 150% scale used isolated local data, a synthetic native API and a loopback add-on. The second build repeated the partial refresh and profile screen checks after a visual adjustment.

| Journey | Observed result |
| --- | --- |
| Profiles | Created a secondary profile and renamed it. [Account tests](../tests/Nuvio.Tests/Accounts/ProfileManagementTests.cs) also cover PIN changes, deletion, artwork and stale selections. |
| Two clients | A library upload returned HTTP 503. The title stayed saved on client A. After restart A retried successfully. Client B used a separate sign-in, read the title and removed it. A picked up the removal on its next launch. Its add-on still offered the title. |
| Partial refresh | The first delta request returned HTTP 503 after a successful snapshot. Home showed the committed snapshot with a warning. Manual sync fetched current rows and displayed the corrected title. |
| Playback history | A paused guest video reopened at 00:17. Hiding and restoring the title, then marking it watched and undoing the mark, preserved that position. Marking season 1 episode 2 affected only that episode. |
| Settings | Continue Watching visibility and fullscreen playback persisted after restart. Restoring defaults also persisted. [Transfer tests](../tests/Nuvio.Tests/Settings/SettingsTransferTests.cs) cover JSON validation and recovery. |

The [library service tests](../tests/Nuvio.Tests/Library/SavedLibraryServiceTests.cs) exercise 501 edits, stale acknowledgements, cancellation and interrupted uploads. Uploads split on HTTP 413 down to a single title. An oversized single title remains pending. Native snapshot and delta responses are bounded at 64 MiB. [Query measurements](library-performance.md) cover ordering, latency and allocation at 1,000 and 10,000 inputs. Whole-app timings remain open.

#### Stage 3 exit evidence

The four [checklist rows](rewrite-checklist.md) use the published x64 fixture and the pinned Kotlin 0.1.44-beta components. Native comparisons used API `1d6b9d1` with fresh PostgreSQL databases. The two clients were independently signed in on the same Windows host.

| Area | Implementation and regression test | Result |
| --- | --- | --- |
| Library | `574b527`, `aa776e1`, `b657bc4` · [saved titles](../tests/Nuvio.Tests/Library/SavedLibraryServiceTests.cs) · [offline return](../tests/Nuvio.Tests/Migration/LibraryMigrationTests.cs) | [All 110,000 ordered IDs](library-performance.md) matched the Kotlin results. Both clients reconciled additions and removals across a 500-item boundary. [Kotlin storage](library-return.md) reopened the edited copy with queued operations, lists and cursor intact. |
| Watched | `a5e64d6`, `5b57d97`, `10d21ea` · [stream restart](../tests/Nuvio.Tests/Player/StreamPlaybackJourneyTests.cs) · [manual edits](../tests/Nuvio.Tests/Migration/WatchedMigrationTests.cs) | The [interrupted run](#interrupted-synchronization) counted 501 completions once each despite a lost acknowledgement. Unmarking removed only the selected episode. [Kotlin and WinUI](cross-release.md) agreed on the mark and its deletion after restart. |
| Watching | `b7e9c56`, `920fb84` · [Next Up](../tests/Nuvio.Tests/Library/NextUpResolverTests.cs) · [resume](../tests/Nuvio.Tests/Playback/ResumePromptTests.cs) | Client B restored a hidden premiere, opened the S1 E1 source chooser and marked it watched. The server held one mark and no dismissal. [Episode art and launch tests](artwork-checks.md) covered blur, cancellation, the next episode, ignored range requests and intentional rewinds. |
| Settings | `2d89e76`, `49f9adc`, `e177f81` · [transfers](../tests/Nuvio.Tests/Settings/SettingsTransferTests.cs) · [actual track choices](../tests/Nuvio.Tests/Player/TrackLanguageTests.cs) | The guest exported 23 fields with the Windows file picker, cancelled one preview, applied the next and restored defaults. [Packaged Kotlin storage](migration.md#compatibility-evidence) read all 19 mapped fields. Client B received original audio, Czech fallback, forced captions, Catalan fallback and the disabled forced switch from client A. |

The [native recovery runner](sync-recovery.md) reproduced delayed inserts and deletes for saved titles and progress. The first sync on reopening recovered both inserts. The first request after 30 minutes recovered the deletes without losing pending edits. A competing settings edit before upload merged in one write. A failed confirmation after upload kept the edit pending. Switching accounts, deleting a profile, reassigning its slot and deleting the account all prevented stale uploads in the tested sequences.

[Legacy discovery v1](legacy-server.md) passed a separate deployment check with two profiles, both PIN outcomes, an empty library, 101 titles across two pages and logout. The real server uses `profile_id` for library slots. The client checks that field and `profile_index` when present.

The [visual comparison](reference/kotlin-stage3.md) uses packaged Kotlin components with synthetic data. [69 render checks](reference/profile-sizes.md) exercised the picker, settings, Home and three continuation layouts at 100%, 150% and 200% XAML scale. The updated picker aligns the heading and badges. Wide shows percentage watched below the progress bar. Poster presents movie titles without an extra type label. Settings retains a single WinUI dialog with a desktop sidebar. All themes, avatars and backgrounds remain available to everyone.

#### Compatibility limits

- The native server accepts a profile slot without an atomic owner check and replaces preferences without a conditional write. [Ownership checks](../tests/Nuvio.Tests/Accounts/NativeLibrarySyncTests.cs) and read-back reduce the risk. A change between validation and the write can still race. Snapshot repair runs on demand.
- [Generated key collisions](cross-release.md#key-collisions-and-batch-boundaries) can replace another identity on the server. The older client can also retain a padded key until a fresh snapshot. WinUI refuses conflicting operations and preserves the pending edit. Keep migrated guests offline and sign into native accounts separately. Discovery v1 supports read-only library access. Exact replay counts stay local and Next Up dismissals sync between WinUI clients.
- [Stage 4](stage4.md) keeps provider credentials local and native provider lists read-only. Only [specific public redirects](artwork-checks.md#stage-4-follow-up) are supported for catalogs and artwork. Stage 5 covers Flyleaf, playback controls and remaining device checks. The scale harness did not move windows between physical monitors. Full-window visual parity, including the profile editor and native dialog chrome, remains a release check.

### Playback journey checks

Verified the code at `1d7974e` on Windows x64 build 26300 at 150% display scale. A clean local clone passed Git LFS verification, locked restore, Release build, 168 tests and all 26 publish file checks, including the pinned libmpv hash. This used the local SDK and package cache. The hosted Windows runner remains a separate check.

With the published app, the [150-second local fixture](../tests/Nuvio.Tests/Fixtures/resume.mp4) and a fresh guest profile, pausing wrote the 00:18 checkpoint before window close. The timestamp remained unchanged while paused. Relaunching with `--guest` showed 00:18 in Details. A second seek advanced it to 00:34.

The self-contained x64 preview passed guest access, catalog search, details, playback, seek, close, restart and resume. The [local playback test](../tests/Nuvio.Tests/Player/LocalPlaybackJourneyTests.cs) checks profile isolation, one watch after repeated end notifications, and partial replay after restart. The [streamed libmpv test](../tests/Nuvio.Tests/Player/StreamPlaybackJourneyTests.cs) resumes at 62 seconds despite a changed episode ID and media URL, seeks to 85 seconds and checks the completed record. The [visual comparison](reference/README.md) records where the builds differ.

Isolated WinUI runs used a synthetic native API and a separate loopback add-on. A remembered account opened a PIN-protected profile, selected season 1 episode 2, played a direct source and closed. On restart the client rotated the credential, required the PIN again, reused the cached shelves and requested fresh metadata and streams. Details offered 00:16. A second seek advanced the same checkpoint to 00:32. The third launch stayed signed out. A separate locked-file run showed the deletion warning and recovered through **Forget sign-in**.

These checks cover the stage 2 path on this Windows installation. See the [deployment results](#stage-3-exit-evidence) for accounts and sync. Hardware checks remain open. Keep the broader feature rows open until their individual acceptance checks pass.

## Sources of truth

| Pinned source | Use |
| --- | --- |
| [Desktop `ad7db437e`](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/ARCHITECTURE.md) | Windows behavior, visual design, storage formats and feature tests. Preserve independent Home rows, dual subtitles and download recovery. |
| [Rust core `8bcee0e`](https://github.com/yilmazcabuk/nuvio-core/blob/8bcee0ebf853a96df26ca6d71bb57fb09e8ef782/crates/domain/src/features/mod.rs) | Review all 35 domain areas and [34 application areas](https://github.com/yilmazcabuk/nuvio-core/blob/8bcee0ebf853a96df26ca6d71bb57fb09e8ef782/crates/application/src/features/mod.rs) for additional regression tests. The [Kotlin startup probe](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/desktopMain/kotlin/com/nuvio/app/Main.kt#L189) reads the optional DLL version. Port useful behavior directly to C#. |
| [API `1d6b9d1`](https://github.com/yilmazcabuk/nuvio-api/blob/1d6b9d1f94fb75a673167765e3caf52d2ce46edd/crates/api/src/routes/discovery.rs) | Preserve discovery, [authentication](https://github.com/yilmazcabuk/nuvio-api/blob/1d6b9d1f94fb75a673167765e3caf52d2ce46edd/crates/api/src/routes/auth.rs), [sync](https://github.com/yilmazcabuk/nuvio-api/blob/1d6b9d1f94fb75a673167765e3caf52d2ce46edd/crates/api/src/routes/sync.rs) and [party](https://github.com/yilmazcabuk/nuvio-api/blob/1d6b9d1f94fb75a673167765e3caf52d2ce46edd/crates/api/src/routes/party.rs) contracts. Keep separate tests for the legacy Supabase transport. |

Only the comparison and migration work needs those repositories. A fresh build must use the files in this repository, including the pinned Git LFS media libraries, without a JVM, Gradle or a Rust toolchain.

## Architecture

| Project | Ownership |
| --- | --- |
| [Domain](../src/Nuvio.Domain/) | Pure rules, identities, value types and decisions. Keep platform services, I/O and serialization outside this project. |
| [Application](../src/Nuvio.Application/) | Use cases, ports, profile lifetimes, retries and cancellation. Depends on Domain. |
| [Infrastructure](../src/Nuvio.Infrastructure/) | Storage, caches, codecs, HTTP, streaming, WebSocket and provider adapters. |
| [Windows](../src/Nuvio.Windows/) | Window metrics, artwork access, tray, activation, DPAPI, display wake and operating system integration. |
| [Media](../src/Nuvio.Media/) | Host Flyleaf and FFmpeg, manage the composition swap chain, own native handles and release callbacks. Decode local speech and caption samples here. |
| [Desktop](../src/Nuvio.Desktop/) | WinUI 3 application, XAML, resources, view models, user input, navigation and service wiring. |

[Dependency tests](../tests/Nuvio.Tests/Architecture/DependencyTests.cs) enforce inward references. Run business tests against fake ports and injected clocks. Views dispatch visual changes on the UI thread. Workflows own writes and cancel obsolete requests. A playback session keeps its opening profile and media identity through the final callback, even if the viewer switches accounts.

## Milestones and exit criteria

| Stage | Deliverable | Evidence required to advance |
| --- | --- | --- |
| 0 · Baseline | Retain the original MSI and source revisions. Record screenshots, motion clips, design assets, synthetic profiles, protocol fixtures, media samples and timings. | Repeated reference runs establish normal variability. Reopen an isolated profile and resume offline in the old release. |
| 1 · Foundation | Build the C# projects, WinUI shell, populated Home shelves and player overlay. Prototype replacements for JVM-dependent integrations. | Launch a clean x64 build. Demonstrate focus, input and visual comparisons on Home and the player. Identify replacement risks for torrents, scripts and speech recognition. |
| 2 · Playback journey | Connect session restore, profile unlock, cached Home, details, source choice, playback and resume. | Complete the restart scenario offline and against a controlled online source. Verify one progress writer, correct episode identity and one watched event per completion. |
| 3 · Accounts and data | Complete profiles, settings, library, history and synchronization. | Reconcile two clients after interrupted batches, delayed acknowledgements and account switches. Round-trip copies of the same data through both releases. |
| 4 · Browsing and providers | Finish catalog, search, metadata, tracking, streams, transfers, watch parties and provider integrations. | Record matching behavior, error recovery, cancellation and applicable visual comparisons for every checklist row due at this stage. |
| 5 · Media and Windows | Replace libmpv with Flyleaf. Complete audio, subtitles, trailers, picture-in-picture, hardware options, accessibility and Windows services. Build a preview MSI. | Exercise the installed Flyleaf build against the player and display matrices. Verify plugin and media helpers on a system without Java. |
| 6 · Release | Test upgrade, rollback, uninstall and a second update. Keep the last compatible Kotlin installer available. | All 34 areas pass. A clean checkout builds the complete package. A clean Windows system runs it offline without development tools. |

## Visual acceptance

1. Match [tokens](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/core/ui/Tokens.kt), [typography and scale](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/core/ui/Theme.kt#L199-L203), [icons](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/core/ui/SolarIcons.kt) and [motion](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/core/ui/WindowsMotion.kt) in [WinUI resources](../src/Nuvio.Desktop/Theme.xaml). Preserve all three JetBrains Sans weights, themes, translations, splash animation and attribution. Apply display scaling once. The layout factor is `clamp(min(widthDp / 1280, heightDp / 820), 1, 1.18)` and the font factor is `1.08`.
2. Fix the artwork, clock, ordering, playback position and animation frame. Compare sign-in, profiles, Home, search, details, streams, library, calendar, downloads, settings, player and parties. Capture loading, empty, error, hover, focus and dialog states.
3. Use compact, normal, maximized, fullscreen and picture-in-picture windows at 100%, 150% and 200% scaling. Move between mixed-DPI monitors. Check long translations, right-to-left text, reduced motion, controller navigation, accessibility names, hit targets and scroll restoration.
4. Compare geometry, wrapping, colors, focus movement and timing on the same Windows image. Review image differences beside motion clips. Record any rasterization tolerance. Freeze video or mask only the moving picture. Keep controls and captions visible in comparisons.

## Player acceptance

**The Stage 5 preview uses Flyleaf.** Keep playback identity, preferences, resume, completion and sync in Domain and Application. Implement Flyleaf behind the [player ports](../src/Nuvio.Application/Player/) and retain the WinUI controls and styling. First prove local playback and streaming under the overlays, then compare seeks, track selection, frame pacing, CPU, memory and disposal against the preview. Preserve the previous measurements and test fixtures. Remove the libmpv adapter and binary from the release, replace the native payload checks and validate the Flyleaf dependencies and redistribution notices before packaging.

Use the [previous bridge](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/desktopMain/native/windows/player_bridge.cpp), [control styles](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/desktopMain/resources/player-ui/controls.css) and [interaction suite](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/desktopTest/player-ui/controls.test.cjs) as references. Recreate all 19 interactions in C# against native WinUI controls. Include touch reveal, seek preview, Space hold, focus, wheel routing and reduced motion. Check widths immediately above and below 768, 1024 and 1440 pixels and short windows.

Verify video, loading states, menus, captions, chat and gradients together during resize, fullscreen transitions, picture-in-picture and repeated open/close cycles. Block release on obscured controls, black frames, leaked handles or callbacks after disposal. Test local and streamed playback, dual subtitles, external tracks, fonts, delays, source fallback, next episode, external player handoff, display wake, tray controls and shutdown. Record A/V sync, dropped frames, HDR and supported RTX paths on applicable hardware. Keep untested combinations visible.

## Performance and safe migration

- Use identical machine, power settings, media and account fixtures. Repeat cold and warm runs. Record time to usable signed-in Home, first frame, seek latency, displayed frame pacing, library filtering at 1,000 and 10,000 items, process-tree CPU and memory, and installed and download sizes. Distinguish displayed frames from UI callbacks.
- Profile regressions outside baseline variation. Candidates include artwork decode size, unnecessary row reconstruction, duplicated catalog calls, idle player polling and checkpoint frequency. Keep each change only after repeating its benchmark, visual comparison and behavior tests. Preserve stable keys and cancel work that scrolls out of view.
- Test migration on copies taken after closing the original app. Preserve escaped properties, embedded JSON, scoped keys, protected sessions, pending edits, cursors and download checkpoints. Never share a writable profile or rotating refresh token between clients.
- Preserve discovery v1 for Supabase and discovery v2 advertising API `v1`. Keep collections, calendar, media server connections and provider credentials local on native servers. Verify each resource cursor separately and submit 501 changes across the [500-item limit](https://github.com/yilmazcabuk/nuvio-api/blob/1d6b9d1f94fb75a673167765e3caf52d2ce46edd/crates/domain/src/sync.rs#L150-L156).
- Preserve [opaque progress keys](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonTest/kotlin/com/nuvio/app/features/watchprogress/WatchProgressIdentityTest.kt) byte for byte locally. The [native API](https://github.com/yilmazcabuk/nuvio-api/blob/1d6b9d1f94fb75a673167765e3caf52d2ce46edd/crates/domain/src/sync.rs#L158-L170) trims keys and uses a different fallback for blank episode keys. Test aliases, whitespace, collisions and key-only deletes before enabling uploads from migrated profiles.

## Release decision

Package the verified publish directory with the [existing MSI upgrade identity](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/build.gradle.kts#L314). Upgrade from `0.1.44-beta` (MSI `1.1.44`) and the latest supported release. Rehearse recovery with pending edits intact. Stop rollout on lost data, duplicate writes, playback failure or unexplained visual changes.

Record the tested revision, machine, fixture, result and outstanding limitations for each [migration gate](rewrite-checklist.md). Keep the prior release available until the installed WinUI client passes those gates.
