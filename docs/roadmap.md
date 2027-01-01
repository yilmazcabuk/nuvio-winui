# Windows release checklist

Nuvio for Windows is a development preview. The release target is a self-contained Windows x64 MSI. Keep the [previous release and recovery installer](legacy-recovery.md) available until the upgrade and recovery paths have passed on the release candidate.

For each check, record the commit, installer hash, Windows build, hardware, fixture, result and any limitations. The linked guides contain commands and earlier measurements. Repeat the checks that depend on the final installer, services or hardware.

## Profiles and sync

- [ ] Close the original client and [migrate copies](migration.md) of guest and account profiles. Compare IDs, playback keys, watched state, settings, pending edits, cursors and transfer checkpoints. Never share a writable profile or rotating refresh token between clients.
- [ ] Rehearse [cross-release sync](cross-release.md) with disposable accounts. Check discovery v1 and v2, server aliases, per-resource cursors, conflicting changes, offline edits, retries and deletions. Submit 501 changes across the [500-item limit](https://github.com/yilmazcabuk/nuvio-api/blob/1d6b9d1f94fb75a673167765e3caf52d2ce46edd/crates/domain/src/sync.rs#L150-L156).
- [ ] Verify [opaque progress keys](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonTest/kotlin/com/nuvio/app/features/watchprogress/WatchProgressIdentityTest.kt) byte for byte locally. The [native API](https://github.com/yilmazcabuk/nuvio-api/blob/1d6b9d1f94fb75a673167765e3caf52d2ce46edd/crates/domain/src/sync.rs#L158-L170) trims keys and handles blank episode keys differently. Test whitespace, collisions, aliases and key-only deletes before enabling uploads from migrated profiles.
- [ ] Exercise live catalogs, byte-range streams, provider authentication, transfers and [multi-client watch parties](party.md). Check cancellation, reconnects, late responses and [recovery after partial writes](sync-recovery.md). Verify account isolation and keep local paths and provider credentials off the server.

## Visual acceptance

- [ ] Compare [production screens](reference/README.md) with the [design system](design-system.md) using fixed artwork and playback positions. Check loading, empty, error and populated states, focus order and returning from child views.
- [ ] Run the [native interaction and dialog checks](design-checks.md). Inspect compact, maximized, fullscreen and picture-in-picture windows at 100%, 150% and 200% scaling. Include long translations, right-to-left layouts, text scaling, high contrast, reduced motion and a live screen reader.
- [ ] Test keyboard, mouse, touch and gamepad input. Move between mixed-DPI monitors, disconnect one, then restore the window and check the title bar, tray and focus.

## Player acceptance

- [ ] Verify the [installed player](player-controls.md) with local and remote media, multiple audio tracks, dual captions, seeking, resume, completion, external player selection and cancellation. Check audio sync, overlays and cleanup through repeated open, resize, fullscreen and exit cycles.
- [ ] Measure [display timing](display-timing.md), hardware decode, real HDR output, SDR fallback, enhancement quality and recovery after display changes and sleep. Check display wake and handle counts.
- [ ] Compare cold and warm launches, signed-in Home readiness, [first frame and seek latency](player-performance.md), idle resource use and [filtering 1,000 and 10,000 titles](library-performance.md). Use the same machine, power settings, media and account fixtures across runs.

## Installation and updates

- [ ] Follow the [disconnected Windows exercise](windows-installer.md#actual-installation-on-disposable-systems) on a clean machine without developer tools. Test guest startup, playback, resume and [offline helpers](offline-helpers.md). Review the Windows Desktop dependencies Flyleaf ships alongside the WinUI 3 interface.
- [ ] Check clean installation, repair, failed upgrade, rollback to working Kotlin playback, direct upgrade from 0.1.44-beta, a second WinUI upgrade and uninstall. The MSI shares the previous upgrade identity. Use the unpackaged preview for side-by-side testing.
- [ ] Test [Windows integration](windows-integration.md) with live Discord, shortcuts, tray actions, crash reporting and actual default routing for `nuvio://` and `stremio://` while closed, running and minimized.
- [ ] Inspect the published files and logs for secrets. Check provider configuration, redirects, notices, licenses and permission to redistribute fonts and marks.
- [ ] Rehearse [two signed releases](updates.md) on the configured public feed. Verify the signing identity, channel, checksum, rejection of unrelated or invalid assets, cancellation, pending writes and restart with the expected version.
