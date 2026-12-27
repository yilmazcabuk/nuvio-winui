# Nuvio for Windows rewrite roadmap

**Rebuild the complete Windows client in C# and WinUI 3 while preserving how Nuvio looks and behaves.** Keep the client core, Windows adapters, native playback integration, views and tests in [one .NET solution](../Nuvio.slnx) in `nuvio-winui`. Optimize where measurements expose a problem. Keep the existing API independently deployed.

The release target is one self-contained Windows x64 MSI. The Kotlin release remains the reference and recovery option until the [35-area checklist](rewrite-checklist.md) passes.

## Where the preview stands

- [Sign-in](../src/Nuvio.Desktop/Accounts/SignInView.xaml) and the [profile picker](../src/Nuvio.Desktop/Profiles/ProfilePicker.xaml) have WinUI implementations. The [account workflow](../src/Nuvio.Application/Accounts/AccountService.cs) covers native sign-in, device codes, profile selection, PIN verification and library reads. [Contract tests](../tests/Nuvio.Tests/Accounts/NativeAccountTests.cs) use controlled responses. Persistent sessions, production server compatibility and full sync remain open.
- [Local library](../src/Nuvio.Application/Library/BrowseLibrary.cs) and [playback](../src/Nuvio.Application/Playback/PlaybackCoordinator.cs) code support file references, per-profile checkpoints and resume. [libmpv tests](../tests/Nuvio.Tests/Player/MpvPlayerTests.cs) exercise rendering and transport. The preview stores its own JSON files. Importing or modifying existing user profiles requires the compatibility checks below.
- The [reference captures](reference/README.md) cover Kotlin sign-in and guest Home at 150% scale. The [offline catalog](../tests/VisualFixtures/films.json) supplies ten titles for repeatable comparisons. It does not exercise live add-ons or establish visual parity.
- [Windows CI](../.github/workflows/windows-ci.yml) defines locked restore, Release build, headless tests, self-contained publish and payload inspection. Interactive comparisons, installer testing and rollback remain separate release gates.

### First end-to-end checks

The first self-contained x64 preview passed local launch, guest access, catalog search, details, playback, seek, window close, restart and resume. The [playback integration test](../tests/Nuvio.Tests/Player/LocalPlaybackJourneyTests.cs) also opens a separate profile, checks the final seek against a fresh player and verifies completion. The [visual comparison](reference/README.md) records where the two builds differ.

Isolated UI checks against a loopback mock covered password and device-link sign-in, PIN rejection, successful unlock, a library read and sign-out. Repeat the journey with an unavailable drive, interrupted storage, a controlled streaming source and a real server before accepting the corresponding milestones.

## Sources of truth

