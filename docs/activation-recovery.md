# Windows activation and recovery checks

Run these checks from PowerShell on Windows x64 after [extracting and verifying the administrative image](windows-installer.md#build-and-inspect). Keep the administrative MSI database beside `PFiles64`. The commands use `$image` from the extraction step and create separate build outputs under `artifacts`.

## Run against the release image

```powershell
$run = 'artifacts/activation-recovery-' + [guid]::NewGuid().ToString('N')
dotnet restore tests/InstallerImage --locked-mode --artifacts-path "$run/probe"
if ($LASTEXITCODE) { throw 'Installer probe restore failed.' }
dotnet publish tests/InstallerImage -c Release -r win-x64 --self-contained true --no-restore `
    --artifacts-path "$run/probe" -o "$run/check"
if ($LASTEXITCODE) { throw 'Installer probe build failed.' }
$probe = (Resolve-Path "$run/check/InstallerImage.exe").Path
& $probe --isolated-tray $image
if ($LASTEXITCODE) { throw 'Hidden Guest activation failed.' }
& $probe --isolated-recovery $image
if ($LASTEXITCODE) { throw 'Interrupted playback recovery failed.' }
```

Both modes create a [private desktop](../tests/InstallerImage/IsolatedActivation.cs) and a fresh GUID sandbox under `Nuvio.WinUI\Preview\Sandboxes`. Clients inherit a System32-only search path and an external HTTP proxy pointing to an unused loopback port. The probes start the client directly. They leave installed products, notification icons, real profiles and protocol associations untouched.

* [Hidden Guest](../tests/InstallerImage/TrayAcceptance.cs) sets the synthetic preference to close to tray. Release sandboxes suppress notification icons, so the test hides the Guest frame with `SW_HIDE`. A new client forwards a link to the hidden owner. The check requires the original process, window handle, IPC descriptor and exclusive profile lock. UI Automation must find the Downloads page for `nuvio://downloads` or the exact HTTPS manifest address for `stremio://127.0.0.1:1/manifest.json`. The test leaves the provider disconnected. Closing with no tray must exit cleanly.
* [Interrupted playback](../tests/InstallerImage/Recovery.cs) waits for a durable checkpoint and launch hint while Flyleaf plays a silent local [150-second clip](../tests/Nuvio.Tests/Fixtures/resume.mp4). A second Guest must forward to the owner and exit. After matching the child process, window and sandbox, the probe terminates that child. The lock must become available even though the old IPC descriptor remains. The next launch uses `--guest` without a media path. It must replace the stale descriptor and display the real resume action. UI Automation invokes it. The final saved position must exceed both the original checkpoint and the entire second process's elapsed playback opportunity.

## Exercise the close handler

Explorer has no notification area on the private desktop. The optional [test owner](../tests/Tray.Native/TrayOwner.cs) uses a separate WinUI entry point and an in-memory `ITrayIcon`. It accepts only a private Guest launch. It reports an available icon on first close and an unavailable icon on second close. The normal window, close handler, activation code and IPC path run unchanged. Both sending clients still come from the verified release image.

```powershell
$target = (Resolve-Path tests/Tray.Native/Tray.targets).Path
dotnet build src/Nuvio.Desktop/Nuvio.Desktop.csproj -c Release --artifacts-path "$run/window" `
    -p:RestoreLockedMode=true -p:CustomAfterMicrosoftCommonTargets="$target"
if ($LASTEXITCODE) { throw 'Private tray owner build failed.' }
$owner = (Resolve-Path "$run/window/bin/Nuvio.Desktop/release_win-x64").Path
& $probe --isolated-tray $image $owner
if ($LASTEXITCODE) { throw 'Close-to-tray restore failed.' }
```

The test moves each Guest window entirely beyond the virtual desktop, posts `WM_CLOSE` and waits for a hidden window holding the same profile lock. A forwarded link must expose the original frame with a 128 × 24 region of its caption inside the monitor work area. The next close must exit and remove the IPC descriptor. The separate [shell activation check](windows-integration.md#shell-activation-from-an-extracted-msi) also moves a window offscreen immediately before minimizing it.

## Observed results

The x64 `0.1.45-beta` development MSI had SHA-256 `de9efefa0b75ae90bc92c32163fc6b55763d2c9aaa2deb03c5a17959e78e1124`. All 966 extracted files matched the published payload. With probes through `412d462`, both schemes reached the expected controls in both tray modes. In the test owner, the frame moved from (2816, 48), outside all monitors, to (320, 149) with a reachable caption on both runs. Both subsequent closes exited cleanly.

The interrupted Guest recovered from 14,750 ms to 18,750 ms. It loaded the bundled CLR, WinUI and FFmpeg libraries in both sessions and removed the replacement IPC descriptor at shutdown. The probes removed their synthetic profiles on success.

These checks simulate icon availability and a lost monitor. Physical tray interaction, a hot-unplugged display, a machine power failure and native crash dump capture require separate testing. The [Explorer probe](windows-integration.md#explorer-and-display-wake) covers native notification registration and the Open callback.
