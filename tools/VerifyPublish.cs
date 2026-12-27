using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;

if (args.Length is not (1 or 2)) throw new ArgumentException("Specify the publish directory and optional installation.");
var source = Path.GetFullPath("src/Nuvio.Desktop");
var output = Path.GetFullPath(args[0]);
string[] required =
[
    "Nuvio.Desktop.exe", "Nuvio.Desktop.dll", "Nuvio.Desktop.pri", "Nuvio.Desktop.runtimeconfig.json",
    "Nuvio.Application.dll", "Nuvio.Domain.dll", "Nuvio.Infrastructure.dll", "Nuvio.Media.dll", "Nuvio.Windows.dll",
    "coreclr.dll", "hostfxr.dll", "Microsoft.UI.Xaml.dll", "Microsoft.WindowsAppRuntime.dll",
    "Assets/Wordmark.png", "Assets/Fonts/jetbrains_sans_regular.ttf", "Assets/Details/rating_tmdb.png",
    "Assets/Servers/jellyfin_logo.png", "Assets/Tracking/trakt_logo_wordmark.svg",
    "Assets/Tracking/simkl_logo_wordmark.svg", "Assets/Tracking/mdblist_logo.svg",
    "Jint.dll", "Acornima.dll", "MonoTorrent.dll", "MonoTorrent.Client.dll", "MonoTorrent.Dht.dll",
    "FlyleafLib.dll", "Flyleaf.FFmpeg.ABI.dll", "Vortice.Direct3D11.dll", "Vortice.DXGI.dll",
    "Vortice.MediaFoundation.dll", "Vortice.XAudio2.dll", "PresentationFramework.dll",
    "FFmpeg/LICENSE.txt", "FFmpeg/SHA256SUMS", "FFmpeg/NOTICE.md", "FFmpeg/COPYING.GPLv3", "audio_sync_NOTICE.md",
    "FFmpeg/Flyleaf.FFmpeg.ABI-LICENSE.txt", "FFmpeg/Vortice.Windows-LICENSE.txt",
    "FFmpeg/Vortice.Mathematics-LICENSE.txt", "FFmpeg/SharpGenTools-LICENSE.txt",
    "Plugins/LibAss/FlyleafLib.Plugins.LibAss.dll", "Plugins/LibAss/native/win-x64/ass.dll",
    "Plugins/LibAss/native/win-x64/LICENSES/libass.txt"
];
var views = Directory.EnumerateFiles(source, "*.xaml", SearchOption.AllDirectories)
    .Select(path => Path.GetRelativePath(source, path).Replace('\\', '/'))
    .Where(path => !path.StartsWith("obj/") && !path.StartsWith("bin/"))
    .Select(path => Path.ChangeExtension(path, ".xbf")).ToArray();
if (views.Length == 0) throw new InvalidDataException("WinUI source not found. Run from the repository root.");
var binaries = File.ReadLines("native/win-x64/FFmpeg/SHA256SUMS").Select(line => line.Split("  "))
    .ToDictionary(row => "FFmpeg/" + row[1], row => row[0], StringComparer.OrdinalIgnoreCase);
if (binaries.Count != 7) throw new InvalidDataException("Expected seven FFmpeg libraries.");
if (args is ["--native"])
{
    foreach (var (file, digest) in binaries)
        if (!Hash(Path.Combine("native/win-x64", file)).Equals(digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Invalid native dependency {file}. Check Git LFS before running tests.");
    Console.WriteLine($"Verified {binaries.Count} FFmpeg libraries before loading native code.");
    return;
}
var satellites = Directory.EnumerateFiles("src/Nuvio.Application/Localization", "Labels.*.resx")
    .Select(path => Path.GetFileNameWithoutExtension(path)["Labels.".Length..] + "/Nuvio.Application.resources.dll")
    .ToArray();
if (satellites.Length != 29) throw new InvalidDataException("Expected 29 locale satellites plus the default language.");
var expected = required.Concat(views).Concat(binaries.Keys).Concat(satellites).ToArray();

foreach (var root in args.Select(Path.GetFullPath))
{
    foreach (var relative in expected)
    {
        var file = new FileInfo(Path.Combine(root, relative));
        if (!file.Exists || file.Length == 0) throw new InvalidDataException($"Missing or empty {relative}");
        if (binaries.TryGetValue(relative, out var digest) && !digest.Equals(Hash(file.FullName), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"FFmpeg integrity check failed for {relative}");
        if (digest != null || relative.EndsWith("ass.dll") || relative.EndsWith(".exe"))
        {
            using var pe = new PEReader(file.OpenRead());
            if (pe.PEHeaders.CoffHeader.Machine != Machine.Amd64) throw new InvalidDataException($"Expected x64 {relative}");
        }
    }
    using var runtime = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "Nuvio.Desktop.runtimeconfig.json")));
    var included = runtime.RootElement.GetProperty("runtimeOptions").GetProperty("includedFrameworks")
        .EnumerateArray().Select(entry => entry.GetProperty("name").GetString()).ToHashSet();
    if (!included.IsSupersetOf(["Microsoft.NETCore.App", "Microsoft.WindowsDesktop.App"]))
        throw new InvalidDataException("The release must include the desktop runtime.");
    foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
    {
        var name = Path.GetFileName(path).ToLowerInvariant();
        if (name is "java.exe" or "javaw.exe" or "jvm.dll" or "nuvio_core.dll" || name.StartsWith("libmpv") ||
            name.EndsWith(".jar") || name.EndsWith(".pfx")) throw new InvalidDataException($"Unexpected {name}");
    }
    Console.WriteLine($"Verified {expected.Length} required files including {views.Length} views in {root}");
}

if (args.Length == 2)
{
    if (Directory.EnumerateFiles(output, "*", SearchOption.AllDirectories).Count() !=
        Directory.EnumerateFiles(args[1], "*", SearchOption.AllDirectories).Count())
        throw new InvalidDataException("Installer payload file count mismatch.");
    int files = 0;
    foreach (var path in Directory.EnumerateFiles(output, "*", SearchOption.AllDirectories))
    {
        string relative = Path.GetRelativePath(output, path);
        if (Hash(path) != Hash(Path.Combine(args[1], relative))) throw new InvalidDataException($"Installer mismatch for {relative}");
        files++;
    }
    Console.WriteLine($"Verified all {files} installed payload files byte for byte.");
}

static string Hash(string path)
{
    using var stream = File.OpenRead(path);
    return Convert.ToHexString(SHA256.HashData(stream));
}
