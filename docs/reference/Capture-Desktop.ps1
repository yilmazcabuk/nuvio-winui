param(
    [Parameter(Mandatory)][string] $DesktopRoot,
    [switch] $GuestHome,
    [int] $Width = 1280,
    [int] $Height = 820
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $DesktopRoot).Path
$exe = (Resolve-Path -LiteralPath (Join-Path $root 'composeApp/build/compose/binaries/main-release/app/Nuvio/Nuvio.exe')).Path
$mode = if ($GuestHome) { 'home' } else { 'sign-in' }
$dir = Join-Path $root ("build/winui-reference/{0}-{1}" -f $mode, [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path "$dir/Nuvio" | Out-Null
@"
was_maximized=false
was_fullscreen=false
window_x=32
window_y=32
window_width=$Width
window_height=$Height
"@ | Set-Content -LiteralPath "$dir/Nuvio/nuvio_window_state.properties" -Encoding ascii
$environment = @{
    APPDATA = $dir
    LOCALAPPDATA = $dir
    WEBVIEW2_USER_DATA_FOLDER = "$dir/webview"
    JAVA_TOOL_OPTIONS = '-Duser.home="' + $dir + '" -Duser.language=en -Duser.country=US'
    _JAVA_OPTIONS = $null
    JDK_JAVA_OPTIONS = $null
    NUVIO_DESKTOP_SMOKE_PLAYER_URL = $null
}
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class NuvioCapture {
    [StructLayout(LayoutKind.Sequential)]
    public struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out Rect r);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hWnd, IntPtr dc, uint flags);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr value);
}
"@
$server = $null
if ($GuestHome) {
    $guest = '00000000-0000-4000-a000-000000000001'
    "anonymous_user_id=$guest" | Set-Content "$dir/Nuvio/nuvio_auth.properties" -Encoding ascii
    $profiles = @{
        userId = $guest; activeProfileIndex = 1; hasEverSelectedProfile = $true; rememberLastProfileEnabled = $true
        profiles = @(@{id='00000000-0000-4000-a000-000000000002'; user_id=$guest; profile_index=1; name='Guest'; pin_enabled=$false})
    }
    "profiles=$($profiles | ConvertTo-Json -Depth 8 -Compress)" | Set-Content "$dir/Nuvio/nuvio_profiles.properties" -Encoding ascii
    $port = Get-Random -Minimum 49000 -Maximum 59000
    $base = "http://127.0.0.1:$port"
    'installed_addon_urls_1=["' + $base + '/manifest.json"]' | Set-Content "$dir/Nuvio/nuvio_addons.properties" -Encoding ascii
    $web = "$dir/serve"
    New-Item -ItemType Directory -Path "$web/catalog/movie" | Out-Null
    $assets = @('eclipse', 'ember', 'glacier', 'lagoon', 'orchid')
    $titles = @('The Last Eclipse','After the Fire','Ice Wanderers','A Blue Horizon','Orchid Valley','The Hidden Side','Beyond the Ashes','Snowfall','Reef Secrets','Plum Season')
    foreach ($asset in $assets) {
        Copy-Item -LiteralPath "$root/../nuvio-api/crates/api/assets/$asset.jpg" -Destination "$web/$asset.jpg"
    }
    $catalogs = @(
        @{id='films'; type='movie'; name='Featured documentaries'},
        @{id='new'; type='movie'; name='New releases'}
    )
    @{id='local.test';version='1.0.0';name='Studio';types=@('movie');resources=@('catalog');catalogs=$catalogs} | ConvertTo-Json -Depth 8 | Set-Content "$web/manifest.json"
    foreach ($catalog in $catalogs) {
        $list = foreach ($index in 0..9) {
            $i = if ($catalog.id -eq 'films') { $index } else { 9 - $index }
            $picture = "$base/$($assets[$i % 5]).jpg"
            @{
                id="movie-$i"; name=$titles[$i]; type='movie'; poster=$picture; background=$picture
                releaseInfo='2025'; runtime='93 min'; genres=@('Nature','Documentary'); imdbRating='8.1'
                description='An expedition follows a team of researchers as they document the changing landscape at the edge of the world.'
            }
        }
        @{metas=$list} | ConvertTo-Json -Depth 8 | Set-Content "$web/catalog/movie/$($catalog.id).json"
    }
    $server = Start-Process -FilePath python -WindowStyle Hidden -WorkingDirectory $web -ArgumentList "-I -m http.server $port --bind 127.0.0.1" -PassThru -RedirectStandardError "$dir/http.err"
}
$launcher = $null
$app = $null
try {
    if ($server) {
        $ready = $false
        for ($attempt = 0; $attempt -lt 50; $attempt++) {
            Start-Sleep -Milliseconds 100
            if ($server.HasExited) { throw "Fixture server failed. Check $dir/http.err" }
            try {
                $manifest = Invoke-RestMethod -Uri "$base/manifest.json" -TimeoutSec 1 -NoProxy
                if ($manifest.id -eq 'local.test') { $ready = $true; break }
            } catch { continue }
        }
        if (!$ready) { throw "Fixture server unavailable." }
    }
    $launcher = Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe) -Environment $environment -PassThru -WindowStyle Hidden -RedirectStandardError "$dir/app.err" -RedirectStandardOutput "$dir/app.out"
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        Start-Sleep -Milliseconds 100
        if ($launcher.HasExited) { throw "Application exited early. Check $dir/app.err" }
        $child = Get-CimInstance Win32_Process -Filter "Name='Nuvio.exe' and ParentProcessId=$($launcher.Id)"
        if ($child) { $app = Get-Process -Id $child.ProcessId }
    } while (!$app -and $timer.Elapsed.TotalSeconds -lt 12)
    if (!$app) { throw "Cannot locate the launched Nuvio child process." }
    do {
        Start-Sleep -Milliseconds 100
        $app.Refresh()
        if ($app.HasExited) { throw "Nuvio exited early. Check $dir/app.err" }
    } while (!$app.MainWindowTitle.StartsWith('Nuvio') -and $timer.Elapsed.TotalSeconds -lt 25)
    if (!$app.MainWindowTitle.StartsWith('Nuvio')) { throw "Nuvio window unavailable." }
    $handle = $app.MainWindowHandle
    foreach ($offset in 8, 15) {
        while ($timer.Elapsed.TotalSeconds -lt $offset) { Start-Sleep -Milliseconds 100 }
        $oldDpi = [NuvioCapture]::SetThreadDpiAwarenessContext(-4)
        try {
            $rect = [NuvioCapture+Rect]::new()
            if (![NuvioCapture]::GetWindowRect($handle, [ref]$rect)) { throw "Nuvio bounds unavailable." }
            $bitmap = [Drawing.Bitmap]::new(($rect.Right - $rect.Left), ($rect.Bottom - $rect.Top))
            $target = "$dir/$mode-$offset.png"
            try {
                $graphics = [Drawing.Graphics]::FromImage($bitmap)
                try {
                    $dc = $graphics.GetHdc()
                    try {
                        if (![NuvioCapture]::PrintWindow($handle, $dc, 2)) { throw "Window capture failed." }
                    } finally { $graphics.ReleaseHdc($dc) }
                } finally { $graphics.Dispose() }
                $bitmap.Save($target, [Drawing.Imaging.ImageFormat]::Png)
                Write-Output "$target ($($bitmap.Width) x $($bitmap.Height), $([NuvioCapture]::GetDpiForWindow($handle)) DPI)"
            } finally { $bitmap.Dispose() }
        } finally { [void][NuvioCapture]::SetThreadDpiAwarenessContext($oldDpi) }
    }
} finally {
    if ($app -and !$app.HasExited) {
        [void]$app.CloseMainWindow()
        if (!$app.WaitForExit(4000)) { $app.Kill() }
    }
    if ($server -and !$server.HasExited) { $server.Kill($true) }
    if ($launcher -and !$launcher.WaitForExit(3000)) { $launcher.Kill() }
}
