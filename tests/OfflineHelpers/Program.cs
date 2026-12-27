using System.Diagnostics;
using System.Security.Cryptography;
using Nuvio.Tests.Alignment;
using Nuvio.Tests.Scrapers;
using Nuvio.Tests.Torrents;

try
{
    if (args is not [var folder] || !OperatingSystem.IsWindows())
        throw new ArgumentException("Supply the local folder containing the published or installed Windows client.");

    var client = Path.GetFullPath(folder);
    if (client.StartsWith(@"\\", StringComparison.Ordinal) || !File.Exists(Path.Combine(client, "Nuvio.Desktop.exe")))
        throw new InvalidDataException("Expected a local Windows client.");

    LimitEnvironment();
    VerifyComponents(client);
    await new PluginTests().DesktopExportAwaitsInIndependentInterpreters();
    Console.WriteLine("Independent provider scripts passed with simulated HTTP.");
    await new TorrentTests().LoopbackPeerTransfersVerifiedFixtureAndServesSeeksUntilClosed();
    Console.WriteLine("Loopback transfer, seeking and shutdown passed.");
    using (var alignment = new AlignmentTests())
        await alignment.InstalledDetectorAlignsSyntheticSpeechAndRejectsSilence();
    Console.WriteLine("Local speech detection, subtitle offset and silence checks passed.");
    VerifyLoadedModules();
    Console.WriteLine("Self-contained helper checks passed.");
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}

static void LimitEnvironment()
{
    Environment.SetEnvironmentVariable("PATH", Environment.SystemDirectory);
    foreach (var variable in new[] { "JAVA_HOME", "JDK_HOME", "DOTNET_ROOT", "DOTNET_ROOT_X64" })
        Environment.SetEnvironmentVariable(variable, null);
    foreach (var variable in new[] { "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY" })
        Environment.SetEnvironmentVariable(variable, "http://127.0.0.1:1");
    Environment.SetEnvironmentVariable("NO_PROXY", "127.0.0.1,localhost,::1");
}

static void VerifyComponents(string client)
{
    string[] files =
    [
        "Nuvio.Domain.dll", "Nuvio.Application.dll", "Nuvio.Media.dll", "Nuvio.Infrastructure.dll",
        "Nuvio.Windows.dll", "Jint.dll", "Acornima.dll", "MonoTorrent.dll", "MonoTorrent.Client.dll",
        "FlyleafLib.dll", "Flyleaf.FFmpeg.ABI.dll", "coreclr.dll",
        "FFmpeg/avcodec-63.dll", "FFmpeg/avformat-63.dll", "FFmpeg/avfilter-12.dll", "FFmpeg/avdevice-63.dll",
        "FFmpeg/avutil-61.dll", "FFmpeg/swresample-7.dll", "FFmpeg/swscale-10.dll"
    ];
    var shared = files.Concat(Directory.EnumerateFiles(AppContext.BaseDirectory, "MonoTorrent.*.dll")
        .Select(file => Path.GetFileName(file))).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    foreach (var file in shared)
    {
        using var first = File.OpenRead(Path.Combine(AppContext.BaseDirectory, file));
        using var second = File.OpenRead(Path.Combine(client, file));
        if (!SHA256.HashData(first).AsSpan().SequenceEqual(SHA256.HashData(second)))
            throw new InvalidDataException($"Helper and release differ for {file}. Publish both from one revision.");
    }
    Console.WriteLine($"Verified {shared.Length} matching client components.");
}

static void VerifyLoadedModules()
{
    using var process = Process.GetCurrentProcess();
    var modules = process.Modules.Cast<ProcessModule>().ToArray();
    foreach (var name in new[] { "coreclr.dll", "FFmpeg/avcodec-63.dll", "FFmpeg/avformat-63.dll" })
        if (!modules.Any(module => module.FileName.Equals(Path.GetFullPath(name, AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"Expected bundled {name}.");
    if (modules.Any(module => module.ModuleName.ToLowerInvariant() is "jvm.dll" or "nuvio_core.dll" or "libmpv-2.dll"))
        throw new InvalidOperationException("A retired runtime was loaded.");
}
