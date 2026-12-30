# Friends on Windows

**Proposal for the first release.** Each profile owns its friends and requests. Friends can see who is online, see what someone chooses to share while watching, and invite each other to Watch Together. This plan covers the Windows client and the companion `nuvio-api` server.

## From a friend request to a watch party

1. Deniz opens **Profile → Friends → Add friend** and shares a friend code with Ada. Both use the same Nuvio server. Each sees the profile name and avatar color that will accompany a request.
2. Ada enters the code and sends a request. Deniz sees **Requests (1)** and can accept, decline or block. Ada can cancel. Neither sees the other's activity until Deniz accepts.
3. Deniz sees Ada as **Online**. If Ada enables **Show what I'm watching**, her row can say **Watching Severance · S01E03**. Selecting **Appear offline** hides both details. Ada can preview her row in **Privacy**.
4. Deniz starts a watch party and selects **People → Invite friends**. Ada gets a private in-app invitation with **Preview** and **Dismiss**. Preview opens the [existing room flow](party.md#start-join-or-follow). Ada picks her own source or joins without video. An invitation never starts playback or reserves a seat.

Friends can remove or block each other from the list. Blocking cancels pending requests and invitations, removes the friendship, and prevents contact in both directions. Unblocking in **Privacy** does not restore the friendship. Existing party moderation remains separate. A block cannot recall a room code someone already knows.

## What leaves a profile

| Choice | What an accepted friend sees |
| --- | --- |
| Appear offline | Offline, indistinguishable from a disconnected profile |
| Online only (proposed default) | Online while the profile is connected, otherwise Offline |
| Show what I'm watching | Online plus the current catalog title and episode during active playback |

Show this choice when someone first uses Friends. Store it per profile on the server. An explicit party invitation shares the room preview with its recipient even if activity is hidden. Make that clear before sending.

Only send a sanitized display label for eligible playback. Clear it on pause, stop, end, error, loss of the player, profile switch or a privacy change. Keep local files, private media servers, browsing, progress, history, URLs, headers, provider identifiers and room codes out of presence. Never persist or log current titles as social activity. No last-seen timestamps, public directory, direct messages or cross-server lookup in this release.

## Build order

### 1. Profile identity and friend requests

- Add a `friends` discovery capability. Default it to false in [native discovery](../src/Nuvio.Infrastructure/Accounts/NativeAccountGateway.cs). Keep guest, legacy and older server flows unchanged. Gate invitations on party support too.
- Use the permanent PostgreSQL `profiles.id` UUID. A deleted profile's numeric slot can be reused. Cascade deletion to codes, relationships, settings, blocks and invitations. Retire pending client work when the [unlocked profile](../src/Nuvio.Application/Accounts/UnlockedProfile.cs) changes.
- Check the authenticated account's ownership of the acting profile on every request and socket connection. Today's PIN check returns an unlock result. For PIN profiles, issue a short-lived, in-memory grant after successful verification, bound to the account, profile and PIN revision. Require it on social operations. Invalidate access on PIN changes or deletion and close affected sockets. The account owner retains PIN reset authority.
- Give each participating profile a random, replaceable friend code separate from room codes. Allow exact-code requests, rate limit attempts and avoid disclosing whether a code is blocked. Regeneration invalidates the previous code without changing friendships.
- Store one relationship per pair of profiles. Sort the two UUIDs for a unique database key and record the requester and pending or accepted state separately. Store blocks by direction. Reject self-requests. Serialize changes per pair so retries and crossed requests produce one pending request. Only its recipient can accept. A block takes precedence over concurrent acceptance.
- Expose a profile-scoped HTTP snapshot and operations for requests, friends, blocks, codes and visibility. Limit identity fields to the public name, color and opaque relationship references. Keep email, avatar URLs and account identifiers private.

### 2. Live presence and viewing activity

- Use a dedicated authenticated profile WebSocket. Reuse the server's bounded channel pattern in `crates/infrastructure/src/realtime/channels.rs`. The existing party socket requires a room seat. Subscribe before fetching a fresh HTTP snapshot, send change notifications without titles or codes, then coalesce refreshes. Recheck friendship, blocks and visibility on every read.
- Track live connections in memory on the single API instance. Start with a 20-second heartbeat and 60-second expiry. A clean disconnect drops only that connection. Any remaining connection keeps the profile online. The most recently started eligible playback wins across devices. Heartbeats never change that ordering.
- On loss of connectivity, hide stale activity and show a reconnecting state. Renew credentials and reconnect with backoff. Send only current state after reconnect. Invalidate old connections and pending responses on profile switch. Visibility reductions must clear shared activity on every device.
- Use the existing [shell playback sampler](../src/Nuvio.Desktop/Integration/MainWindow.Windows.cs) to pass session and player state into a pure application rule. Require a ready, playing [catalog session](../src/Nuvio.Domain/Playback/PlaybackSession.cs). [Episode labels](../src/Nuvio.Application/Library/BrowseLibrary.cs) already include season and episode. Share the [title validation](../src/Nuvio.Windows/Integration/PlaybackActivity.cs) through an inner layer. Never serialize the full Windows activity record. Send changes only and keep the heartbeat independent of the player.

### 3. Windows experience and invitations

- Place **Friends** beside **Watch party** in the [profile menu](../src/Nuvio.Desktop/Home/ProfileButton.xaml). Show actionable request and invitation counts. Support empty, loading, disconnected and retry states, keyboard navigation, accessible labels and localized text.
- Keep rules in Domain, use cases and remote interfaces in Application, HTTP and socket handling in Infrastructure, and rendering in Desktop. Follow the [unlocked profile service pattern](../src/Nuvio.Application/Party/UnlockedProfile.Party.cs). Mirror these boundaries in the Rust crates.
- Store short-lived invitations for a specific recipient, sender and room. Verify the sender's active host seat belongs to the sending profile by UUID. Current seats have an optional numeric slot, so bind the verified profile when creating or joining a room. Preserve code-based joins for older clients.
- Resolve an invitation only for its recipient, rechecking friendship, blocks, expiry, room and host. Invalidate pending invitations on host transfer or room closure. Route valid results through [OpenParty](../src/Nuvio.Desktop/Home/ProfileBrowser.cs). Keep capacity and removal checks at join.

## Release checks

- [ ] Use disposable PostgreSQL data to test crossed requests, retries, unauthorized acceptance, block races, code replacement, PIN changes and profile deletion followed by slot reuse.
- [ ] Use a fake clock and two devices to test disconnects, expiry, overlapping playback, token renewal and late events after switching profiles.
- [ ] Inspect outgoing data for a catalog episode, local file, private server, paused player and browse screen. Only opted-in active catalog playback may send a title.
- [ ] Run two Windows clients and a third unrelated profile. Verify acceptance, changing visibility during playback, invitation preview, dismissal, full or ended rooms, removal and blocking. Confirm the third profile never sees another profile's friends or activity.
- [ ] Check guest and older-server behavior and the existing manual party code flow. Verify compact layouts, keyboard focus and screen reader announcements.
