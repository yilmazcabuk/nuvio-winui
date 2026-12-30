# Watch parties on Windows

A native Nuvio account with the server’s `watch_party` capability is required. Guest, migrated and legacy read-only profiles do not open a room. Anyone with the invitation code can preview the title, host and participant names. Share the link or code privately.

## Start, join or follow

1. In the catalog player, open **Watch party** and choose **Start watch party**. In **Settings**, copy the six-character code or select **Copy invite link**. The app asks Windows to exclude links from clipboard history and roaming.
2. Open the link or go to **Profile → Watch party**, enter a code or paste the link, then select **Preview room**. The preview shows the title, episode, host, occupancy and available participants. Artwork comes from your catalog. Previews use no seats. On older servers only the host and count may be available.
3. Select **Choose a source** to find the movie or exact episode using your own providers. A missing or ambiguous episode requires another lookup. Each player supplies its own stream. Local file paths, stream URLs, request headers and video keys stay out of the room payload. Playback opens paused and checks the room again before joining and following the host. If you already have the right video open, preview and join directly from the player.
4. To participate without playback, select **Join without video** from the profile preview. When permitted, a companion can pause, resume and skip ten seconds in either direction. Closing the companion leaves the room.

## While watching

Closing the sidebar keeps your seat. Open it again from the player controls. Narrow windows put the panel below the video or over it when space is limited. Escape cancels a confirmation before closing the panel.

* **Chat** shows message times in local time. Press Enter to send. New messages from others appear in the unread count when the sidebar is closed, another tab is selected or you are reading older messages. Select **New messages** to catch up.
* **People** shows who is loading, buffering, ready, paused, away, disconnected or watching as a companion. Use **Show me as away** to change your status. This leaves playback and your microphone unchanged. Windows shares a profile color for the avatar and never requests a participant’s image URL.
* **Voice** shows who is speaking and who has muted or deafened. Speaking indicators use microphone level, so background noise can activate them.
* **Settings** contains the invitation, playback controls and host actions. The host can restrict controls, remove a guest or end the room. To pass control to another participant, select them under **Guests**, choose **Make host** and confirm. Both participants stay in the room. The current playback position, wait and control policy stay in effect.

### Watch the next episode

The host can choose **Next episode** during playback. At the end of an episode, the player offers the next source menu when another episode is available. Guests who finish first stay in the room and wait for the host. The room advances when the host selects a source.

Windows opens the matching episode in each guest’s own source picker, including for guests watching a downloaded catalog episode. Choosing the next episode as host requires a player with a next episode available from the catalog. The room code, seats and chat carry over. Companions follow the title without opening video. If the host advances again, the picker follows the latest episode. Pick another source if opening the first one fails. Backing out of the picker leaves the room. Switching to an unrelated title requires a new invitation.

The new episode starts paused at zero. Open **People** to check readiness. Participants who have loaded the current episode and connected companions count as ready. A status from an earlier episode cannot mark a player ready. An absent status may mean a participant has an older client. A viewer marked away or disconnected is excluded from the ready count.

Use **Wait for everyone** in **People** to pause the room at other times. Only the host can release a wait, even when everyone usually has playback controls. Choose **Play** when everyone is ready or **Play anyway** to start early. Viewers still choosing a source catch up once their video opens. Rejoin voice after changing players.

### Reactions

On a live connection, choose a reaction above the chat message field. It briefly appears with your name over the video or in the companion panel. Reactions never enter chat history or unread counts. Windows limits each participant to one reaction per second. Clear **Show reactions in this room** in the room’s **Settings** to hide the controls and incoming reactions for this visit.

## Voice

