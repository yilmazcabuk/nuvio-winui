# Using Nuvio for Windows

Start with the [Windows preview](../README.md#build-on-windows-x64). To explore without an account or a provider, use the [offline fixtures](../README.md#try-the-offline-fixtures).

## Open a video and control playback

- Select **Continue Without Account** and **Open video**. In a populated profile, use **Library → Open video**. The app stores the path without copying the video. Removing the library entry leaves the file on disk.
- The player supports Space to pause, Left and Right to seek, M to mute, F for fullscreen and Escape to return. The existing progress rules ignore known durations below 121 seconds and mark titles watched at 90%. For a repeatable resume check, use the bundled 150-second silent blue clip.
- Open **Audio** or **Subtitles** to choose tracks, load a local file, adjust delays or add a second caption line. [Subtitle sync](alignment.md) can compare local tracks or estimate timing from speech. The model runs locally. Track choices, delays and video brightness are private to the profile on this PC.
- For a catalog movie or episode, choose **Subtitles → Add-ons** on either caption line. Nuvio asks enabled, compatible add-ons for matches using the video ID and any available release filename, hash and size. Preferred languages appear first. Search by language, provider or release and choose a result to download its text track. Nuvio removes temporary subtitle files when the player closes.
- Open **Video settings** for fit, per-video rendering options and motion preferences. Press **P** for picture in picture. **Sources** changes streams while retaining progress. **Next episode** appears for eligible episodes. Local videos can open in another player through the Windows app picker.
- Hover over a featured title or select **Trailer** in Details for supported direct previews. They start muted and never create viewing history. **Trailer on YouTube** opens the public link only when selected.

## Connect an account

- For a self-hosted account, open **Server connection** and choose an HTTPS server or a local loopback server. Sign in with your email and password. Native servers use discovery v2 with API v1 and can optionally allow registration. A PIN-protected profile must be unlocked before its library loads.
- Legacy discovery v1 supports temporary email sign-in to a same-origin Supabase service. Leave **Stay signed in on this PC** unchecked. The client can read profiles and saved titles. Changes to playback and preferences stay on this PC.
- To restore an account on startup, select **Stay signed in on this PC** in **Server connection** before signing in. The [Remember Last Profile](profile-acceptance.md) checkbox can reopen that profile on the next start. Protected profiles still require a PIN. Retry a temporary connection failure from the sign-in screen. Choosing a new server verifies its capabilities before forgetting the previous saved sign-in. Use **Sign Out** to remove a saved sign-in or **Server connection → Forget sign-in** to retry local removal without contacting the server.

## Profiles and saved titles

**Use a disposable account for testing.** Native profile edits, confirmed deletions, saved titles, streaming history and preferences reach the selected server. A test data folder isolates local files only.

- Select **Manage Profiles** to create or edit a profile, choose public artwork or manage a PIN. Deleting a secondary profile requires confirmation. The primary profile cannot be deleted.
- Open **View Details** for an add-on title. Choose **Add to library** from the available actions, expanding **More actions** if needed. Removing a saved title leaves the provider catalog intact. Guest saves stay local. The offline fixture catalog has a fixed list of titles.
- To change the order of saved titles or show only watched or unwatched titles, open **Library** and select the current sort order or **Filters**.
- Native library, playback and preference edits are saved locally first. Reopening the profile checks a fresh snapshot after loading local data. The first sync after 30 minutes checks another snapshot to catch late server commits. Select **Settings → Profile → Sync now** to refresh immediately. Sign-in and profile selection require a connection. If the server confirms the selected profile disappeared, changed owners or changed its PIN requirement, the app stops syncing and refreshes the profile picker.
- Use **More actions** to mark a movie watched or hide a resume point. Use the episode chooser to update a single episode. Hiding a synced position removes it from the server. Restore it on a device that retained the checkpoint. Play counts stay local.
- For a series with a connected add-on, finish an episode or mark it watched. **Continue Watching** suggests the next episode. A newer resume point takes priority. Use **More actions** in Details to hide or restore the suggestion. Native WinUI clients sync this choice separately from the watched mark.

## Continue Watching

- In **Settings → Home → Continue Watching**, choose [Card, Wide or Poster](reference/README.md#reproduce-the-continue-watching-fixture). **Default** sorts by recent activity. **Streaming Style** puts future episodes last by release date. **Separate Upcoming Row** gives them their own shelf. **On Select** opens streams, details, or details for upcoming episodes only. Local videos resume directly when you choose streams.
- Next Up uses the furthest completed episode by default. Turn this off for a rewatch. **Show unaired Next Up episodes** includes future episodes in the current season and known new-season releases up to seven calendar days ahead. A new season needs a release date. **Prefer episode thumbnails** uses available episode artwork on Card and Wide.
- **Show premieres** is on by default. For a saved series you haven't started, Home can suggest S1 E1 within seven days of release. Future premieres also require **Show unaired Next Up episodes**. Use **More actions** in Details to hide or restore a suggestion without changing watched status.
- Turn on **Blur unwatched episodes** to obscure unwatched episode thumbnails on Card and Wide. Posters and series artwork stay clear. The default is off.
- **Resume prompt on launch** is on by default. If you close the app during playback, the next visit to that profile can show a 15-second prompt. Select Play to resume or press Escape to dismiss. Closing the player before leaving the app clears the prompt.

## Settings

- Open **Settings** with the gear in the top bar or sidebar. You can switch pages while editing. Choose **Save** to keep your changes or **Cancel** to discard them. Canceling a reset or import preview restores your earlier draft.
- Under **Appearance**, choose **Top Bar** or **Sidebar**, expand **Color theme** to compare the 12 palettes, or turn on **AMOLED Black**. For **Details page layout**, choose **Cinematic** for a larger backdrop or **Compact** (the default) to see more episodes.
- Under [**Home**](reference/winui/settings-home.png), choose **Cinematic** for larger featured artwork, **Balanced** (the default) for a mix of artwork and titles or **Compact** for smaller posters and more rows. Featured rotation and Continue Watching are independent of the layout. **Playback** includes fullscreen playback, audio and subtitles.

### Personalise the interface

Open [**Settings → Appearance**](reference/winui/settings-presets.png). Choose Cinema, Minimal, Information rich, TV mode, Desktop or OLED. Use the preview selector to compare Home, Details and Player. The preview uses sample artwork and the current draft. **Save** applies the changes. **Cancel** discards them.

- **My presets** stores up to ten named combinations. Type a name and choose **Keep preset**. Using an existing name offers **Replace**. Use **Profile → Export** to share the preferences file, including the saved presets. The file also contains the other profile settings, including playback languages and the search history preference. Review it before sharing.
- **Colours, materials and scale** lets you follow the theme or Windows accent, or pick a colour using the colour picker or hex field. Turn off artwork matching to keep the same accent on Play and navigation. Choose a solid background, gradient, Acrylic or Mica. Windows may fall back to a solid background. AMOLED Black overrides the material. Adjust corners and the scale of browsing and playback independently of Windows display scaling.
- **Theme editor and transparency** changes backgrounds, panels, borders and the opacity of navigation, menus and player controls. Nuvio shades bright backgrounds and panels to keep text legible. Reset any colour to use the current theme again. Windows contrast themes take precedence.
- **Library and posters** changes shape, width, pointer effects, badges and progress indicators. Automatic width follows your layout. Resolution appears only when the video information or title supplies it.
- **Home → Edit Home** lets you drag rows or move them with arrows. Hide a catalogue here to keep it in Discover. Pin genres, completed downloads or unwatched titles. Choose a banner source and minimum height, hide the banner, switch logos to text, choose metadata fields and control trailer previews. Trending uses available trending or popular catalogues and falls back to automatic selection. Reduced motion still takes priority.
- **Home → Navigation** changes the order and labels of tabs and adds shortcuts to Downloads, Calendar, Collections and Watch Party when available. Sidebar expansion requires the sidebar layout. Narrow windows use icons or an overflow menu. Start on Home, Discover, Library or the last tab on this PC. Assign Ctrl shortcuts for navigation, Settings, Downloads, Calendar or Collections. Ctrl+F stays reserved for Search.
- **Library → More → Saved views** creates a smart collection from filters, year range, sort and layout. Pin it to Home to follow matching titles. Under a title’s **More actions → Custom artwork**, choose local images for the poster, backdrop and logo. Keep the files in place. Saved views and artwork paths stay with this profile on this PC.
- **Playback** includes control layout, toolbar buttons, seek intervals, shortcuts, episode behaviour, timeline and subtitle presets. For a timer, open **Video settings** during playback. See [player controls](player-controls.md).

### On this PC

- Under [**On this PC**](reference/winui/settings-pc.png), select an app icon to preview it on the taskbar. **Save** applies it to this device. **Update shortcuts** asks for confirmation before changing matching Desktop and Start menu shortcuts.
- Expand [**Settings → On this PC → Updates**](reference/winui/settings-updates.png) to check for updates or select a channel. Choose **Save** to keep your channel and launch preferences. [Release instructions](updates.md) cover the public feed, signing and verification.
- Search Settings for **tray**, **reduce motion** or **update channel** to find options under **On this PC**. [**Windows**](reference/winui/settings-windows.png) and **Updates** expand in place. Switching between them keeps your edits until you choose **Save** or **Cancel**.
- Choose **Settings → On this PC → Windows → Reduce motion** to skip the launch animation, transitions, automatic featured rotation and hover previews on this PC. Turning off animation effects in Windows also reduces motion. The player's own motion setting applies during playback. See the [motion checks](motion.md).

### Playback

- In [**Settings → Playback**](reference/winui/settings-playback.png), choose preferred and secondary languages for audio and subtitles. Audio starts with the device language. Both secondary choices and the preferred subtitle language default to **None**. A secondary language still applies if you choose **Default (media file)** for audio or **None** for preferred subtitles. Choose **Original language** to follow a title’s language metadata. If unavailable, the primary choice falls back to your device language. **Use forced subtitles** selects only forced captions when the audio matches your preferred language. To disable all captions, choose **None** for both subtitle languages and turn off **Use forced subtitles**.

### Profile and privacy

- Under **Settings → Profile → Privacy**, turn on **Remember recent searches** to keep up to ten successful searches per profile on this PC. Turning this off hides the list. Clear the list in Search to delete it. Only the on/off preference syncs.
- Open [**Settings → Profile**](reference/winui/settings-profile.png) to sign out or return to sign-in, restore defaults, or transfer profile preferences as JSON. Review imported values and choose **Apply import** to save. Transfers exclude search terms, credentials, providers and playback history. Native sync uses the separate `settings/winui` document, leaving Kotlin's `settings/desktop` untouched. When two devices edit settings, compatible servers reject stale writes and WinUI merges the latest changes once. A second conflict leaves the edits pending for **Sync now**. See [sync recovery](sync-recovery.md) for older servers.

## Try a streaming add-on

1. Select **Connect an add-on** on empty Home or open **Settings → Connections → Sources → Add-ons**. Enter a trusted HTTPS manifest URL or use loopback HTTP for development. Native accounts can also choose a server-supplied address from **Profile add-ons**. Check the origin and choose **Connect**.
2. Use **Settings → Connections → Sources → Add-ons** to install another provider, refresh the selected manifest, reorder, disable or remove a provider. These choices are local to this profile. Reading a server list leaves it unchanged and never contacts its providers.
3. Browse the Home shelves or open **Discover** to filter by type, catalog or genre. Pick a title, open Details and choose a movie or episode. Select a specific stream or use **Autoplay** to try ranked sources until one starts. A manual choice stays on the selected stream.
4. Close during playback, reopen the same profile and resume. Sources are resolved again. For series, the chooser matches season and episode numbers across providers. A provider with ambiguous episode IDs cannot supply that match.

In **Streams**, select a column heading or use **Sort by** in a narrow window. **Language** starts with your preferred audio languages. **Source** estimates quality from release tags, placing Remux, Blu-ray and WEB-DL ahead of camera captures. **Resolution**, **Size** and **Peers** compare numeric values. Select the heading again to reverse the order. Missing values stay at the end, and sorting leaves **Autoplay** unchanged.

Enabled providers can receive search terms, catalog requests and IDs for the titles and episodes you open. With Continue Watching enabled, Home can also request episode lists for Next Up, resume artwork and premieres. It checks the first 32 eligible series before continuing in the background, with up to four requests at once and a limit of 300 series per refresh. Premiere checks use up to 50 of those slots after active shows. Hidden suggestions skip the Next Up lookup. Turn off **Show Continue Watching** to stop these automatic requests. Account credentials stay separate. Exported preferences exclude hidden series IDs.

## More ways to browse and watch

- **Library → Collections** groups titles into ordered folders. Add a catalog to follow its current titles. Open **Calendar** in the profile menu for releases from saved or previously played series. [Details and calendar](details-calendar.md) covers optional TMDB translations, spoiler settings and shuffle.
- **Library → More actions → Sources** gives quick access to Add-ons, Plugins, Media servers and Cloud library.
- **Settings → Connections → Sources → Plugins** installs or refreshes a repository you choose. Enable individual providers and save settings as a JSON object. Install only trusted scripts. Scripts can send their settings, title IDs and episode numbers to websites. The host supports a bounded subset of JavaScript and HTTP. It cannot run arbitrary desktop extensions.
- Open **Settings → Connections → Sources → Media servers** for direct playback from [Jellyfin, Emby, Plex and Silo](servers.md). **Cloud library** connects to [TorBox or Premiumize](cloud.md). Connecting an account leaves cached-link resolution off until you enable it.
- **Downloads** manages [direct transfers, torrents and Usenet](transfers.md). Use the download button beside a direct stream or add a source from Downloads. Torrent transfers require explicit consent and can expose your IP to peers.
- **Settings → Connections → Tracking** links [Trakt, Simkl or MDBList](tracking.md). Choose the source shown on Home separately from sharing playback activity.
- **Watch party** appears for [compatible native servers](party.md). Share a link from the player or preview a code from the profile menu. Guests choose their own source or join without video. Follow the host to the next episode with the same room and chat. Use the sidebar to react, show when you’re away, wait for other viewers or hand over hosting. Voice starts muted and requires a new opt-in after switching streams.
