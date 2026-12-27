# Native sync recovery

PostgreSQL can allocate an event ID before the transaction commits. Another writer can commit a higher ID first. A reader that saves the higher cursor will miss the delayed change even if every subsequent delta request succeeds. IDs are shared across profiles, so gaps in a profile's sequence are normal.

The pinned [native repository](https://github.com/yilmazcabuk/nuvio-api/blob/1d6b9d1f94fb75a673167765e3caf52d2ce46edd/crates/infrastructure/src/postgres/sync_repo.rs) exposes this behavior for saved titles and progress. Watched writes use a separate lock for each account and profile.

## Client policy

The [profile coordinator](../src/Nuvio.Application/Accounts/ProfileSyncCoordinator.cs) requests a fresh snapshot on first use of the library and history after opening a profile. Each resource has an independent 30-minute interval. Once that interval passes, its next requested sync takes another snapshot. Ordinary requests use deltas. An explicit refresh forces reconciliation. A failed snapshot stays due.

The interval limits large downloads during repeated playback checkpoints. An idle client makes no background requests, so a change may take longer than 30 minutes to appear. The app can display cached data until a successful refresh. Pending local edits survive reconciliation.

## Competing settings edits

The server [replaces a complete settings document](https://github.com/yilmazcabuk/nuvio-api/blob/1d6b9d1f94fb75a673167765e3caf52d2ce46edd/crates/infrastructure/src/postgres/tracker_repo.rs#L317-L342). The [native adapter](../src/Nuvio.Infrastructure/Accounts/NativeAccountGateway.Settings.cs) compares the complete document immediately before writing and again after the server accepts the request. If it changed before the write, the [settings service](../src/Nuvio.Application/Settings/ProfileSettingsService.Sync.cs) checks ownership again, reads the latest version and merges pending fields once more. Local pending choices win for those fields. Unedited fields and unknown remote metadata survive the merge.

A second pre-write conflict or a failed confirmation leaves the edits pending. The next sync can acknowledge an accepted change without uploading it again. A competing write between the final comparison and the replacement can still be overwritten. Atomic conflict detection requires a conditional server write.

## Reproduce with the native server

The [standalone runner](../tests/SyncRecovery/Program.cs) is opt-in and separate from the solution. Use the repository SDK, a trusted local `nuvio-api` binary built from the revision linked above, and a local Docker engine with `postgres:17-alpine` already available. Run from the repository root. Set `$api` to the executable path.

```powershell
dotnet build tests/SyncRecovery/SyncRecovery.csproj -c Release --artifacts-path artifacts/race-build -p:RestoreLockedMode=true
dotnet artifacts/race-build/bin/SyncRecovery/release/SyncRecovery.dll --run-disposable $api
```

Append `--wsl-docker` to the second command for Docker in the default WSL distribution with loopback forwarding. The native executable still runs on the host. The fixture uses only the local Docker socket or Windows named pipe, makes no image pulls and accepts no server URL, existing database or user credentials.

The [fixture](../tests/SyncRecovery/DisposableApi.cs) creates a fresh PostgreSQL container with temporary storage and launches the API on loopback. It verifies an empty user table, creates a synthetic account and checks its ID in that database. Two native sessions exercise the following cases.

1. A test trigger holds a library or progress write after event allocation. The second session commits a different title, then reads the higher cursor. The first transaction finishes. An empty subsequent delta and a direct server snapshot demonstrate the missing change.
2. Reopening the profile recovers the delayed insertions. The fixture repeats the race for deletions. It advances only the coordinator clock, checks incremental requests at minute 29 and verifies the deletions and pending edits at minute 30.
3. The runner delays a settings GET response until another session has written a change. The waiting client merges both edits with one PUT. A second race after PUT keeps unconfirmed changes pending until a fresh read after reopening.
4. A client logs out with pending settings and signs into a second synthetic account. The stale session cannot write to the new account. Returning to the original account recovers the pending settings.
5. The first session deletes a secondary profile, then repeats with the slot reassigned. The second session retires its stale unlock, leaves its edit pending and makes no sync write. Deleting the synthetic account also blocks a queued write from the other session.

The runner removes the temporary database and local fixture directory when it exits normally or handles a test failure. It uses synthetic local storage without Windows data protection. It does not test UI, packaged startup or a public deployment. The client checks ownership and performs writes in separate requests. A slot change between those requests still requires server-side protection.
