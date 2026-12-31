# Discovery v1 deployment check

The C# account gateway at `b3a9aa4` read a protected profile and a two-page library from [Nuvio's self-hosted Supabase deployment](https://github.com/NuvioMedia/self-host/tree/30f156807ae77b2aec80b091b0d513841a25ab91). The deployment used a fresh database and generated secrets. The test ran the Release gateway under the .NET 11 runtime inside WSL on the same loopback network as the services. The WinUI window was tested separately with controlled responses.

## Reproduction

1. Use a disposable checkout at the pinned revision, a new Compose project and an empty database directory. Generate fresh secrets. Set the gateway, public URL and auth API URL to the same loopback origin. The check used port 49483. Start the `db`, `kong`, `auth` and `rest` services with the supplied migrations.
2. Use a separate fixture client to create a synthetic account with email confirmation enabled automatically on this disposable instance. Seed two profiles with `sync_push_profiles`, set a four-digit PIN on slot 2 through `set_profile_pin`, and call `sync_push_library` with 101 distinct movies for slot 2. Supply different millisecond timestamps. Confirm two policies through `sync_pull_profile_locks`.
3. Use a fresh HTTP client with cookies and redirects disabled. Enable legacy discovery on [NativeAccountGateway](../src/Nuvio.Infrastructure/Accounts/NativeAccountGateway.Legacy.cs). Authenticate independently by password. Keep credentials and the discovery key out of logs.
4. Read the two profiles. Confirm that only the second requires a PIN. Submit one wrong PIN followed by the correct one. Check both slots after verification. Disconnect with local session revocation and tear down the disposable deployment.

## Results

Discovery reported version 1 and the expected origin. WinUI offered password sign-in with registration disabled. Both PIN results were correct. Slot 1 returned zero items. Slot 2 returned 101 unique movies with the original integer timestamps. Logout succeeded. The gateway issued no library or profile mutations.

The deployed `library_items` table names the slot `profile_id`. [The reader](../src/Nuvio.Infrastructure/Accounts/NativeAccountGateway.LegacyProfiles.cs) checks this field and the alternate `profile_index` field whenever present. [Regression cases](../tests/Nuvio.Tests/Accounts/LegacyAccountTests.cs) reject either spelling when it conflicts with the selected slot, even when the other matches.

The v1 client supports temporary sessions and read-only server data. Native v2 history cursors, tombstones and settings writes have no v1 client equivalent. Local edits on a v1 profile stay local.
