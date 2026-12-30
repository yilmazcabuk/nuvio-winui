# Media servers

Open **Settings → Connections → Sources → Media servers**. You can also reach Media servers from **Library → More actions → Sources**. Choose Jellyfin, Emby, Plex or Silo and enter the HTTPS address of the server. Local test servers may use HTTP on loopback. Credentials in the address, query strings, fragments and cross-origin playback plans are refused.

| Server | Sign-in | Playback reports |
| --- | --- | --- |
| Jellyfin | Username and password | MediaBrowser start, progress, pause, unpause and stopped events in ticks |
| Emby | Username and password under the Emby API root | MediaBrowser reports using the Emby authorization header |
| Plex | Authorized server token | Player timeline updates in milliseconds |
| Silo | Username and password, profile name for multi-profile accounts, PIN for locked profiles | Protocol 3 direct playback with sequenced progress and session stop in seconds |

Choose a saved server, open a library and choose a movie or episode. **Forget** removes the saved session from this profile on this PC. It does not revoke credentials on the server. A failed sign-in retains the previous local session. Reconnecting the same account replaces its credential and keeps the local identity.

The app keeps session credentials in the profile's Windows-protected `servers.bin`. Passwords and PINs are discarded after authentication. A short-lived, single-resource loopback URL gives Flyleaf byte-range access. The upstream HTTP client attaches credentials only to the configured origin, disables cookies and refuses redirects. Neither stream URLs nor bearer tokens belong in history. Private server sessions use local progress identities and bypass public trackers and watch parties.

The [reference contract](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/application/src/commonMain/kotlin/com/nuvio/app/features/servers/ServerProvider.kt#L40-L47) defaults to no silent renewal. Only [Silo](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/servers/silo/SiloProvider.kt#L834-L875) provides refresh credentials. The client renews at half-life or one minute before expiry, whichever comes first. A transient failure can use a still-valid token. A rejected call can rotate credentials once before retry. A required profile PIN prompts a new sign-in. Jellyfin, Emby and Plex require reconnecting after revocation.

## Verification

```powershell
dotnet test tests/Nuvio.Tests/Nuvio.Tests.csproj -c Debug --artifacts-path artifacts/details-build --filter "FullyQualifiedName~Nuvio.Tests.Servers"
```

22 synthetic tests cover each provider's login, library traversal, authenticated byte ranges through the real loopback adapter, playback events, disconnect, profile separation, token expiry and credential recovery. Synthetic handlers received the requests. Real server accounts were not used.

The integrated Release app was run on a private Windows desktop with a disposable guest and a local Jellyfin-compatible fixture. The [WinUI provider list](reference/stage4/servers.png) uses the original Jellyfin bitmap and the three original vector marks, the reference order, dark rounded groups, small uppercase headings and two-line rows. Compared with Kotlin's server list, WinUI adds native window chrome and a Back button. The Plex description explicitly calls for a server token. The empty screen, login and restored-session playback each exited with code 0. After a restart the app browsed Films, selected Aurora and played the repository's synthetic `resume.mp4` via HTTP 206. The fixture received a start and one stop at 12,500,000 ticks. Local evidence includes `artifacts/details-build/probe/NuvioMock-f1323292.log` and `reports.jsonl`.

## Boundaries

This implementation is for direct, single-file playback. It omits remote discovery, Plex browser sign-in, Silo device sign-in, transcode and HLS plans, multipart titles, server artwork, subtitle sidecars and full server watch-state import. A new connection may be required if a running media request loses authorization mid-stream. A failed playback report does not restart playback or queue a duplicate watch. Compatibility with live server versions still needs validation.