| Pinned source | Use |
| --- | --- |
| [Desktop `ad7db437e`](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/ARCHITECTURE.md) | Windows behavior, visual design, storage formats and feature tests. Preserve [membership](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/application/src/commonTest/kotlin/com/nuvio/app/features/membership/MembershipWorkflowsTest.kt), independent Home rows, dual subtitles and download recovery. |
| [Rust core `8bcee0e`](https://github.com/yilmazcabuk/nuvio-core/blob/8bcee0ebf853a96df26ca6d71bb57fb09e8ef782/crates/domain/src/features/mod.rs) | Review all 35 domain areas and [34 application areas](https://github.com/yilmazcabuk/nuvio-core/blob/8bcee0ebf853a96df26ca6d71bb57fb09e8ef782/crates/application/src/features/mod.rs) for additional regression tests. The [Kotlin startup probe](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/desktopMain/kotlin/com/nuvio/app/Main.kt#L189) reads the optional DLL version. Port useful behavior directly to C#. |
| [API `1d6b9d1`](https://github.com/yilmazcabuk/nuvio-api/blob/1d6b9d1f94fb75a673167765e3caf52d2ce46edd/crates/api/src/routes/discovery.rs) | Preserve discovery, [authentication](https://github.com/yilmazcabuk/nuvio-api/blob/1d6b9d1f94fb75a673167765e3caf52d2ce46edd/crates/api/src/routes/auth.rs), [sync](https://github.com/yilmazcabuk/nuvio-api/blob/1d6b9d1f94fb75a673167765e3caf52d2ce46edd/crates/api/src/routes/sync.rs) and [party](https://github.com/yilmazcabuk/nuvio-api/blob/1d6b9d1f94fb75a673167765e3caf52d2ce46edd/crates/api/src/routes/party.rs) contracts. Keep separate tests for the legacy Supabase transport. |

Only the comparison and migration work needs those repositories. A fresh build must use the files in this repository, including the pinned Git LFS media binary, without a JVM, Gradle or a Rust toolchain.

## Architecture

| Project | Ownership |
| --- | --- |
| [Domain](../src/Nuvio.Domain/) | Pure rules, identities, value types and decisions. Keep platform services, I/O and serialization outside this project. |
| [Application](../src/Nuvio.Application/) | Use cases, ports, profile lifetimes, retries and cancellation. Depends on Domain. |
| [Infrastructure](../src/Nuvio.Infrastructure/) | Storage, caches, codecs, HTTP, streaming, WebSocket and provider adapters. |
| [Windows](../src/Nuvio.Windows/) | Window metrics, artwork access, tray, activation, DPAPI, display wake and operating system integration. |
| [Media](../src/Nuvio.Media/) | C# adapters for libmpv and media helpers. Own native handles, rendering buffers and callback teardown. |
| [Desktop](../src/Nuvio.Desktop/) | WinUI 3 application, XAML, resources, view models, user input, navigation and service wiring. |

[Dependency tests](../tests/Nuvio.Tests/Architecture/DependencyTests.cs) enforce inward references. Run business tests against fake ports and injected clocks. Views dispatch visual changes on the UI thread. Workflows own writes and cancel obsolete requests. A playback session keeps its opening profile and media identity through the final callback, even if the viewer switches accounts.

## Milestones and exit criteria

| Stage | Deliverable | Evidence required to advance |
| --- | --- | --- |
| 0 · Baseline | Retain the original MSI and source revisions. Record screenshots, motion clips, design assets, synthetic profiles, protocol fixtures, media samples and timings. | Repeated reference runs establish normal variability. Reopen an isolated profile and resume offline in the old release. |
| 1 · Foundation | Build the C# projects, WinUI shell, populated Home shelves and player overlay. Prototype replacements for JVM-dependent integrations. | Launch a clean x64 build. Demonstrate focus, input and visual comparisons on Home and the player. Identify replacement risks for torrents, scripts and speech recognition. |
| 2 · Playback journey | Connect session restore, profile unlock, cached Home, details, source choice, playback and resume. | Complete the restart scenario offline and against a controlled online source. Verify one progress writer, correct episode identity and one watched event per completion. |
| 3 · Accounts and data | Complete profiles, membership, settings, library, history and synchronization. | Reconcile two clients after interrupted batches, delayed acknowledgements and account switches. Round-trip copies of the same data through both releases. |
| 4 · Browsing and providers | Finish catalog, search, metadata, tracking, streams, transfers, watch parties and provider integrations. | Record matching behavior, error recovery, cancellation and applicable visual comparisons for every checklist row due at this stage. |
| 5 · Media and Windows | Complete audio, subtitles, trailers, picture-in-picture, hardware options, accessibility and Windows services. Build a preview MSI. | Exercise the installed preview against the player and display matrices. Verify plugin and media helpers on a system without Java. |
| 6 · Release | Test upgrade, rollback, uninstall and a second update. Keep the last compatible Kotlin installer available. | All 35 areas pass. A clean checkout builds the complete package. A clean Windows system runs it offline without development tools. |

## Visual acceptance

1. Match [tokens](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/core/ui/Tokens.kt), [typography and scale](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/core/ui/Theme.kt#L199-L203), [icons](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/core/ui/SolarIcons.kt) and [motion](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/core/ui/WindowsMotion.kt) in [WinUI resources](../src/Nuvio.Desktop/Theme.xaml). Preserve all three JetBrains Sans weights, themes, translations, splash animation and attribution. Apply display scaling once. The layout factor is `clamp(min(widthDp / 1280, heightDp / 820), 1, 1.18)` and the font factor is `1.08`.
2. Fix the artwork, clock, ordering, playback position and animation frame. Compare sign-in, profiles, Home, search, details, streams, library, calendar, downloads, settings, player and parties. Capture loading, empty, error, hover, focus and dialog states.
3. Use compact, normal, maximized, fullscreen and picture-in-picture windows at 100%, 150% and 200% scaling. Move between mixed-DPI monitors. Check long translations, right-to-left text, reduced motion, controller navigation, accessibility names, hit targets and scroll restoration.
4. Compare geometry, wrapping, colors, focus movement and timing on the same Windows image. Review image differences beside motion clips. Record any rasterization tolerance. Freeze video or mask only the moving picture. Keep controls and captions visible in comparisons.

## Player acceptance

Use the [previous bridge](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/desktopMain/native/windows/player_bridge.cpp), [control styles](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/desktopMain/resources/player-ui/controls.css) and [interaction suite](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/desktopTest/player-ui/controls.test.cjs) as references. Recreate all 19 interactions in C# against native WinUI controls. Include touch reveal, seek preview, Space hold, focus, wheel routing and reduced motion. Check widths immediately above and below 768, 1024 and 1440 pixels and short windows.

Verify video, loading states, menus, captions, chat and gradients together during resize, fullscreen transitions, picture-in-picture and repeated open/close cycles. Block release on obscured controls, black frames, leaked handles or callbacks after disposal. Test local and streamed playback, dual subtitles, external tracks, fonts, delays, source fallback, next episode, external player handoff, display wake, tray controls and shutdown. Record A/V sync, dropped frames, HDR and supported RTX paths on applicable hardware. Keep untested combinations visible.

## Performance and safe migration

- Use identical machine, power settings, media and account fixtures. Repeat cold and warm runs. Record time to usable signed-in Home, first frame, seek latency, displayed frame pacing, library filtering at 1,000 and 10,000 items, process-tree CPU and memory, and installed and download sizes. Distinguish displayed frames from UI callbacks.
- Profile regressions outside baseline variation. Candidates include artwork decode size, unnecessary row reconstruction, duplicated catalog calls, idle player polling and checkpoint frequency. Keep each change only after repeating its benchmark, visual comparison and behavior tests. Preserve stable keys and cancel work that scrolls out of view.
- Test migration on copies taken after closing the original app. Preserve escaped properties, embedded JSON, scoped keys, protected sessions, pending edits, cursors and download checkpoints. Never share a writable profile or rotating refresh token between clients.
- Preserve discovery v1 for Supabase and discovery v2 advertising API `v1`. Keep collections, calendar, media server connections and provider credentials local on native servers. Verify each resource cursor separately and submit 501 changes across the [500-item limit](https://github.com/yilmazcabuk/nuvio-api/blob/1d6b9d1f94fb75a673167765e3caf52d2ce46edd/crates/domain/src/sync.rs#L150-L156).
- Preserve [opaque progress keys](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonTest/kotlin/com/nuvio/app/features/watchprogress/WatchProgressIdentityTest.kt) byte for byte locally. The [native API](https://github.com/yilmazcabuk/nuvio-api/blob/1d6b9d1f94fb75a673167765e3caf52d2ce46edd/crates/domain/src/sync.rs#L158-L170) trims keys and uses a different fallback for blank episode keys. Test aliases, whitespace, collisions and key-only deletes before enabling sync.

## Release decision

Package the verified publish directory with the [existing MSI upgrade identity](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/build.gradle.kts#L314). Upgrade from `0.1.44-beta` (MSI `1.1.44`) and the latest supported release. Rehearse recovery with pending edits intact. Stop rollout on lost data, duplicate writes, playback failure or unexplained visual changes.

Record the tested revision, machine, fixture, result and outstanding limitations for each [migration gate](rewrite-checklist.md). Keep the prior release available until the installed WinUI client passes those gates.
