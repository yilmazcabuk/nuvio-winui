![Nuvio for Windows with split player controls over a mountain lake at sunset](.github/social-preview.png)

# Nuvio WinUI

This is the Windows client rewrite in C# and WinUI 3. The [solution](Nuvio.slnx) builds the core, platform adapters and desktop executable together. The existing Nuvio API remains a separately deployed service.

**Development preview.** Browse catalogs, organize collections, play local or remote media, save offline copies and join a watch party. Native accounts sync saved titles, streaming progress, watched status and WinUI preferences. All 12 themes are available to everyone, including offline guests. See the [roadmap](docs/roadmap.md) and [34-area checklist](docs/rewrite-checklist.md) for the full migration.

## Screenshots

The Home tab and Play button match the featured artwork. Here they pick up the teal from *A Blue Horizon* in the sample catalog.

![Nuvio Home with A Blue Horizon featured above Continue Watching cards and their progress bars](docs/reference/winui/featured-continue.png)

| Series details | Library |
| --- | --- |
| ![The Last Eclipse with a season picker and four episode thumbnails](docs/reference/winui/split-series.png) | ![Saved movies in a poster grid with filters for title type and watch status](docs/reference/winui/library-filters.png) |

| Player controls | Appearance settings |
| --- | --- |
| ![Player timeline above separate groups for volume, playback and viewing options](docs/reference/winui/split-player.png) | ![Top bar and sidebar previews with the Violet theme selected](docs/reference/winui/settings-sections.png) |

<details>
<summary>See how the layout adapts to narrow windows</summary>

| Home | Series details | Library |
| --- | --- | --- |
| ![Compact Home with icon tabs and a featured title pager](docs/reference/winui/featured-eclipse-compact.png) | ![Series description and actions stacked above the episode list](docs/reference/winui/split-series-compact.png) | ![Two-column library with compact filter and sort buttons](docs/reference/winui/library-filters-compact.png) |

</details>

## Design system

Explore the [WinUI design system](docs/design-system.md) or run `./tools/Show-DesignSystem.ps1` to try the split controls and all twelve profile themes in the Featured and Playback views. Use `-Screens` to render desktop and compact previews of sign-in, Home, Details, Settings and Library with offline sample data. Both modes leave your accounts and preferences untouched.

## Build on Windows x64

Use Git LFS and a .NET 11 SDK matching [global.json](global.json). Run the following in PowerShell from the repository root.

```powershell
git lfs pull
dotnet restore Nuvio.slnx --locked-mode
dotnet run --file tools/VerifyPublish.cs -- --native
dotnet build Nuvio.slnx -c Release --no-restore
dotnet test tests/Nuvio.Tests -c Release --no-build
dotnet publish src/Nuvio.Desktop -c Release -r win-x64 --self-contained true --no-restore -p:DebugType=None -o artifacts/win-x64
dotnet run --file tools/VerifyPublish.cs -- artifacts/win-x64
./artifacts/win-x64/Nuvio.Desktop.exe
```

Keep the publish folder together. It includes .NET, the Windows App SDK, WinUI views, localized resources, fonts and the [Flyleaf playback libraries](native/win-x64/FFmpeg/NOTICE.md). The [Windows workflow](.github/workflows/windows-ci.yml) checks the native hashes, builds the [preview MSI](docs/windows-installer.md) and compares the administrative image with the published files. The build requires no Kotlin, Java or Rust toolchain or sibling repository.

