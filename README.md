# Nuvio WinUI

This is the Windows client rewrite in C# and WinUI 3. The [solution](Nuvio.slnx) builds the core, platform adapters and desktop executable together. The existing Nuvio API remains a separately deployed service.

**Development preview.** Watch a local file or direct stream, resume playback, manage profiles and save titles. Native accounts sync saved titles, streaming progress, watched status and WinUI preferences. All 12 themes are available to everyone, including offline guests. See the [roadmap](docs/roadmap.md) and [34-area checklist](docs/rewrite-checklist.md) for the full migration.

## Build on Windows x64

Use Git LFS and a .NET 11 SDK matching [global.json](global.json). Run the following in PowerShell from the repository root.

```powershell
git lfs pull
dotnet restore Nuvio.slnx --locked-mode
dotnet build Nuvio.slnx -c Release --no-restore
dotnet test tests/Nuvio.Tests -c Release --no-build
dotnet publish src/Nuvio.Desktop -c Release -r win-x64 --self-contained true --no-restore -o artifacts/win-x64
./artifacts/win-x64/Nuvio.Desktop.exe
```

Keep the publish folder together. It contains the Windows App SDK runtime, .NET, compiled XAML, resource index, fonts and libmpv. The [Windows workflow](.github/workflows/windows-ci.yml) checks those files and the native binary hash. No Kotlin, Java or Rust toolchain or sibling repository is required to build the app.

## Try the preview

- Select **Continue Without Account** and **Open video**. In a populated profile, use **Library → Open video**. The app stores the path without copying the video. Removing the library entry leaves the file on disk.
- The player supports Space to pause, Left and Right to seek, M to mute, F for fullscreen and Escape to return. The existing progress rules ignore known durations below 121 seconds and mark titles watched at 90%. For a repeatable resume check, use the bundled 150-second silent blue clip.
- For a self-hosted account, open the upper-left menu to choose an HTTPS server or a local loopback server. Native servers use discovery v2 with API v1. Password, registration and device linking depend on server capabilities. A PIN-protected profile must be unlocked before its library loads.
- Legacy discovery v1 supports temporary email sign-in to a same-origin Supabase service. Leave **Stay signed in on this PC** unchecked. The client can read profiles and saved titles. Changes to playback and preferences stay on this PC.
- To restore an account on startup, select **Stay signed in on this PC** in **Server connection** before signing in. The app still requires the profile PIN. Retry a temporary connection failure from the sign-in screen. Choosing a new server verifies its capabilities before forgetting the previous saved sign-in. Use **Sign Out** to remove a saved sign-in or **Server connection → Forget sign-in** to retry local removal without contacting the server.

### Profiles, saved titles and preferences

**Use a disposable account for testing.** Native profile edits, confirmed deletions, saved titles, streaming history and preferences reach the selected server. A test data folder isolates local files only.