The [native voice route](https://github.com/yilmazcabuk/nuvio-api/blob/1d6b9d1f94fb75a673167765e3caf52d2ce46edd/crates/api/src/routes/voice.rs) relays binary audio as well as participant status and signaling. A server must advertise `voice_chat`. Choose **Join muted** to listen. **Unmute microphone** opens the Windows default recording device. An active microphone displays a **Mute mic** button over the player. **Mute sound and mic** stops capture and silences voice chat. **Hear the room** keeps the microphone muted. Leaving voice or losing the room stops capture.

The microphone stops locally as soon as you leave or confirm **End for everyone**, even if the server takes time to respond. **Mute mic** remains available during a pending command or confirmation. If the room is busy, muting may also disconnect voice. Rejoin explicitly after a stream change or a failed heartbeat.

Windows participants exchange 20 ms frames of signed, little-endian mono PCM16 at 16 kHz. The server prefixes the sender’s UUID on delivery. It does not negotiate codecs. Other audio formats are unsupported. Audio passes through the account server, so use a server you trust. The pinned Kotlin desktop advertises voice capability in discovery only. No Kotlin voice interoperability is claimed.

## Recovery and limits

Windows sends playback commands once by HTTP. The API checks permissions, assigns a revision and delivers the committed state to other members over the [room WebSocket](../src/Nuvio.Infrastructure/Party/NativeAccountGateway.Realtime.cs). This also delivers chat, presence and room events. Every eight seconds, a heartbeat and chat history check reconcile missed updates. When the socket drops, polling resumes about every 1.5 seconds and the client retries the socket with increasing delays up to 30 seconds. A temporary chat failure retries separately and leaves playback and voice connected.

If the heartbeat fails, controls are suspended and the client retries with the same device ID. The updated API allows 60 seconds from the last heartbeat to reclaim the seat. After that, the longest-present remaining member takes over for an absent host. An empty room ends. Confirmed removal or room closure clears local state. Sessions do not persist across process restarts.

Retrying playback, switching providers or replacing a failed stream for the same movie or episode keeps the seat, chat and host permissions. Backing out of the source picker or switching titles ends the local session. A pending seek gets up to five seconds to complete before retrying unless a newer command arrives. Leaving restores the player's previous speed.

The [drift calculation](../src/Nuvio.Domain/Party/PartyPlayback.cs) follows Kotlin `PartySync` at `ad7db437e6bbc6d7416398f92fd6b36b89af4b23`. It estimates server time from request timing, nudges speed by 5% beyond 250 ms until the gap falls to 80 ms, and seeks for gaps over 1.5 seconds or 500 ms when paused. The [session](../src/Nuvio.Application/Party/PartySession.cs) ignores older positions without discarding refreshed permissions. Chat keeps the latest 100 messages. A sent message cannot advance the polling cursor past an unseen message by another participant.

## Verify with synthetic data

The regular tests use no network. Run `dotnet test tests/Nuvio.Tests -c Release --filter FullyQualifiedName~Party`.

The [standalone smoke test](../tests/PartySmoke/Program.cs) accepts a trusted local `nuvio-api` executable and starts its own API and disposable PostgreSQL container on loopback. Use API revision `953486732ff807b6cd73bedce598b74a2cecb77b` or later for host transfers, enforced waits and reactions, and a local Docker engine with `postgres:17-alpine` already available. Once playback has a media key, older clients that omit it cannot change playback in that room. Set `$api` to the executable path and run from the repository root.

```powershell
dotnet build tests/PartySmoke -c Release --artifacts-path artifacts/party-smoke -p:RestoreLockedMode=true
dotnet artifacts/party-smoke/bin/PartySmoke/release/PartySmoke.dll --run-disposable $api
```

Append `--wsl-docker` when the local Docker engine runs in the default WSL distribution. The [shared fixture](../tests/SyncRecovery/DisposableApi.cs) checks the service origin, uses an empty database and removes the container on exit. Three synthetic accounts exercise previews without joining, player and companion joins, concurrent seeks, socket delivery without polling, readiness, source replacement, heartbeat recovery, chat failure, guest removal, ending a room and host transfer. Two voice sockets exchange synthetic audio and test speaking indicators, mute, deafen and a delayed exit. The runner uses in-memory players and audio endpoints.

The smoke test also follows an episode change across two providers, transfers hosting during a wait and checks that reactions stay out of history. Native Windows checks use synthetic rooms and playback to exercise [invitations and continuous episodes](../tests/PlayerControls.Native/ProfileBrowser.PartyChecks.cs) and the [player sidebar](../tests/PlayerControls.Native/PlaybackRecovery.Checks.cs). Actual microphone and speaker hardware, acoustic quality, public networks and live mixed-client playback require separate verification.