**Use the unpackaged preview to test alongside the Kotlin release.** The MSI shares its upgrade identity and will replace that installation. See [Stage 6 results](docs/stage6.md) and the [Windows recovery procedure](docs/windows-installer.md#actual-installation-on-disposable-systems). Keep the archived Kotlin MSI outside both checkouts.

## Try the preview

- Expand [**Settings → On this PC → Updates**](docs/reference/winui/settings-updates.png) to check for updates or select a channel. Choose **Save** to keep your channel and launch preferences. [Release instructions](docs/updates.md) cover the public feed, signing and verification.
- Select **Continue Without Account** and **Open video**. In a populated profile, use **Library → Open video**. The app stores the path without copying the video. Removing the library entry leaves the file on disk.
- The player supports Space to pause, Left and Right to seek, M to mute, F for fullscreen and Escape to return. The existing progress rules ignore known durations below 121 seconds and mark titles watched at 90%. For a repeatable resume check, use the bundled 150-second silent blue clip.
- Open **Audio** or **Subtitles** to choose tracks, load a local file, adjust delays or add a second caption line. [Subtitle sync](docs/alignment.md) can compare local tracks or estimate timing from speech. The model runs locally. Track choices, delays and video brightness are private to the profile on this PC.
- For a catalog movie or episode, choose **Subtitles → Add-ons** on either caption line. Nuvio asks enabled, compatible add-ons for matches using the video ID and any available release filename, hash and size. Preferred languages appear first. Search by language, provider or release and choose a result to download its text track. Nuvio removes temporary subtitle files when the player closes.
- Open **Video settings** for fit, per-video rendering options and motion preferences. Press **P** for picture in picture. **Sources** changes streams while retaining progress. **Next episode** appears for eligible episodes. Local videos can open in another player through the Windows app picker.
- Hover over a featured title or select **Trailer** in Details for supported direct previews. They start muted and never create viewing history. **Trailer on YouTube** opens the public link only when selected.
- For a self-hosted account, open **Server connection** and choose an HTTPS server or a local loopback server. Sign in with your email and password. Native servers use discovery v2 with API v1 and can optionally allow registration. A PIN-protected profile must be unlocked before its library loads.
- Legacy discovery v1 supports temporary email sign-in to a same-origin Supabase service. Leave **Stay signed in on this PC** unchecked. The client can read profiles and saved titles. Changes to playback and preferences stay on this PC.
- To restore an account on startup, select **Stay signed in on this PC** in **Server connection** before signing in. The [Remember Last Profile](docs/profile-acceptance.md) checkbox can reopen that profile on the next start. Protected profiles still require a PIN. Retry a temporary connection failure from the sign-in screen. Choosing a new server verifies its capabilities before forgetting the previous saved sign-in. Use **Sign Out** to remove a saved sign-in or **Server connection → Forget sign-in** to retry local removal without contacting the server.

### Profiles, saved titles and preferences

**Use a disposable account for testing.** Native profile edits, confirmed deletions, saved titles, streaming history and preferences reach the selected server. A test data folder isolates local files only.

- Select **Manage Profiles** to create or edit a profile, choose public artwork or manage a PIN. Deleting a secondary profile requires confirmation. The primary profile cannot be deleted.
- Open an add-on title and select **View Details → More actions → Add to library**. Removing a saved title leaves the provider catalog intact. Guest saves stay local. The offline fixture catalog has a fixed list of titles.
- Native library, playback and preference edits are saved locally first. Reopening the profile checks a fresh snapshot after loading local data. The first sync after 30 minutes checks another snapshot to catch late server commits. Select **Settings → Profile → Sync now** to refresh immediately. Sign-in and profile selection require a connection. If the server confirms the selected profile disappeared, changed owners or changed its PIN requirement, the app stops syncing and refreshes the profile picker.
- Use **More actions** to mark a movie watched or hide a resume point. Use the episode chooser to update a single episode. Hiding a synced position removes it from the server. Restore it on a device that retained the checkpoint. Play counts stay local.
- For a series with a connected add-on, finish an episode or mark it watched. **Continue Watching** suggests the next episode. A newer resume point takes priority. Use **More actions** in Details to hide or restore the suggestion. Native WinUI clients sync this choice separately from the watched mark.
- In **Settings → Home → Continue Watching**, choose [Card, Wide or Poster](docs/reference/README.md#reproduce-the-continue-watching-fixture). **Default** sorts by recent activity. **Streaming Style** puts future episodes last by release date. **Separate Upcoming Row** gives them their own shelf. **On Select** opens streams, details, or details for upcoming episodes only. Local videos resume directly when you choose streams.
- Next Up uses the furthest completed episode by default. Turn this off for a rewatch. **Show unaired Next Up episodes** includes future episodes in the current season and known new-season releases up to seven calendar days ahead. A new season needs a release date. **Prefer episode thumbnails** uses available episode artwork on Card and Wide.
- **Show premieres** is on by default. For a saved series you haven't started, Home can suggest S1 E1 within seven days of release. Future premieres also require **Show unaired Next Up episodes**. Use **More actions** in Details to hide or restore a suggestion without changing watched status.
- Turn on [**Blur unwatched episodes**](docs/reference/winui/continue-options.png) to obscure unwatched episode thumbnails on Card and Wide. Posters and series artwork stay clear. The default is off.
- **Resume prompt on launch** is on by default. If you close the app during playback, the next visit to that profile can show a [15-second prompt](docs/reference/winui/resume-prompt.png). Select Play to resume or press Escape to dismiss. Closing the player before leaving the app clears the prompt.
- Open **Settings** from the profile menu. You can switch pages while editing. Choose **Save** to keep your changes or **Cancel** to discard them. Canceling a reset or import preview restores your earlier draft.
- Under **Appearance**, choose **Top Bar** or **Sidebar**, expand **Color theme** to compare the 12 palettes, or turn on **AMOLED Black**. For **Details page layout**, choose **Cinematic** for a larger backdrop or **Compact** (the default) to see more episodes.
- Under **Home**, choose **Cinematic** for larger featured artwork, **Balanced** (the default) for a mix of artwork and titles or **Compact** for smaller posters and more rows. Featured rotation and Continue Watching are independent of the layout. **Playback** includes fullscreen playback, audio and subtitles.
- Under **On this PC**, select an app icon to preview it on the taskbar. **Save** applies it to this device. **Update shortcuts** asks for confirmation before changing matching Desktop and Start menu shortcuts.
- To change the order of saved titles or show only watched or unwatched titles, use **Sort Order** and **Filters** in the **Library** toolbar.
- Search Settings for **tray**, **reduce motion** or **update channel** to find options under **On this PC**. [**Windows**](docs/reference/winui/settings-windows.png) and **Updates** expand in place. Switching between them keeps your edits until you choose **Save** or **Cancel**.
- Choose **Settings → On this PC → Windows → Reduce motion** to skip the launch animation, transitions, automatic featured rotation and hover previews on this PC. Turning off animation effects in Windows also reduces motion. The player's own motion setting applies during playback. See the [motion checks](docs/motion.md).
- In [**Settings → Playback**](docs/reference/winui/playback-languages.png), choose preferred and secondary languages for audio and subtitles. Audio starts with the device language. Both secondary choices and the preferred subtitle language default to **None**. A secondary language still applies if you choose **Default (media file)** for audio or **None** for preferred subtitles. Choose **Original language** to follow a title’s language metadata. If unavailable, the primary choice falls back to your device language. **Use forced subtitles** selects only forced captions when the audio matches your preferred language. To disable all captions, choose **None** for both subtitle languages and turn off **Use forced subtitles**.
- Under **Settings → Profile → Privacy**, turn on **Remember recent searches** to keep up to ten successful searches per profile on this PC. Turning this off hides the list. Clear the list in Search to delete it. Only the on/off preference syncs.
- Open **Settings → Profile** to sign out or return to sign-in, restore defaults, or transfer 26 preferences as JSON. Review imported values and choose **Apply import** to save. Transfers exclude search terms, credentials, providers and playback history. Native sync uses the separate `settings/winui` document, leaving Kotlin's `settings/desktop` untouched. When two devices edit settings, compatible servers reject stale writes and WinUI merges the latest changes once. A second conflict leaves the edits pending for **Sync now**. See [sync recovery](docs/sync-recovery.md) for older servers.

### Try a streaming add-on

1. Select **Connect an add-on** on empty Home or open **Settings → Connections → Sources → Add-ons**. Enter a trusted HTTPS manifest URL or use loopback HTTP for development. Native accounts can also choose a server-supplied address from **Profile add-ons**. Check the origin and choose **Connect**.
2. Use **Settings → Connections → Sources → Add-ons** to install another provider, refresh the selected manifest, reorder, disable or remove a provider. These choices are local to this profile. Reading a server list leaves it unchanged and never contacts its providers.
3. Browse the Home shelves or open **Search** to filter by type, catalog or genre. Pick a title, open Details and choose a movie or episode. Select a specific stream or use **Autoplay** to try ranked sources until one starts. A manual choice stays on the selected stream.
4. Close during playback, reopen the same profile and resume. Sources are resolved again. For series, the chooser matches season and episode numbers across providers. A provider with ambiguous episode IDs cannot supply that match.

In **Streams**, select a column heading or use **Sort by** in a narrow window. **Language** starts with your preferred audio languages. **Source** estimates quality from release tags, placing Remux, Blu-ray and WEB-DL ahead of camera captures. **Resolution**, **Size** and **Peers** compare numeric values. Select the heading again to reverse the order. Missing values stay at the end, and sorting leaves **Autoplay** unchanged.

Enabled providers can receive search terms, catalog requests and IDs for the titles and episodes you open. With Continue Watching enabled, Home can also request episode lists for Next Up, resume artwork and premieres. It checks the first 32 eligible series before continuing in the background, with up to four requests at once and a limit of 300 series per refresh. Premiere checks use up to 50 of those slots after active shows. Hidden suggestions skip the Next Up lookup. Turn off **Show Continue Watching** to stop these automatic requests. Account credentials stay separate. Exported preferences exclude hidden series IDs.

### More ways to browse and watch

- **Library → Collections** groups titles into ordered folders. Add a catalog to follow its current titles. Open **Calendar** in the profile menu for releases from saved or previously played series. [Details and calendar](docs/details-calendar.md) covers optional TMDB translations, spoiler settings and shuffle.
- **Library → More actions → Sources** gives quick access to Add-ons, Plugins, Media servers and Cloud library.
- **Settings → Connections → Sources → Plugins** installs or refreshes a repository you choose. Enable individual providers and save settings as a JSON object. Install only trusted scripts. Scripts can send their settings, title IDs and episode numbers to websites. The host supports a bounded subset of JavaScript and HTTP. It cannot run arbitrary desktop extensions.
- Open **Settings → Connections → Sources → Media servers** for direct playback from [Jellyfin, Emby, Plex and Silo](docs/servers.md). **Cloud library** connects to [TorBox or Premiumize](docs/cloud.md). Connecting an account leaves cached-link resolution off until you enable it.
- **Downloads** manages [direct transfers, torrents and Usenet](docs/transfers.md). Use the download button beside a direct stream or add a source from Downloads. Torrent transfers require explicit consent and can expose your IP to peers.
- **Settings → Connections → Tracking** links [Trakt, Simkl or MDBList](docs/tracking.md). Choose the source shown on Home separately from sharing playback activity.
- **Watch party** appears for [compatible native servers](docs/party.md). Share a link from the player or preview a code from the profile menu. Guests choose their own source or join without video. Follow the host to the next episode with the same room and chat. Use the sidebar to react, show when you’re away, wait for other viewers or hand over hosting. Voice starts muted and requires a new opt-in after switching streams.

### Try the offline fixtures

```powershell
$client = './artifacts/win-x64/Nuvio.Desktop.exe'
& $client --catalog (Resolve-Path tests/VisualFixtures).Path
& $client --play (Resolve-Path tests/Nuvio.Tests/Fixtures/resume.mp4).Path
& $client --guest
```

The first command opens an isolated offline catalog with ten synthetic titles. The second opens the test clip in the guest library. Close it after seeking, then use the third command to check Continue Watching and the resume time in Details. The catalog accepts an optional trailing `--play` with a full local file path to keep the test in its own profile.

## Boundaries and data

The [domain](src/Nuvio.Domain/) owns identity and progress rules. The [application layer](src/Nuvio.Application/) coordinates profile and playback workflows through ports. [Infrastructure](src/Nuvio.Infrastructure/), [Windows](src/Nuvio.Windows/) and [Media](src/Nuvio.Media/) contain the external implementations. [DesktopServices](src/Nuvio.Desktop/DesktopServices.cs) wires them to the WinUI client. [Architecture tests](tests/Nuvio.Tests/Architecture/DependencyTests.cs) check references, core API use and direct adapter calls in UI code.

Preview files live under `%LOCALAPPDATA%\Nuvio.WinUI\Preview`. Guest, offline catalog and server/account/profile data have separate directories. Local file paths, playback IDs, positions, watch counts, pending history changes, preferences and optional search terms are plain JSON. Local video paths and playback stay on this PC. The history store excludes stream URLs. Windows DPAPI protects provider configurations, plugin snapshots, saved collections, cached catalogs, saved titles, pending library edits, transfer queues and optional refresh credentials for the current Windows user. Downloaded media and captions remain readable files.

The optional launch prompt stores one local target in `resume-{slot}.json`. It contains the profile slot, catalog flag, title ID or local path and any season and episode numbers. The app consumes it once and looks up the current position in that profile's history.

To rehearse an upgrade, use the [offline migration tool](docs/migration.md) on copies. Opening a staged workspace with `--profile-copy` uses a separate guest profile. It never signs in or uploads the imported rows. The optional session archive recovers encrypted files for the original Windows user. WinUI requires a fresh sign-in.

Sign-in is temporary by default. A remembered account needs a reachable server to refresh its session and open the library. Guest Home can reopen cached titles offline. Remote artwork and playback still need their respective services. For isolated test runs, set `$env:NUVIO_TEST_PROFILE = [Guid]::NewGuid().ToString('N')` before launching. Keep that value across restarts or remove it with `Remove-Item Env:NUVIO_TEST_PROFILE` to return to the regular preview.

Flyleaf presents video directly below native WinUI controls. See [Stage 5 evidence](docs/stage5.md), [player controls](docs/player-controls.md), [Windows integration](docs/windows-integration.md) and [UI languages](docs/localization.md) for tested paths and remaining hardware checks. Use the existing release for daily use until upgrade and recovery testing is complete.

## References

The [visual fixtures](docs/reference/README.md) pin the original sources. The app icon, wordmark, provider marks, JetBrains Sans files and short video fixture come from the desktop reference. The catalog artwork comes from the API reference. The longer test clip was generated from a solid color at four frames per second. Keep the [license](LICENSE) and review third-party notices and runtime redistribution before releasing an installer.
