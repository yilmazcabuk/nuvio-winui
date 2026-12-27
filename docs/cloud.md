# Cloud library and debrid

Open **Cloud library** from the profile menu. The [Connected services page](reference/stage4/debrid.png) shows the two providers supported in this preview. Each profile can connect one TorBox and one Premiumize account.

1. Select a provider row. Enter an API key or access token, or request a device code. For device sign-in, visit the displayed provider URL in your browser. Premiumize device sign-in requires a registered client ID. The app validates a new credential before saving it.
2. The cloud library starts enabled after connecting. Select the provider above [My files](reference/stage4/cloud.png), search by file or collection, and use **Play** or **Download**. Refresh updates the local file list. A failed refresh retains the last successful list.
3. To use a cached torrent, open the account icon and enable **Resolve playable links**. This setting starts off. Return to the list and choose **Debrid**. Enter a magnet or 40-character hexadecimal v1 torrent hash for media you have permission to use. Only the hash reaches the cache check. A hit requires [separate confirmation](reference/stage4/debrid-confirm.png) to open files. This may add an item to TorBox.
4. To disconnect, select the linked account on **Connected services** and confirm. This removes its saved token and file list locally. It leaves the remote account, downloaded files and existing [download jobs](transfers.md) intact. Remove those in Downloads if needed.

## State and trust boundaries

- Library browsing and link resolution are independent switches. Disabled workflows reject corresponding file or cache requests. Cache checks are held in memory for 90 seconds for hits and 15 seconds for misses. Changing providers or credentials invalidates old selections and cached results.
- Windows DPAPI protects the per-profile `cloud-{slot}.bin`. It stores connection identifiers, provider credentials, preferences, selected file identifiers and file metadata. An atomic write checks the previous revision to prevent a stale writer from replacing another instance's edits.
- A connection identifier and provider, collection type, item and file identifiers define local playback history. The library resolves an HTTPS media link at each play or download request. The file list and playback history omit signed links. A queued download needs its source URL and stores it in its own protected queue. An expired source may need to be selected again.
- Provider API calls use fixed HTTPS origins, a 20-second timeout and a 16 MiB response limit. The provider client disables redirects and cookies. TorBox requestdl requires the credential in the query. The client surfaces generic failures and does not put raw requests or responses into UI errors.
- TorBox fetches torrent, Usenet and web download lists in parallel with bounded paging. Premiumize uses its file list and groups labels by top-level folder. Playback and downloads use individual video files. Real-Debrid, automatic add-on resolution, custom stream formatting, prefetch and remote file management remain outside this implementation.

## Verification

Run `dotnet test tests/Nuvio.Tests/Nuvio.Tests.csproj -c Release --filter "FullyQualifiedName~Cloud|FullyQualifiedName~Debrid"`.

[CloudTests](../tests/Nuvio.Tests/Cloud/CloudTests.cs) checks pagination, signed-link renewal, provider and profile isolation, stale writers, malformed responses and disconnect. [DebridTests](../tests/Nuvio.Tests/Debrid/DebridTests.cs) checks independent permissions, hash handling, cache expiry, device-code polling, cancellation and verification origins. These use injected HTTP responses and synthetic credentials. They cannot establish compatibility with a live subscription.

A private WinUI session using controlled in-process HTTP responses showed three synthetic file types. It enabled resolution, checked the cache, confirmed the action, downloaded the selected clip and verified the offline Play button. No provider accounts or public swarms were used.

The disconnected page follows the Kotlin section order, muted disabled switches, grouped cards, two provider rows and Learn more. WinUI keeps a Cloud navigation header, uses native toggles and offers a manual key alongside device authorization. A private XAML host rendered this state at 540 × 800 and 1280 × 820 logical units at 100%, 150% and 200%.

Pinned references include [DebridSettingsPage](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/settings/DebridSettingsPage.kt), [DebridSettings](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/domain/src/commonMain/kotlin/com/nuvio/app/features/debrid/DebridSettings.kt), [DebridApiClients](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/debrid/DebridApiClients.kt) and [CloudLibraryModels](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/domain/src/commonMain/kotlin/com/nuvio/app/features/cloud/CloudLibraryModels.kt).
