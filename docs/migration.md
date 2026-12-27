# Rehearse a Kotlin profile migration

The Windows tool reads a **separate, offline copy** of up to three Kotlin preference files. It creates a guest workspace for one profile slot, allows a limited return trip to Kotlin format, and can recover the original files byte for byte. The tool never signs in, contacts a service or schedules uploads. Launch WinUI with `--profile-copy` to open an imported workspace as an isolated guest.

Use synthetic data for rehearsals. Keep any copies with personal data private and outside synced folders. Never point the tool at a running app, publish these files as build artifacts, or replace a live profile with its output.

## Run a synthetic round trip

Follow the [Release build and publish steps](../README.md#build-on-windows-x64) and close the preview. Use PowerShell from the repository root. The fixture uses slot 2 and has two saved titles, two playback entries and title sorting. Each run creates a fresh directory.

```powershell
$tool = 'tools/ProfileMigration/bin/Release/net11.0/ProfileMigration.dll'
$source = 'tests/Nuvio.Tests/Migration/Fixtures'
$run = (New-Item -ItemType Directory -Path "artifacts/profile-migration/demo-$([guid]::NewGuid())").FullName
dotnet $tool inspect $source 2
dotnet $tool import $source 2 "$run/work"

# In Settings, choose Sort titles → Oldest added. Select Done and close the window.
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

The tool selects one slot from 1 through 6. Missing stores are allowed when at least one selected key exists. It reads Java properties as Latin-1 with escaped separators, whitespace, UTF-16 escapes, continuation lines and last-key-wins semantics. The selected values contain JSON.

| Kotlin file | Key for slot N | Guest data |
| --- | --- | --- |
| `nuvio_library_display_settings.properties` | `library_display_settings_payload_N` | Library order in `settings.json`. Supports `DEFAULT`, `TITLE_ASC`, `TITLE_DESC`, `ADDED_ASC` and `ADDED_DESC`. Other orders display as default and survive untouched exports. |
| `nuvio_library.properties` | `library_N` | Movie and series IDs, names, types, saved timestamps, descriptions, release info, genres, poster shape and rating in `saved-library-N.bin`. No pending revisions or sync cursor. |
| `nuvio_watch_progress.properties` | `watch_progress_N` | Movie or numbered episode identity, title, progress key, position, duration, timestamp, percentage and completion in `playback-N.json`. The guest treats `trakt_history` and `trakt_show_progress` as history only. |

Opaque progress keys retain their whitespace and escapes. A missing or blank key falls back to the parent ID, plus `_s{season}e{episode}` for an episode. Normal guest completion rules apply. The tool rejects duplicate IDs or progress keys and incompatible episode identities. It omits provider, stream and artwork URL fields. Profile inspection, import, export and rollback never open separate account, token, PIN or provider stores.

Export patches only the sort preference and playback timing or completion on existing eligible rows. It refuses additions or removals of saved titles, changed playback identities, edits to dirty or history-only rows, and unsupported manual watch changes. Guest-only fields such as play counts, title metadata edits and other settings stay in the workspace. Unknown JSON fields, other slots, pending operations and cursors remain in the Kotlin copy. Export never enqueues a sync change. An unchanged export preserves the original file bytes.

## Protected preferences

Kotlin's [desktop storage][storage] applies [current-user DPAPI][protector] to sensitive keys. It normally writes the three display, library and progress payloads above as plain JSON. Sensitive sibling keys, including old plaintext values, stay opaque. They are preserved in the protected original and returned copies, never mapped to the guest.

The CLI also accepts these three selected payloads wrapped in `enc:dpapi:v1:` plus Base64. It uses Windows current-user DPAPI without optional entropy and reads the decrypted bytes as UTF-8 JSON. Protected inputs must contain the expected `sort_option`, `items` or `entries` field. An edited protected payload stays protected. Export reads it back before publication. Failure stops the operation without a plaintext fallback. Untouched payloads retain their original bytes. This wrapper support does not change which keys the Kotlin client itself decrypts.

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
- The saved library also uses current-user DPAPI. The guest stores settings and playback JSON in readable files even when the selected source payload was protected. Export and rollback produce ordinary properties files that may contain original private data such as stream URLs. Keep the same Windows user and DPAPI keys for recovery.
- Each input preference store is limited to 16 MiB. Choose existing local parent directories and a new output path outside the input. The CLI rejects existing destinations, network drives, reparse points, hard-linked source files, directories containing `instance.lock` or `instance.ipc`, and known Nuvio storage directories under local or roaming AppData. Custom live directories cannot always be identified. Use independent copies.
- Publication stages files in a temporary sibling directory. Import reopens the guest stores and checks the backup against the original bytes before renaming the directory. Cancellation or a handled error discards the stage. A power loss could leave a private `.nuvio-copy-*` directory behind.

## Compatibility evidence

The published x64 client at `61cc796` opened the synthetic slot 2 workspace, displayed **Resume S3 E4 at 00:35** and saved the new library order. Export returned `ADDED_ASC`. SHA-256 checks confirmed that rollback restored all three original files.

Run `dotnet test tests/Nuvio.Tests/Nuvio.Tests.csproj -c Debug --filter FullyQualifiedName~Nuvio.Tests.Migration` on Windows. Tests use [synthetic fixtures](../tests/Nuvio.Tests/Migration/Fixtures) and the guest services to edit sorting and resume an episode at 61 seconds. They cover repeat import, opaque keys, untouched slots and queues, malformed or protected data, cancellation, damaged backups and recovery.

[Protected preference tests](../tests/Nuvio.Tests/Migration/ProtectedCopyTests.cs) use independent Windows DPAPI calls with null optional entropy. [Session recovery tests](../tests/Nuvio.Tests/Migration/SessionRecoveryTests.cs) cover identity, isolation, corruption and exact ciphertext recovery. A Debug CLI run with the synthetic marker above reproduced the original hash.

A separate local check loaded an edited plaintext export with Java `Properties.load` and the compiled Kotlin display, library and playback readers. The readers recovered the changed sort, 61-second position, Unicode title, opaque key, pending library changes, dirty progress key and cursors. The .NET tool reimported Java `Properties.store` output. This exercised synthetic files only. Full desktop upgrade, account migration, live synchronization and installer rollback remain unverified.

The Kotlin source reference is pinned to `ad7db437`. See [desktop storage][storage], [scoped keys][slots], [display settings][display], [library payload][library], [playback payload][playback] and [progress identity][identity].

[storage]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/desktopMain/kotlin/com/nuvio/app/core/storage/DesktopStorage.kt
[protector]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/desktopMain/kotlin/com/nuvio/app/core/storage/DesktopSecretProtector.kt
[sessions]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/desktopMain/kotlin/com/nuvio/app/core/auth/AuthStorage.desktop.kt
[slots]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/core/storage/ProfileScopedKey.kt
[display]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/library/LibraryDisplaySettings.kt
[library]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/library/LibraryStoragePayload.kt
[playback]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/watchprogress/WatchProgressRules.kt
[identity]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/domain/src/commonMain/kotlin/com/nuvio/app/features/watchprogress/WatchProgressIdentity.kt