- Select **Manage Profiles** to create or edit a profile, choose public artwork or manage a PIN. Deleting a secondary profile requires confirmation. The primary profile cannot be deleted.
- Open an add-on title and select **View Details → More actions → Add to library**. Removing a saved title leaves the provider catalog intact. Guest saves stay local. The offline fixture catalog has a fixed list of titles.
- Native library, playback and preference edits are saved locally first. Reopening the profile checks a fresh snapshot after loading local data. The first sync after 30 minutes checks another snapshot to catch late server commits. Select **Settings → Sync now** to refresh immediately. Sign-in and profile selection require a connection. If the server confirms the selected profile disappeared, changed owners or changed its PIN requirement, the app stops syncing and refreshes the profile picker.
- Use **More actions** to mark a movie watched or hide a resume point. Use the episode chooser to update a single episode. Hiding a synced position removes it from the server. Restore it on a device that retained the checkpoint. Play counts stay local.
- For a series with a connected add-on, finish an episode or mark it watched. **Continue Watching** suggests the next episode. A newer resume point takes priority. Use **More actions** in Details to hide or restore the suggestion. Native WinUI clients sync this choice separately from the watched mark.
- In **Settings → Continue Watching**, choose [Card, Wide or Poster](docs/reference/README.md#reproduce-the-continue-watching-fixture). **Default** sorts by recent activity. **Streaming Style** puts future episodes last by release date. **Separate Upcoming Row** gives them their own shelf. **On Select** opens streams, details, or details for upcoming episodes only. Local videos resume directly when you choose streams.
- Next Up uses the furthest completed episode by default. Turn this off for a rewatch. **Show unaired Next Up episodes** includes future episodes in the current season and known new-season releases up to seven calendar days ahead. A new season needs a release date. **Prefer episode thumbnails** uses available episode artwork on Card and Wide.
- **Show premieres** is on by default. For a saved series you haven't started, Home can suggest S1 E1 within seven days of release. Future premieres also require **Show unaired Next Up episodes**. Use **More actions** in Details to hide or restore a suggestion without changing watched status.
- Turn on [**Blur unwatched episodes**](docs/reference/winui/continue-options.png) to obscure unwatched episode thumbnails on Card and Wide. Posters and series artwork stay clear. The default is off.
- **Resume prompt on launch** is on by default. If you close the app during playback, the next visit to that profile can show a [15-second prompt](docs/reference/winui/resume-prompt.png). Select Play to resume or press Escape to dismiss. Closing the player before leaving the app clears the prompt.
- In **Settings**, choose a theme, pure black background, featured rotation, Continue Watching visibility, library order, watched filter and fullscreen playback. Choose **Done** to save.
- In [**Settings → Playback**](docs/reference/winui/playback-languages.png), choose preferred and secondary languages for audio and subtitles. Audio starts with the device language. Both secondary choices and the preferred subtitle language default to **None**. A secondary language still applies if you choose **Default (media file)** for audio or **None** for preferred subtitles. Choose **Original language** to follow a title’s language metadata. If unavailable, the primary choice falls back to your device language. **Use forced subtitles** selects only forced captions when the audio matches your preferred language. To disable all captions, choose **None** for both subtitle languages and turn off **Use forced subtitles**.
- **Remember recent searches** stores up to ten successful searches per profile on this PC. Turning it off hides the list. Clear the list in Search to delete it. Only the on/off preference syncs.
- Scroll to **Profile preferences** to restore defaults or transfer 23 preferences as JSON. Review imported values and choose **Apply import** to save. Transfers exclude search terms, credentials, providers and playback history. Native sync uses the separate `settings/winui` document, leaving Kotlin's `settings/desktop` untouched. WinUI reads back a changed document before clearing pending edits. If another client changes it during sync, check the result and use **Sync now** to reconcile.

### Try a streaming add-on

1. Select **Connect an add-on** on empty Home or in Settings. Enter a trusted manifest URL over HTTPS or loopback HTTP. Native accounts can also choose a server-supplied address from **Profile add-ons**. Check the origin, then select **Connect**. Reading the list never contacts an add-on. Plugin repositories are listed for reference only.
2. Choose a title on Home or in Search, then **View Details**. Select **Play** for a movie or **Choose episode** for a series. Pick a direct stream. The same chooser is available for supported titles in your account library.
3. Close during playback and reopen the same profile. Resume from the title or select another episode. The chooser checks the current provider's episode list and requests fresh sources.
4. Use **Settings → Manage add-on** to refresh, replace or remove the provider. A refresh keeps the previous shelf if its request fails. Replacing the provider clears that cache after the new provider loads successfully.

Each profile supports one active provider. Connecting, replacing or removing it changes this PC's selection. The server lists stay untouched. Home loads up to 100 titles from the first eligible catalog of each type, movie and series. Discovered titles appear separately from saved library entries. Stream-only providers can serve movies already in the library. Series also need episode metadata. Torrents, DRM, external resolvers and streams requiring custom headers remain outside the preview.

The selected add-on receives IDs of titles and episodes you request. With Continue Watching enabled, Home can also request episode lists for Next Up, resume artwork and premieres. It checks the first 32 eligible series before continuing in the background, with up to four requests at once and a limit of 300 series per refresh. Premiere checks use up to 50 of those slots after active shows. Hidden suggestions skip the Next Up lookup. Turn off **Show Continue Watching** to stop these automatic requests. Account credentials stay separate. Exported preferences exclude hidden series IDs.

```powershell
$client = './artifacts/win-x64/Nuvio.Desktop.exe'
& $client --catalog (Resolve-Path tests/VisualFixtures).Path
& $client --play (Resolve-Path tests/Nuvio.Tests/Fixtures/resume.mp4).Path
& $client --guest
```

The first command opens an isolated offline catalog with ten synthetic titles. The second opens the test clip in the guest library. Close it after seeking, then use the third command to check Continue Watching and the resume time in Details. The catalog accepts an optional trailing `--play` with a full local file path to keep the test in its own profile.

## Boundaries and data

The [domain](src/Nuvio.Domain/) owns identity and progress rules. The [application layer](src/Nuvio.Application/) coordinates profile and playback workflows through ports. [Infrastructure](src/Nuvio.Infrastructure/), [Windows](src/Nuvio.Windows/) and [Media](src/Nuvio.Media/) contain the external implementations. [DesktopServices](src/Nuvio.Desktop/DesktopServices.cs) wires them to the WinUI client. [Architecture tests](tests/Nuvio.Tests/Architecture/DependencyTests.cs) check references, core API use and direct adapter calls in UI code.

Preview files live under `%LOCALAPPDATA%\Nuvio.WinUI\Preview`. Guest, offline catalog and server/account/profile data have separate directories. Local file paths, playback IDs, positions, watch counts, pending history changes, preferences and optional search terms are plain JSON. Local video paths and playback stay on this PC. The history store excludes stream URLs. Windows DPAPI protects the selected manifest, cached catalog, saved library, pending library edits and optional refresh credential for the current Windows user.

The optional launch prompt stores one local target in `resume-{slot}.json`. It contains the profile slot, catalog flag, title ID or local path and any season and episode numbers. The app consumes it once and looks up the current position in that profile's history.

To rehearse an upgrade, use the [offline migration tool](docs/migration.md) on copies. Opening a staged workspace with `--profile-copy` uses a separate guest profile. It never signs in or uploads the imported rows. The optional session archive recovers encrypted files for the original Windows user. WinUI requires a fresh sign-in.

Sign-in is temporary by default. A remembered account needs a reachable server to refresh its session and open the library. Guest Home can reopen cached titles offline. Remote artwork and playback still need their respective services. For isolated test runs, set `$env:NUVIO_TEST_PROFILE = [Guid]::NewGuid().ToString('N')` before launching. Keep that value across restarts or remove it with `Remove-Item Env:NUVIO_TEST_PROFILE` to return to the regular preview.

The renderer currently produces 1280 × 720 software-composited frames. [Stage 5](docs/roadmap.md#player-acceptance) will replace libmpv with Flyleaf. Additional sync resources, advanced playback, full profile migration and MSI upgrade testing remain open. Use the existing release for daily use.

## References

The [visual fixtures](docs/reference/README.md) pin the original sources. The app icon, wordmark, JetBrains Sans files, short video fixture and x64 libmpv binary come from the desktop reference. The catalog artwork comes from the API reference. The longer test clip was generated from a solid color at four frames per second. Keep the [license](LICENSE) and review third-party notices and runtime redistribution before releasing an installer.
