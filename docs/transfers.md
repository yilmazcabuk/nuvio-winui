# Downloads, torrents and Usenet

Open **Downloads** from the profile menu. Use **Download file** beside a direct stream, or **+** in Downloads to enter a direct video, a torrent or an NZB. Use media you have permission to download or share.

## Managing local copies

- One transfer runs at a time per open profile. Pause or resume one item or the entire queue. Interrupted jobs reopen paused. Use the play button on a completed row for offline playback.
- A catalog download retains the original title, episode and playback identity. Manually entered items have their own local identities. A downloaded [cloud file](cloud.md) keeps its local cloud identity.
- Use the row menu to add a UTF-8 SubRip caption for a selected language. The download folder contains a generated media name and adjacent language-specific SRT files. Deleting a download removes those files. It leaves the original source untouched.
- The folder button asks Windows to open the current profile's verified downloads directory. F11 toggles fullscreen. Escape leaves fullscreen before returning to Home.
- Windows DPAPI protects the per-profile `downloads-{slot}/queue.bin`. This includes source links, resume validators and any news server login. Videos, pieces and SRT files are ordinary files on disk. A Windows user with access to this profile can read them. A per-directory lease prevents a second queue writer. The app writes a removal marker before stopping a transfer and deleting files.

## Supported sources

| Source | Behavior | Boundaries |
|---|---|---|
| Direct video | Direct HTTPS or loopback HTTP. Resume uses Range with If-Range from a strong ETag or Last-Modified. Validate partial responses before appending. Retry transient failures up to four times. | No HTTP redirects, adaptive manifests, cookies or custom request headers. A changed or invalid range restarts from byte zero. For an expired signed link, choose **Download file** again on the same catalog item or cloud file. |
| Torrent | Enter a .torrent URL or a magnet with an explicit supported tracker. Select the zero-based file index or leave it blank for the largest playable video. Stream now through a temporary 127.0.0.1 listener, or save offline. | Requires consent for each new source. Other peers can see the device's IP address and receive pieces. The in-process MonoTorrent engine disables DHT, LAN discovery, port forwarding and incoming peer listeners. Supported tracker schemes are HTTPS, UDP and loopback HTTP. No web seeds. A temporary piece cache can require space in addition to the offline file. |
| Usenet | Enter HTTPS NZB URLs in order and the news server's TLS host, port and optional login. The server receives the login over TLS. The largest recognized unarchived video uses ordered yEnc articles. Check each article's bounds, length and CRC before saving its checkpoint. Match the message ID sequence before resuming. | Up to 50 candidate links. Optional resolution ordering uses names in the URL path. Optional fallback tries at most five distinct alternatives with a two-minute setup budget. Individual articles are capped at 8 MiB. No Newznab search, archive extraction, PAR repair or streaming while downloading. |

These workflows use the native queue directly. Torrent and Usenet inputs currently come from the add dialog. Automatic discovery of those source types from add-ons remains separate work. Completed items are individual rows. Series grouping, transfer speed, poster enrichment and automatic queue restart remain open.

## Verification

Run `dotnet test tests/Nuvio.Tests/Nuvio.Tests.csproj -c Release --filter "FullyQualifiedName~Downloads|FullyQualifiedName~Torrents|FullyQualifiedName~Usenet"`.

- [DownloadTests](../tests/Nuvio.Tests/Downloads/DownloadTests.cs) uses controlled HTTP responses, real files and media playback. It covers interruption, malformed ranges, profile locking, deletion, folder selection, cancellation and offline subtitle rendering.
- [TorrentTests](../tests/Nuvio.Tests/Torrents/TorrentTests.cs) builds torrent metadata for a test clip, transfers verified bytes from a local peer, seeks twice through the loopback endpoint and checks teardown. Magnet metadata retrieval from a public swarm was not exercised.
- [UsenetTests](../tests/Nuvio.Tests/Usenet/UsenetTests.cs) uses local HTTP and NNTP fixtures to test fallback, a resumed second article and CRC failure. The fixture permits plaintext NNTP only on loopback. No commercial news provider or external tracker was contacted.

The [empty WinUI page](reference/stage4/downloads.png) follows the original 1280 × 820 logical layout at 150%, including the header, 64-unit circle at y=138 and muted hint. WinUI adds **+**, uses a higher-contrast folder and describes the visible stream action. The [compact queue](reference/stage4/downloads-active.png) shows synthetic completed, failed and paused states. A private WinUI host rendered populated pages at 540 × 800 and 1280 × 820 logical units at 100%, 150% and 200%. These were process-only XAML scale overrides. The folder action was checked with a test callback, without opening a real Explorer window.

Pinned Kotlin references include [DownloadsScreen](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/downloads/DownloadsScreen.kt), [DownloadResponseRules](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/domain/src/commonMain/kotlin/com/nuvio/app/features/downloads/DownloadResponseRules.kt), [StreamTorrent](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/application/src/commonMain/kotlin/com/nuvio/app/features/p2p/StreamTorrent.kt) and [ResolveUsenetFallback](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/application/src/commonMain/kotlin/com/nuvio/app/features/usenet/ResolveUsenetFallback.kt).
