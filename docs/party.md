# Watch parties on Windows

A native Nuvio account with the server’s `watch_party` capability is required. Guest, migrated and legacy read-only profiles do not open a room. Use a private room code and share it only with people you want to invite. The host’s profile name and title are visible in the room preview.

## Start, join or follow

* In the [catalog player](reference/stage4/party.png), open **Watch party** and choose **Start a party**. Others open the same title and episode, enter the six-character code and choose **Join party**. Each client plays its own source. Local file paths, stream URLs, request headers, and video keys are excluded from the room payload.
* Open **Watch party** in the [profile menu](reference/stage4/companion.png) to use a companion without video. Chat is available to all members. When the host allows it, the companion can pause, resume and skip ten seconds in either direction. Closing the companion leaves the room. Returning to the player keeps the player’s seat active.
* The host can enable **Only the host can control playback**, remove another participant or end the room. Removing someone and ending a party require confirmation. If the host switches titles in another client, the Windows player leaves the mismatched room. Open the new title before rejoining.

## Voice

The [native voice route](https://github.com/yilmazcabuk/nuvio-api/blob/1d6b9d1f94fb75a673167765e3caf52d2ce46edd/crates/api/src/routes/voice.rs) relays binary audio as well as participant status and signaling. A server must advertise `voice_chat`. Choose **Join muted** to listen. **Unmute microphone** opens the Windows default recording device. An active microphone displays a **Mute mic** button over the player. **Deafen and mute** stops capture and silences playback. **Hear the room** keeps the microphone muted. Leaving voice or losing the room stops capture.

Windows participants exchange 20 ms frames of signed, little-endian mono PCM16 at 16 kHz. The server prefixes the sender’s UUID on delivery. It does not negotiate codecs. Other audio formats are unsupported. Audio passes through the account server, so use a server you trust. The pinned Kotlin desktop advertises voice capability in discovery only. No Kotlin voice interoperability is claimed.

## Recovery and limits

Native room snapshots and chat are polled while joined, about every 1.5 seconds under normal conditions. A failed heartbeat suspends local room controls and retries with the same device ID. Voice requires an explicit rejoin. Confirmed removal, ending a room or losing the active seat clears the room state. The session does not persist across process restarts.

The [drift calculation](../src/Nuvio.Domain/Party/PartyPlayback.cs) follows Kotlin `PartySync` at `ad7db437e6bbc6d7416398f92fd6b36b89af4b23`. It estimates server time from request timing, nudges speed by 5% beyond 250 ms until the gap falls to 80 ms, and seeks for gaps over 1.5 seconds or 500 ms when paused. The [session](../src/Nuvio.Application/Party/PartySession.cs) ignores older positions without discarding refreshed permissions. Chat keeps the latest 100 messages. A sent message cannot advance the polling cursor past an unseen message by another participant.

## Verify with synthetic data

The regular tests use no network. Run `dotnet test tests/Nuvio.Tests -c Release --filter FullyQualifiedName~Party`.

The [standalone smoke test](../tests/PartySmoke/Program.cs) accepts a trusted local `nuvio-api` executable and starts its own API and disposable PostgreSQL container on loopback. Use API revision `1d6b9d1f94fb75a673167765e3caf52d2ce46edd` and a local Docker engine with `postgres:17-alpine` already available. Set `$api` to the executable path and run from the repository root.

```powershell
dotnet build tests/PartySmoke -c Release --artifacts-path artifacts/party-smoke -p:RestoreLockedMode=true
dotnet artifacts/party-smoke/bin/PartySmoke/release/PartySmoke.dll --run-disposable $api
```

Append `--wsl-docker` when the local Docker engine runs in the default WSL distribution. The [shared fixture](../tests/SyncRecovery/DisposableApi.cs) uses temporary storage, checks the service origin and removes the container on exit. The test checks the database is initially empty and creates three synthetic accounts. The run passed host and guest playback, bidirectional chat, an interrupted heartbeat with the original seat restored, stale companion permission rejection, companion pause and seek, removal, end and logout. Two authenticated voice sockets exchanged synthetic audio with default mute, unmute, deafen and re-mute. The runner uses in-memory players and audio endpoints.

Separate private Windows desktop checks used a local API fixture and silent video test pattern. They covered starting a room in mpv, toggling host permissions, confirming end, joining as a companion, pausing, sending a message and leaving. The captures above show empty room-code fields with example placeholders. Actual microphone and speaker hardware, acoustic quality, public networks and live mixed-client playback were not tested.
