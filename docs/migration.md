# Rehearse a Kotlin profile migration

The Windows tool reads a **separate, offline copy** of up to eight Kotlin preference files. It creates a guest workspace for one profile slot, allows a limited return trip to Kotlin format, and can recover the original files byte for byte. The tool never signs in, contacts a service or schedules uploads. Launch WinUI with `--profile-copy` to open an imported workspace as an isolated guest.

Use synthetic data for rehearsals. Keep any copies with personal data private and outside synced folders. Never point the tool at a running app, publish these files as build artifacts, or replace a live profile with its output.

## Run a synthetic round trip

Follow the [Release build and publish steps](../README.md#build-on-windows-x64) and close the preview. Use PowerShell from the repository root. Combine the [library and playback fixtures](../tests/Nuvio.Tests/Migration/Fixtures) with the [personalization and watched fixtures](../tests/Nuvio.Tests/Migration/PreferenceFixtures). Slot 2 has two saved titles and three guest history entries. The film and S3 E3 are watched. S3 E4 resumes at 35 seconds. The guest uses title sorting, Wide cards, Arctic Blue and a pure black background. Its preferred audio is Brazilian Portuguese and its preferred subtitles are Traditional Chinese.

```powershell
$tool = 'tools/ProfileMigration/bin/Release/net11.0/ProfileMigration.dll'
$run = (New-Item -ItemType Directory -Path "artifacts/profile-migration/demo-$([guid]::NewGuid())").FullName
$source = (New-Item -ItemType Directory -Path "$run/input").FullName
foreach ($set in 'Fixtures', 'PreferenceFixtures') {
    Get-ChildItem -LiteralPath "tests/Nuvio.Tests/Migration/$set" -File -Filter '*.properties' |
        Copy-Item -Destination $source
}
dotnet $tool inspect $source 2
dotnet $tool import $source 2 "$run/work"

# Choose Settings → Home → Continue Watching → Poster, then Save.
# In Library, open the sort menu (Title A–Z), select Oldest added and close the window.
& ./artifacts/win-x64/Nuvio.Desktop.exe --profile-copy "$run/work" | Out-Null
if ($LASTEXITCODE) { throw 'Preview exited unexpectedly' }

dotnet $tool export "$run/work" "$run/returned"
dotnet $tool inspect "$run/returned" 2
dotnet $tool rollback "$run/work" "$run/original"

foreach ($file in Get-ChildItem -LiteralPath $source -File -Filter '*.properties') {
    $recovered = Join-Path "$run/original" $file.Name
    if ((Get-FileHash $file.FullName).Hash -ne (Get-FileHash $recovered).Hash) {
        throw 'Recovered file differs from the input'
    }
}
```

WinUI validates the protected backup and the guest stores before opening the workspace. A library cursor or pending server changes prevent opening it. The selected slot does not inherit a sign-in. The returned copy should report `ADDED_ASC` with the same counts. Rollback uses only the workspace backup, so it also works after a damaged guest edit. An unreadable backup stops both export and rollback. Keep the source copy intact.

## What moves

The tool selects one slot from 1 through 6. Missing stores are allowed when at least one supported key exists for that slot. It reads Java properties as Latin-1 with escaped separators, whitespace, UTF-16 escapes, continuation lines and last-key-wins semantics. The first five stores use JSON payloads. The remaining stores use individual keys.

| Kotlin file | Key for slot N | Guest data |
| --- | --- | --- |
| `nuvio_library_display_settings.properties` | `library_display_settings_payload_N` | Library order in `settings.json`. Supports `DEFAULT`, `TITLE_ASC`, `TITLE_DESC`, `ADDED_ASC` and `ADDED_DESC`. Other orders display as default and survive untouched exports. |
| `nuvio_library.properties` | `library_N` | Movie and series IDs, names, types, saved timestamps, descriptions, release info, genres, poster shape and rating in `saved-library-N.bin`. No pending revisions or sync cursor. |
| `nuvio_watch_progress.properties` | `watch_progress_N` | Movie or numbered episode identity, title, progress key, position, duration, timestamp, percentage and completion in `playback-N.json`. The guest treats `trakt_history` and `trakt_show_progress` as history only. |
| `nuvio_watched.properties` | `watched_N` | [First-party watched items][watched] for movies and individual episodes. The guest combines these with matching checkpoints in `playback-N.json`. Export can add or remove individual marks for the selected slot. |
| `nuvio_continue_watching_preferences.properties` | `continue_watching_preferences_N` | [Continue Watching][watching] visibility, Card/Wide/Poster style, ordering, click action, furthest episode preference, unaired episodes, episode thumbnails, Next Up blur, premieres and the resume prompt at launch. |
| `nuvio_theme_settings.properties` | `selected_theme_N`, `amoled_enabled_N`, `desktop_navigation_layout_N` | [Theme, pure black background and desktop navigation][theme]. WinUI uses the top bar when no layout is saved. The sidebar setting takes effect at 768 logical pixels and above. Custom color data stays in the Kotlin copy. |
| `nuvio_search_history.properties` | `recent_searches_enabled_N` | [Remember recent searches][search] toggle only. Neither client receives the other client's query text. |
| `nuvio_player_settings.properties` | `preferred_audio_language_N`, `preferred_subtitle_language_N`, `secondary_preferred_audio_language_N`, `secondary_preferred_subtitle_language_N`, `subtitle_use_forced_subtitles_N` | [Preferred and secondary languages][player], original audio, forced captions and the forced-subtitle switch. Regional codes such as `pt-br` become `pt-BR` in WinUI. The fixture uses Turkish as its secondary audio language. API keys stay in the Kotlin copy. |

Missing preferences use WinUI defaults. Unsupported choices such as custom colors or unknown language codes retain their source values unless you change that specific field. The original [Next Up dismissal set][dismissals] identifies entire series. WinUI tracks individual episodes. Each client keeps its own dismissals.

An absent secondary language means **None**. Clearing a fallback removes all definitions of that slot's key, including escaped duplicates, so an older value cannot reappear. If the last supported key in a minimal copy was a fallback, export records the device audio default to keep the slot readable. [Preference tests](../tests/Nuvio.Tests/Migration/PreferenceMigrationTests.cs) check these cases.

The three optional flags follow the Kotlin defaults. `blur_continue_watching_next_up` defaults to false. Both `show_premieres_in_cw` and `showResumePromptOnLaunch` default to true. The personalization fixture reverses all three so you can verify that explicit choices survive a round trip.

Opaque progress keys retain their whitespace and escapes. A missing or blank key falls back to the parent ID, plus `_s{season}e{episode}` for an episode. Normal guest completion rules apply. The tool rejects duplicate IDs or progress keys and incompatible episode identities. It omits provider, stream and artwork URL fields. Profile inspection, import, export and rollback never open separate account, token, PIN or provider stores.

### How watched marks affect resume

Each [watched mark][mark] matches a checkpoint by content ID and, for episodes, season and episode number. A mark at or after a partial checkpoint suppresses resume but preserves the original timestamp, position, video ID and opaque key. A newer partial replay remains resumable. A standalone mark has no duration or position. An overlapping completion and mark count once. Kotlin does not supply an exact lifetime play count.

The tool rejects ambiguous aliases and generated keys that collide with another title. Provider histories, whole-series markers, sibling aliases, tracker URLs, cursors and pending watched changes remain in the source copy. The guest receives no pending writes.

### Returning guest changes

**A manual mark keeps the original checkpoint intact.** Export copies the guest's recorded mark time, title and video ID into the selected watched list. If needed it creates the missing watched file or slot. Clearing a clean first-party mark reveals its underlying partial checkpoint. Clearing a standalone mark removes the entry entirely. The guest keeps its local undo information. A replay can update an eligible existing checkpoint without modifying the separate watched file.

Export checks [Kotlin's watched aliases][aliases] and refuses conflicting pending changes, whole-series or sibling overlays, and deletions that would discard extra metadata. It also stops if a change would copy protected title data into a plaintext mark, alter an automatic completion, combine a checkpoint edit with a manual mark, require a new checkpoint or guess a timestamp. A failed export leaves the destination absent and the protected backup available for rollback.

[Saved-library changes](library-return.md) can add a movie or series with portable metadata or remove a clean title. A pending deletion hides the corresponding row unless the same key also has a pending upsert. The stored row survives. Export rejects changes that collide with pending edits, overwrite the same ID or delete extra metadata or list membership. Runtime, URLs, original language and status stay local for new items.

Export patches the supported preferences you changed and playback timing or completion on existing eligible rows. If a preference was missing, the tool creates only the needed store and key. Export refuses changed playback identities, edits to dirty or history-only rows, and unsupported manual watch changes. Guest-only fields such as play counts, title metadata edits and other settings stay in the workspace. Unknown JSON fields, versions, sets, other slots, pending operations and cursors remain in the Kotlin copy. Export never enqueues a sync change. An unchanged export preserves the original file bytes.

## Protected preferences

Kotlin's [desktop storage][storage] applies [current-user DPAPI][protector] to sensitive keys. It normally writes the mapped JSON payloads and individual choices as plain text. Sensitive sibling keys, including old plaintext values, stay opaque. They are preserved in the protected original and returned copies, never mapped to the guest.

The CLI also accepts the five selected JSON payloads wrapped in `enc:dpapi:v1:` plus Base64. It uses Windows current-user DPAPI without optional entropy and reads the decrypted bytes as UTF-8 JSON. Protected inputs must contain the expected `sort_option`, `items`, `entries` or a recognized Continue Watching field. An edited protected payload stays protected. Export reads it back before publication. Invalid protection and unexpected encrypted individual choices stop the operation without a plaintext fallback. Untouched payloads retain their original bytes. This wrapper support does not change which keys the Kotlin client itself decrypts.

Account and device state stays out of the guest. Profile identifiers, avatars, cached PINs, client IDs, provider credentials, per-video subtitle URLs and unscoped launch hints belong to the original installation. A signed-in [cross-release check](cross-release.md) used independent authentication for each client.

## Separate session recovery rehearsal

Run this optional exercise with a **synthetic marker only** in PowerShell 7 on Windows. No login or server is needed. Each command creates a new sibling directory. The digest in this example is for the exact UTF-8 string `https://fixture.invalid/v1/`, including the trailing slash.

```powershell
$tool = 'tools/ProfileMigration/bin/Debug/net11.0/ProfileMigration.dll'
dotnet build tools/ProfileMigration/ProfileMigration.csproj -c Debug
$trial = [IO.Directory]::CreateTempSubdirectory('nuvio-rehearsal-').FullName
$copy = (New-Item -ItemType Directory -Path "$trial/copy").FullName
$backend = 'https://fixture.invalid/v1/'
$name = 'session-fd5565d8ea86bb752f5fe3c6da380b40a22fe8171f90a4f39fcdb9d49806f6ad'
$bytes = [Text.Encoding]::UTF8.GetBytes('synthetic marker')
$sealed = [Security.Cryptography.ProtectedData]::Protect($bytes, $null, [Security.Cryptography.DataProtectionScope]::CurrentUser)
[IO.File]::WriteAllBytes("$copy/$name", $sealed)
dotnet $tool backup-session $copy $backend "$trial/archive"
if ($LASTEXITCODE) { throw 'Backup failed' }
dotnet $tool rollback-session "$trial/archive" $backend "$trial/recovered"
if ($LASTEXITCODE) { throw 'Recovery failed' }
if ((Get-FileHash "$copy/$name").Hash -ne (Get-FileHash "$trial/recovered/$name").Hash) {
    throw 'Encrypted bytes differ'
}
```

The [Kotlin session filename][sessions] is `session-` followed by the lowercase SHA-256 digest of the exact backend URL. URL case, paths and trailing slashes matter. Supply HTTPS or loopback HTTP without credentials, query or fragment. The command reads only that file, with a 1 MiB limit. It seals the encrypted bytes again in a separate `session-copy.bin` bound to that name and Windows user. The tool verifies DPAPI readability, clears the temporary plaintext bytes and never parses a token. A wrong backend, unreadable session or damaged archive prevents publication.

Rollback writes only the original ciphertext to a fresh folder. **Sign in again in each client.** No command restores a login, verifies token validity, refreshes a session or shares rotating credentials. Keep the archive and recovered files away from both live clients.

## Recovery and privacy

- The workspace holds `profile/` and a Windows current-user DPAPI backup named `original.bin`. The backup covers the complete original bytes of the supported files present, including unrelated slots and protected values. It excludes all other files.
- The saved library also uses current-user DPAPI. The guest stores settings and playback JSON in readable files even when the selected source payload was protected. **Keep exported and recovered copies private.** They contain the original properties, potentially including old search queries, API keys and stream URLs. Keep the same Windows user and DPAPI keys for recovery.
- Each preference store is limited to 16 MiB and the eight stores together to 48 MiB. Choose existing local parent directories and a new output path outside the input. The CLI rejects existing destinations, network drives, reparse points, hard-linked source files, directories containing `instance.lock` or `instance.ipc`, and known Nuvio storage directories under local or roaming AppData. Custom live directories cannot always be identified. Use independent copies.
- Publication stages files in a temporary sibling directory. Import reopens the guest stores and checks the backup against the original bytes before renaming the directory. Cancellation or a handled error discards the stage. A power loss could leave a private `.nuvio-copy-*` directory behind.

## Compatibility evidence

A Debug CLI rehearsal used all eight synthetic stores. After changing the guest settings to Poster and oldest added, export and reimport reproduced both choices. All eight rollback files matched the originals by SHA-256. [Watched migration tests](../tests/Nuvio.Tests/Migration/WatchedMigrationTests.cs) cover protected histories, timestamp precedence, aliases, conflicting identities and rollback after rejected edits. [Preference tests](../tests/Nuvio.Tests/Migration/PreferenceMigrationTests.cs) cover encrypted Continue Watching edits, unknown tokens, other slots, malformed values, missing stores and search privacy.

The published x64 client at `f518eb7` opened all eight synthetic stores for slot 2, displayed **Resume S3 E4 at 00:35** and selected **Wide**. All three Continue Watching switches matched the fixture. Changing the guest layout to **Poster** and sort order to **Oldest added** returned both edits in the export. SHA-256 checks confirmed that rollback restored all eight original files.

An offline harness loaded the packaged Kotlin desktop storage classes and serializers against that export in a separate AppData folder. It checked the two titles, watched marks, exact progress key including spaces, pending sets, cursors, layout, sort order, language, search and theme values. Kotlin wrote a 55-second checkpoint, Wide layout, descending title order and reversed the three switches. A fresh import displayed **Resume S3 E4 at 00:55** in WinUI with the updated preferences. An unchanged export then matched all eight files written by Kotlin byte for byte.

The `2d89e76` preference format transferred 23 WinUI preferences. Packaged Kotlin storage read all 19 mapped choices. Kotlin then selected original audio, forced captions and enabled the forced switch. WinUI restored all three settings. Featured rotation, its interval, fullscreen startup and the watched filter remain WinUI-specific. Both selectors agreed on the 78 concrete language codes in order and on secondary-only targets. Clearing a fallback in WinUI returned a missing Kotlin key. Clearing it in Kotlin reimported as **None**. All 12 values in a separate slot survived the five test stages. Two unchanged exports and rollback matched the eight original hashes.

In a separate guest trial, the WinUI Details screen marked a movie watched. Kotlin read one entry after export. WinUI reimported the result and marked it unwatched. Kotlin then read zero entries. Both exports kept the unrelated pending key and cursor 507. Both rollbacks matched their inputs by hash.

The [signed-in round trip](cross-release.md) used the packaged Kotlin sync adapters and WinUI services with separate credentials, restarts and pending changes. The [saved library check](library-return.md) used Kotlin's real store and a second closed directory. Neither exercise shared a live data directory or drove both graphical launchers together. **Keep imported copies offline.** A generated episode key can collide with a movie ID on the native server. WinUI retains the pending edit in this case.

Run `dotnet test tests/Nuvio.Tests/Nuvio.Tests.csproj -c Debug --filter FullyQualifiedName~Nuvio.Tests.Migration` on Windows. Tests use [synthetic fixtures](../tests/Nuvio.Tests/Migration/Fixtures) and the guest services to edit sorting and resume an episode at 61 seconds. They cover repeat import, opaque keys, untouched slots and queues, malformed or protected data, cancellation, damaged backups and recovery.

[Protected preference tests](../tests/Nuvio.Tests/Migration/ProtectedCopyTests.cs) use independent Windows DPAPI calls with null optional entropy. [Session recovery tests](../tests/Nuvio.Tests/Migration/SessionRecoveryTests.cs) cover identity, isolation, corruption and exact ciphertext recovery. A Debug CLI run with the synthetic marker above reproduced the original hash.

A separate local check loaded an edited plaintext export with Java `Properties.load` and the compiled Kotlin display, library and playback readers. The readers recovered the changed sort, 61-second position, Unicode title, opaque key, pending library changes, dirty progress key and cursors. The .NET tool reimported Java `Properties.store` output. This exercised synthetic files only. Full desktop upgrade, account migration, live synchronization and installer rollback remain unverified.

The Kotlin source reference is pinned to `ad7db437`. See [desktop storage][storage], [scoped keys][slots], [display settings][display], [library payload][library], [playback payload][playback] and [progress identity][identity].

[storage]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/desktopMain/kotlin/com/nuvio/app/core/storage/DesktopStorage.kt
[watching]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/watchprogress/ContinueWatchingPreferencesRepository.kt
[watched]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/watched/StoredWatchedPayload.kt
[mark]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/watched/WatchedItemSerializer.kt
[aliases]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/domain/src/commonMain/kotlin/com/nuvio/app/features/watched/WatchedHistory.kt#L110-L139
[dismissals]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/domain/src/commonMain/kotlin/com/nuvio/app/features/watchprogress/ContinueWatchingItem.kt#L53-L57
[theme]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/settings/ThemeSettingsStorage.kt
[search]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/search/SearchHistoryStorage.kt
[player]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/player/PlayerSettingsStorage.kt
[protector]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/desktopMain/kotlin/com/nuvio/app/core/storage/DesktopSecretProtector.kt
[sessions]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/desktopMain/kotlin/com/nuvio/app/core/auth/AuthStorage.desktop.kt
[slots]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/core/storage/ProfileScopedKey.kt
[display]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/library/LibraryDisplaySettings.kt
[library]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/library/LibraryStoragePayload.kt
[playback]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/watchprogress/WatchProgressRules.kt
[identity]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/domain/src/commonMain/kotlin/com/nuvio/app/features/watchprogress/WatchProgressIdentity.kt
