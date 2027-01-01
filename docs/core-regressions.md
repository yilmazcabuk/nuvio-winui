# Core regression checks

These C# tests use synthetic data, temporary profiles and scripted providers. Their Rust counterparts are pinned to `nuvio-core` revision `8bcee0ebf853a96df26ca6d71bb57fb09e8ef782`.

## Failed server watched update

[Server rollback in Rust](https://github.com/yilmazcabuk/nuvio-core/blob/8bcee0ebf853a96df26ca6d71bb57fb09e8ef782/crates/application/src/features/servers/update_server_watched.rs#L541)

[ServerTests](../tests/Nuvio.Tests/Servers/ServerTests.cs) rejects a played request for the last unwatched episode. The application first publishes the optimistic episode and series marks. It rolls both back, clears completion, preserves the other episode and reloads the series page once. A failed reload keeps the rollback and surfaces only the original write error. A separate case checks that another profile cannot change the episode.

The tests exercise the [application service](../src/Nuvio.Application/Servers/ServerService.cs) and the Jellyfin and Emby HTTP adapters. They cover explicit edits through the service. Live servers, Plex and Silo watched edits are outside these checks.

## Removed plugin repository

[Repository removal in Rust](https://github.com/yilmazcabuk/nuvio-core/blob/8bcee0ebf853a96df26ca6d71bb57fb09e8ef782/crates/application/src/features/plugins.rs#L1132)

[PluginTests](../tests/Nuvio.Tests/Plugins/PluginTests.cs) verifies that a refresh finishing after removal cannot reintroduce the deleted repository.

## Shared stream search

[Search eviction in Rust](https://github.com/yilmazcabuk/nuvio-core/blob/8bcee0ebf853a96df26ca6d71bb57fb09e8ef782/crates/application/src/features/streams/shared_stream_search.rs#L621)

[StreamSourcesTests](../tests/Nuvio.Tests/Streams/StreamSourcesTests.cs) counts provider calls. After thirteen distinct searches the second and latest requests still reuse their results. Repeating the first request makes a fresh call. Cancelling one subscriber leaves the other subscriber's work running.

Each unlocked profile owns its searches. Only successful nonempty results are eligible for reuse. The limit is twelve completed results for up to one minute in memory, measured with a monotonic clock. This short lifetime limits reuse of expiring links. An explicit retry bypasses completed results, and changing providers invalidates previous results.

## Manual watch batches

[Batch watched edits in Rust](https://github.com/yilmazcabuk/nuvio-core/blob/8bcee0ebf853a96df26ca6d71bb57fb09e8ef782/crates/application/src/features/watched/edit_watched_items.rs#L394)

[BatchWatchedTests](../tests/Nuvio.Tests/Playback/BatchWatchedTests.cs) writes two shows, a duplicate episode and a movie through both guest and account stores. Only a successful history transaction restores Next Up, once per distinct series. A mixed profile or a key conflict leaves history untouched.

[NextUpVisibilityTests](../tests/Nuvio.Tests/Settings/NextUpVisibilityTests.cs) verifies that restoring affected shows preserves unrelated dismissals and earlier pending changes. Single manual watched edits use the same path. Playback checkpoints and manual unmarks leave dismissals alone.

## Repeat the checks

Run from the repository root on Windows.

```powershell
dotnet test tests/Nuvio.Tests -c Release --filter 'FullyQualifiedName~Server|FullyQualifiedName~StreamSources|FullyQualifiedName~BatchWatched|FullyQualifiedName~NextUpVisibility|FullyQualifiedName~ProfileSettingsSync|FullyQualifiedName~LibraryHistory|FullyQualifiedName~Architecture|FullyQualifiedName~PluginTests'
dotnet build src/Nuvio.Desktop -c Release
```
