# Native sync recovery

PostgreSQL can allocate an event ID before the transaction commits. Another writer can commit a higher ID first. A reader that saves the higher cursor will miss the delayed change even if every subsequent delta request succeeds. IDs are shared across profiles, so gaps in a profile's sequence are normal.

The [older native API](https://github.com/yilmazcabuk/nuvio-api/blob/1d6b9d1f94fb75a673167765e3caf52d2ce46edd/crates/infrastructure/src/postgres/sync_repo.rs) exposes this behavior for saved titles and progress. Current servers serialize writes to each profile before allocating events. WinUI retains snapshot recovery for older servers and existing cursors.

## Client policy

The [profile coordinator](../src/Nuvio.Application/Accounts/ProfileSyncCoordinator.cs) requests a fresh snapshot on first use of the library and history after opening a profile. Each resource has an independent 30-minute interval. Once that interval passes, its next requested sync takes another snapshot. Ordinary requests use deltas. An explicit refresh forces reconciliation. A failed snapshot stays due.

The interval limits large downloads during repeated playback checkpoints. An idle client makes no background requests, so a change may take longer than 30 minutes to appear. The app can display cached data until a successful refresh. Pending local edits survive reconciliation.

## Profile identity and playback

Each [unlocked profile](../src/Nuvio.Application/Accounts/UnlockedProfile.cs) has its own sync adapter. Library, progress, watched and settings writes carry the original profile UUID in `X-Nuvio-Profile-Id`. The server checks it inside the write transaction, including when the slot changes after WinUI reads the directory. A missing or reassigned slot retires that unlock and leaves pending edits with the original profile. WinUI still checks PIN requirements and directory ownership for compatibility with servers that ignore the header.

The server resolves conflicting playback checkpoints by watch time. The `applied` count excludes repeated and older checkpoints. WinUI accepts a successful response with fewer changes than submitted and reads subsequent events from its own cursor.

## Competing settings edits

The [native adapter](../src/Nuvio.Infrastructure/Accounts/NativeAccountGateway.Settings.cs) keeps the strong `"nuvio-settings-…"` ETag returned by a settings GET and sends it in `If-Match` on PUT. The API checks the revision inside the same profile transaction as the replacement. A successful save takes one settings GET and one PUT. The client never sends this tag to another profile or account.

HTTP 412 means the document changed before the server could apply the write. The [settings service](../src/Nuvio.Application/Settings/ProfileSettingsService.Sync.cs) rechecks ownership, reads the latest document and merges pending fields once more. Local pending choices win for those fields. Unedited fields and unknown remote metadata survive the merge. A second conflict or uncertain response leaves edits pending for the next sync.

Upgrade the API on all replicas before updating WinUI. Preserve `ETag`, `If-Match` and `X-Nuvio-Profile-Id` through reverse proxies. Without the API revision tag, WinUI compares the complete document before and after PUT. This fallback cannot prevent a competing write in the interval between the last comparison and the replacement.

## Reproduce with the native server

The [standalone runner](../tests/SyncRecovery/Program.cs) is opt-in and separate from the solution. Use the repository SDK, a trusted local `nuvio-api` binary with conditional settings writes and profile identity checks, and a local Docker engine with `postgres:17-alpine` already available. Run from the repository root. Set `$api` to the executable path.

```powershell
dotnet build tests/SyncRecovery/SyncRecovery.csproj -c Release --artifacts-path artifacts/race-build -p:RestoreLockedMode=true
dotnet artifacts/race-build/bin/SyncRecovery/release/SyncRecovery.dll --run-disposable $api
```

Append `--wsl-docker` to the second command for Docker in the default WSL distribution with loopback forwarding. The native executable still runs on the host. The fixture uses only the local Docker socket or Windows named pipe, makes no image pulls and accepts no server URL, existing database or user credentials.

The [fixture](../tests/SyncRecovery/DisposableApi.cs) creates a fresh PostgreSQL container with temporary storage and launches the API on loopback. It verifies an empty user table, creates a synthetic account and checks its ID in that database. Two native sessions exercise the following cases.

1. A test trigger holds a library or progress write after event allocation. A direct write to the disposable database simulates an older server committing a different title first. The second session saves the higher cursor. An empty subsequent delta and a direct server snapshot demonstrate the missing change.
2. Reopening the profile recovers delayed insertions. The fixture repeats the race for deletions. It advances only the coordinator clock, checks incremental requests at minute 29 and verifies deletions and pending edits at minute 30. Repeating a playback checkpoint and sending an older one leave the position and cursor unchanged.
3. A competing edit immediately before PUT causes a 412. WinUI merges and retries once. Two consecutive conflicts keep edits pending until a fresh read after reopening.
4. A client logs out with pending settings and signs into a second synthetic account. The stale session cannot write to the new account. Returning to the original account recovers the pending settings.
5. The first session deletes a secondary profile after the final directory check, then repeats with the slot reassigned. The server rejects the writes with HTTP 404 and 409 respectively. The second session retires its stale unlock and keeps its edit pending. Deleting the synthetic account also blocks a queued write from the other session.

The runner removes the temporary database and local fixture directory when it exits normally or handles a test failure. It uses synthetic local storage without Windows data protection. It does not test UI, packaged startup or a public deployment.
