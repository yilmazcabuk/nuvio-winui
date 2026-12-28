# Stage 6 · Windows release verification

**Hold distribution.** The WinUI-to-WinUI upgrade passed on disposable Windows. The [feature checklist](rewrite-checklist.md) has 33 of 34 rows checked. The full player matrix, direct Kotlin replacement and signed feed exercise remain open. The separate release gates below still apply.

## Installed Windows tests

[Windows CI at `ee63d85`](https://github.com/yilmazcabuk/nuvio-winui/actions/runs/52123400915) ran on 27 December 2026 from a clean Git LFS checkout on GitHub-hosted Windows Server 2025. Locked restore, the Release build, all 1,036 tests, the self-contained x64 publish and both MSI inspections passed. Nothing was published as a release. The [manual workflow](../.github/workflows/windows-ci.yml) built the second version from the same sources with a higher release number solely for this exercise.

| [Installed rehearsal](../tests/InstallerImage/Rehearsal.cs) | Result |
| --- | --- |
| Force a late failure before commit | Windows Installer returned the expected 1603. The injected error was present in the log. No product, shortcut, installation directory or owned handler remained. |
| Install `0.1.45-beta` and repair a removed assembly | Product 1.1.45 was registered once. The 966 installed files matched the administrative image by path and SHA-256 after each operation. |
| Launch the installed client | Both registered protocol classes opened cold, delivered a second link and restored the minimized window. The [silent local clip](../tests/Nuvio.Tests/Fixtures/resume.mp4) advanced from 13,500 to 17,250 ms across two launches. |
| Fail the upgrade to 1.1.46 | The rollback transform again returned the expected 1603. Windows recovered the previous product registration, shortcuts, protocol commands and all 966 original files. |
| Install the disposable `0.1.46-beta` successor | The sole registered release was 1.1.46. All 966 files matched the successor. Both protocol classes passed again. Playback advanced from 13,000 to 16,750 ms across two launches. |
| Remove the successor | Uninstall returned zero. Installation files and owned registrations were absent. No third-party Stremio command changed. |

Each operation checked synthetic pending Kotlin edits and a Windows-protected WinUI addition, removal and cursor. The [Shell probe](../tests/InstallerImage/Activation.cs) explicitly selected each registered class. It preserved system defaults. The [playback probe](../tests/InstallerImage/InstalledPlayback.cs) checked the installed CLR, WinUI and FFmpeg modules and required a clean shutdown. The playback probe restricted PATH to System32 and pointed the client’s HTTP proxies at an unused loopback port. The hosted machine still had developer tools and a network connection.

## Final preview on Windows 11

The final [Home release banner](updates.md#winui-acceptance) and its native tests followed the hosted run. The changes from `ee63d85` to `ad4b2ff` were limited to the Home view, update UI and two test files. The following results are for a separate clean checkout at `ad4b2ff` on Windows 11 Pro build 26300 with an RTX 4080 Laptop GPU and a single 240 Hz SDR display.

| Check | Result |
| --- | --- |
| [Build and test](../README.md#build-on-windows-x64) | LFS verification and locked restores passed. Release and WiX builds produced zero warnings and errors. All 1,036 tests passed with no skips. |
| Media and provider helpers | All 102 tests for players, scripts, downloads, torrents and alignment passed with Java unavailable on PATH, Java home variables cleared and a blocked HTTP proxy except for loopback. |
| [Native control host](player-controls.md#repeatable-checks) | 35 player checks including the 19 reference cases, nine profile checks, seven Explorer and wake checks and 15 update checks each in English and Arabic. All 81 passed. |
| [MSI](windows-installer.md) | Unsigned preview 1.1.45, 154,935,296 bytes. The verifier checked 123 required files including 24 views. All 966 files in the 460,429,448-byte extracted payload matched the publish directory. |
| Offline update and recovery | The real MSI and checksum passed the [simulated HTTP feed](../tests/InstallerImage/OfflineUpdate.cs). A read lock prevented modification. Disposal removed the staged copy. The pinned recovery MSI matched, the rollback transform replayed and the protected edit queue decrypted. |
| Extracted client | The [compact update dialog](reference/stage6/updates-compact.png) opened in an isolated Guest. All six private Shell launches passed. Flyleaf saved the first timer checkpoint at 14,750 ms and closed at 15,000 ms. Relaunch reached 19,250 ms. Both exits and sandbox cleanup passed. |

The local MSI SHA-256 is `de9efefa0b75ae90bc92c32163fc6b55763d2c9aaa2deb03c5a17959e78e1124`. Signing or rebuilding changes the manifest. The [publish checker](../tools/VerifyPublish.cs) inspected the public configuration and rejected private file types. A separate search of the extracted content and 13 local build logs found no developer credential in the checked token or private-key formats. FFmpeg contained null-terminated PEM header constants. Its binary hash matched the pinned input. Such checks cannot exclude arbitrary embedded secrets.

## Local verification at 41a72ac

This local Windows 11 preview supersedes the earlier package for testing. Windows CI covers the pushed revision listed below. The local checks used a detached checkout, administrative extraction and isolated Guest data. They left the original installation, file associations and system protocol defaults in place.

| Check | Observation |
| --- | --- |
| Release build | Git LFS, locked restores and native library checks passed. The solution and WiX builds had no warnings or errors. All 1,070 tests passed with zero skips. |
| Native WinUI | 140 checks passed. Player controls passed 40 in each of English and Arabic, update recovery passed 21 per language, profile restoration passed 11 and Explorer plus wake behavior passed seven. The separate [design checks](design-checks.md) cover 180 dialog layouts across 30 languages. |
| Unsigned package | `Nuvio-Windows-x64-0.1.45-beta.msi` has numeric version `1.1.45` and size 155,078,656 bytes. All 966 files in the administrative image matched the 460,968,718-byte self-contained publish. The verifier checked 123 required files including 24 views. All 29 satellite assemblies were present. |
| [Update rehearsal](updates.md#verification) | The checker rejected six private MSI variants, exercised the offline channels and verified cancellation cleanup. The Kotlin installer stayed local. Its pinned checksum passed and the rollback transform replayed on a private copy. The synthetic protected queue round trip passed. |
| [Offline helpers](offline-helpers.md) | All 28 shared binaries matched. Simulated provider requests, loopback transfer, seeking, shutdown, speech detection and subtitle timing passed. |
| [Activation and resume](activation-recovery.md) | Both private protocol registrations opened the cold and running client and restored offscreen and hidden windows. The client exited cleanly without a notification area. Offline Flyleaf playback resumed from 15,000 ms and reached 19,000 ms after normal exit. After forced exit the new owner replaced stale IPC and played from 14,750 to 18,750 ms. |

The package SHA-256 was `c679a8290a349f84404fd7af255a0355283c6a8ef069f0545ae17a695fb6d1cf` before and after testing. Direct replacement of an installed Kotlin client and a signed public update still require the [release checks](#before-release).

## Local verification at d2bbf99

[Windows CI on main](https://github.com/yilmazcabuk/nuvio-winui/actions/runs/52125487187) passed at `aaedbab`. Its 1,036 tests, administrative extraction, intentional installer failure, clean install, repair and removal cover the pushed revision. The following results are from a separate, detached checkout at `d2bbf99` on the Windows 11 workstation. The Kotlin MSI stayed local. The original installation and Windows protocol defaults stayed in place.

| Check | Result on this PC |
| --- | --- |
| Clean build | Git LFS and locked restores passed. The Release solution and WiX builds had no warnings or errors. All 1,057 tests passed with no skips, including the architecture checks. |
| WinUI | 35 player checks, nine profile checks, 15 update checks in each of English and Arabic, plus seven shell and wake checks passed. A [separate localization pass](localization.md#verification) exercised 18 states across Arabic, German and Greek. |
| Package | Unsigned x64 preview `0.1.45-beta`, MSI version `1.1.45`. The 154,992,640-byte installer produced 460,613,894 bytes in 966 files. Both the administrative image and the portable copy matched the published files byte for byte. The checker verified 123 required files including 24 views. |
| [Offline helpers](offline-helpers.md) | All 28 shared binaries matched. Self-contained script execution, torrent transfer, streaming seeks and speech alignment passed. Pointing the same tool at the earlier preview failed on the first mismatched assembly. |
| [Update rehearsal](updates.md#verification) | Six private MSI variants failed validation. The simulated feed exercised all channels, dismissal, recheck, a read lock and cancellation cleanup. The local Kotlin archive matched its pinned checksum. The transform replayed on a copy and the synthetic queue decrypted. The candidate checksum still matched afterward. |
| [Activation and resume](activation-recovery.md) | Six private Shell launches passed. Both schemes restored minimized offscreen windows and hidden Guest windows. A separate test owner exercised close to tray without an Explorer notification area. Normal exit saved 15,000 ms and relaunch reached 19,250 ms. A forced exit left a 14,750 ms checkpoint. The next owner replaced stale IPC, displayed Resume and reached 18,750 ms. |
| [Display and controls](display-timing.md#sustained-fullscreen-playback) | Two three-minute UHD runs used the attached WinUI timing host. A separate real playback run from the extracted preview preserved a paused picture through fullscreen at 2560 × 1600, picture in picture at 640 × 400, lock, unlock and both returns to 1920 × 1230. Transport buttons remained 72 × 72 physical pixels at 150% and the timeline remained 1826 × 45. |

The candidate SHA-256 is `386dcbc00f43fc42d6d593bb0bc008bf97081b0b473dd42d4ad59641977cffa3`. The 29 satellite assemblies and neutral resources were present. The test runner, private tray owner marker and retired runtime files were absent from the client. A targeted search of the payload and verification logs found no developer credential in the searched formats. Matches were null-terminated PEM headers and fragments within longer strings in the pinned FFmpeg libraries and the matching .NET 11.0.1 runtime assembly.

### Visual comparison

The earlier `ad4b2ff` preview and this build used separate synthetic profiles, the same private-desktop setup, English labels and 150% scaling. A first capture caught different focus states and an in-flight progress bar. For the comparison, UI Automation focused the same channel control in both builds and waited for the update check to finish before focusing the retry action. The following counts include all pixels with any channel difference. No region was masked.

| Screen | Size | Changed pixels | Largest 8-bit channel difference |
| --- | --- | ---: | ---: |
| Sign-in | 1920 × 1230 | 0 | 0 |
| Empty Guest Home | 1920 × 1230 | 40 | 1 |
| Update dialog | 1920 × 1230 | 4 | 1 |
| [Compact dialog](reference/stage6/updates-compact.png) | 640 × 904 | 0 | 0 |
| Unavailable update feed | 900 × 1000 | 28 | 2 |

No layout shift was observed in these five states. The comparison covers two WinUI builds. The remaining reference layouts and physical device checks stay open.

## Recovery and regression coverage

- [Update policy](../src/Nuvio.Domain/Updates/DesktopUpdate.cs) selects an unambiguous newer x64 release by channel. [Application tests](../tests/Nuvio.Tests/Updates/UpdateServiceTests.cs) exercise explicit confirmation, trust before shutdown, failed flush, cancellation and a failed handoff. [Feed tests](../tests/Nuvio.Tests/Updates/GitHubUpdatesTests.cs) cover missing or incorrect checksums and interrupted downloads. [Windows trust checks](../src/Nuvio.Windows/Updates/WindowsUpdateInstaller.cs) require the same trusted signer and the expected MSI identity.
- The [in-app notice](updates.md) uses a device preference. Automatic checks default to off. No background notification task or toast is registered. The native host exercised both reading directions and dismissal. The [profile tests](profile-acceptance.md) and [ported regressions](core-regressions.md) cover selection, late progress, shared stream lookups, watched batches and provider rollback.
- The [intermediate hosted run](https://github.com/yilmazcabuk/nuvio-winui/actions/runs/52122279068) exposed a frame read before an opening seek completed. `a02648f` waits for the requested frame and removes redundant startup work. One local parallel stress run crashed in native D3D11 teardown. The tests sharing Flyleaf's process-wide engine now use a single xUnit collection. Six consecutive 31-test reruns passed. The original color assertions remain. The [renderer lifetime follow-up](stage5.md#renderer-lifetime-and-fullscreen-follow-up) adds independent in-process playback under concurrent teardown. Continue monitoring native shutdown.

## Before release

1. Complete the [player and device matrix](stage5.md#remaining-release-checks), including HDR, mixed-DPI movement, audible sync, extended physical display testing, physical input, screen reader, tray interaction, actual Open With selection and live Discord. Finish the remaining full-screen translation, motion and performance comparisons.
2. Use the [local recovery image](legacy-recovery.md) in the [disconnected desktop exercise](windows-installer.md#actual-installation-on-disposable-systems). Test full offline startup without a JDK or SDK, failed Kotlin upgrade, restored Kotlin playback, direct migration and another WinUI upgrade. Review the [Windows Desktop assemblies required by Flyleaf](stage5.md#architecture-and-native-dependencies) against the single-runtime goal. Keep the reference release and API available.
3. Confirm font and mark redistribution, provider configuration, an approved signing identity and a public binary feed. Rehearse two signed versions through the [actual updater](updates.md#verification). Verify cancellation, rejected metadata, pending writes and restart on the final bits. Keep every feature available without a membership check.
