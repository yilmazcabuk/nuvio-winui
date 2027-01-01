# Offline helper verification

The [self-contained Windows check](../tests/OfflineHelpers/Program.cs) reuses the same test cases as the headless suite. It is separate from the client and its installer. It requires an extracted or installed x64 client from the same build. The runner compares SHA-256 hashes before using any fixture. This prevents an older test copy of a helper from passing on behalf of a changed release.

## Build on the development machine

Use one clean checkout for the [client, MSI and administrative image](windows-installer.md#build-and-inspect) and the verification folder. A new commit can change the version metadata of an otherwise identical assembly. Use the same Release configuration and debugging options for both publishes. Keep `$image` from the extraction step in the same PowerShell session.

```powershell
dotnet restore tests/OfflineHelpers --locked-mode
if ($LASTEXITCODE) { throw 'Helper restore failed.' }
dotnet publish tests/OfflineHelpers -c Release -r win-x64 --self-contained true --no-restore `
    -p:DebugType=None -o artifacts/offline-helpers
if ($LASTEXITCODE) { throw 'Helper publish failed.' }
& ./artifacts/offline-helpers/OfflineHelpers.exe $image
if ($LASTEXITCODE) { throw 'Offline verification failed.' }
```

## Repeat on the disconnected machine

Copy the complete verification folder separately from the client. With networking disconnected, launch `OfflineHelpers.exe` directly and pass the local folder containing `Nuvio.Desktop.exe`. Run this alongside the [installed app checks](windows-installer.md#actual-installation-on-disposable-systems). Retain the console output and the release checksum.

- The provider check runs independent Jint interpreters with simulated HTTP responses.
- The torrent check transfers a fixture through a local peer, compares the bytes and seeks through the loopback stream.
- The subtitle check installs the embedded speech model in a temporary profile, measures a known offset in a synthetic dialogue clip and rejects silence.
- The final check inspects the loaded CLR and FFmpeg paths in the test process and rejects retired runtimes.

The runner restricts its own search path to System32, clears Java and .NET home variables and directs proxy-aware external HTTP to a disabled loopback address. This leaves the machine configuration unchanged. The tests need loopback. An HTTP proxy does not isolate all network traffic. The local development run establishes component behavior with the bundled runtime. The separate clean Windows test without an SDK or JDK remains necessary.
