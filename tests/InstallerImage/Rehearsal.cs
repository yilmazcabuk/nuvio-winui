using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Library;
using Nuvio.Windows.Accounts;
using static System.Environment;

internal static class Rehearsal
{
    private static readonly string InstallRoot = Path.Combine(GetFolderPath(SpecialFolder.ProgramFiles), "Nuvio");
    private static readonly string LegacyRoot = Path.Combine(GetFolderPath(SpecialFolder.ApplicationData), "Nuvio");
    private static readonly string NativeRoot = Path.Combine(GetFolderPath(SpecialFolder.LocalApplicationData), "Nuvio.WinUI");
    private static readonly string Desktop = Path.Combine(GetFolderPath(SpecialFolder.CommonDesktopDirectory), "Nuvio.lnk");
    private static readonly string Menu = Path.Combine(GetFolderPath(SpecialFolder.CommonPrograms), "Nuvio", "Nuvio.lnk");
    private const string Association = @"SOFTWARE\Nuvio Media\Nuvio\Capabilities\URLAssociations";
    private const string Classes = @"SOFTWARE\Classes\";
    private const string Command = @"\shell\open\command";
    private static readonly string[] Handlers = ["nuvio", "Nuvio.Stremio"];

    public static void Run(string current, string? legacyPath, string? update)
    {
        bool hosted = legacyPath == null;
        // Check the explicit opt-in before any machine or profile inspection.
        if (hosted)
            Require(GetEnvironmentVariable("GITHUB_ACTIONS") == "true" &&
                GetEnvironmentVariable("NUVIO_RUNNER_ENVIRONMENT") == "github-hosted", "GitHub-hosted runner required");
        else
            Require(GetEnvironmentVariable("NUVIO_DISPOSABLE_VM") == MachineName && UserInteractive &&
                !System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable(),
                "Use a disconnected disposable desktop with NUVIO_DISPOSABLE_VM set to its machine name");

        using var identity = WindowsIdentity.GetCurrent();
        Require(Is64BitProcess && new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator),
            "An elevated disposable x64 Windows system is required");
        Require(!Path.Exists(LegacyRoot) && !Path.Exists(NativeRoot) &&
            GetEnvironmentVariable("NUVIO_TEST_PROFILE") == null && Process.GetProcessesByName("Nuvio").Length == 0 &&
            Process.GetProcessesByName("Nuvio.Desktop").Length == 0, "Expected a new Windows profile");
        RequireAbsent();
        var originalStremio = Value(Classes + "stremio" + Command);
        var candidate = Package.ReadImage(current);
        candidate.Checksum(write: false);
        var legacy = hosted ? null : Package.ReadLegacy(legacyPath!);
        var next = update == null ? null : Package.ReadImage(update);
        if (next != null)
        {
            next.Checksum(write: false);
            Require(next.Version > candidate.Version && next.ProductCode != candidate.ProductCode,
                "The update must use a newer Windows Installer version and unique product code");
        }

        var logs = Directory.CreateTempSubdirectory("Nuvio-MSI-").FullName;
        Console.WriteLine($"Rehearsal directory {logs}");
        var transform = RollbackTransform.Create(candidate, logs);
        // Distinct account/profile folders keep the synthetic pending queue out of Guest.
        var fixtures = SeedPendingChanges(LegacyRoot, Path.Combine(NativeRoot, "Preview",
            new string('A', 64), new string('B', 64), new string('C', 64)));
        var expected = Image("candidate", candidate);
        var expectedNext = next == null ? null : Image("next", next);
        CheckData();

        // Apply the fault to a clean machine first. Success is also a failure here.
        FailUpgrade("clean-rollback");
        RequireAbsent();
        Install("clean", candidate, expected);
        var file = Path.Combine(InstallRoot, "Nuvio.Domain.dll");
        File.Move(file, Path.Combine(logs, "removed.dll"));
        Execute("repair", 0, "/fa", candidate.FilePath);
        Verify(candidate, expected);
        if (hosted && next != null)
        {
            if (UserInteractive) VerifyDesktop();
            else Console.WriteLine("Non-interactive runner. Desktop protocol launch still requires an interactive VM.");
            // Faults must also roll back an upgrade that has already removed a working installation.
            var upgradeFault = RollbackTransform.Create(next, Directory.CreateDirectory(Path.Combine(logs, "upgrade")).FullName);
            FailUpgrade("update-rollback", next, upgradeFault);
            Verify(candidate, expected);
            Install("update", next, expectedNext!);
            if (UserInteractive) VerifyDesktop();
            Remove(next, "update-uninstall");
        }
        else Remove(candidate, "clean-uninstall");

        if (legacy != null && next != null)
        {
            Execute("kotlin", 0, "/i", legacy.FilePath);
            RequireRegistered(legacy);
            var recovery = Snapshot(InstallRoot);
            Require(recovery.ContainsKey("Nuvio.exe"), "Missing Kotlin launcher");
            FailUpgrade("upgrade-rollback");
            RequireRegistered(legacy);
            Match(recovery);
            Install("upgrade", candidate, expected);
            VerifyDesktop();
            CheckData();
            Install("update", next, expectedNext!);
            VerifyDesktop();
            CheckData();
            Remove(next, "final-uninstall");
        }
        Console.WriteLine(hosted ? "Hosted MSI checks passed." : "Offline upgrade rehearsal passed.");
        return;

        void VerifyDesktop()
        {
            Activation.Verify(InstallRoot);
            InstalledPlayback.Verify(InstallRoot);
        }

        void CheckData()
        {
            foreach (var (path, hash) in fixtures)
                Require(Hash(path) == hash, "Changed pending profile data");
            Require(originalStremio == Value(Classes + "stremio" + Command), "Third-party Stremio command changed");
        }

        void Install(string step, Package package, Dictionary<string, string> files)
        {
            Execute(step, 0, "/i", package.FilePath);
            Verify(package, files);
        }

        void Remove(Package package, string step)
        {
            Execute(step, 0, "/x", package.ProductCode);
            RequireAbsent();
        }

        void FailUpgrade(string step, Package? package = null, string? fault = null)
        {
            var log = Execute(step, 1603, "/i", (package ?? candidate).FilePath, "TRANSFORMS=" + (fault ?? transform));
            var bytes = File.ReadAllBytes(log).AsSpan();
            Require(bytes.IndexOf(Encoding.Unicode.GetBytes(RollbackTransform.Failure)) >= 0 ||
                bytes.IndexOf(Encoding.ASCII.GetBytes(RollbackTransform.Failure)) >= 0,
                "MSI failed before reaching the rollback trigger");
        }

        Dictionary<string, string> Image(string name, Package package)
        {
            var root = Directory.CreateDirectory(Path.Combine(logs, name)).FullName;
            Execute(name + "-extract", 0, "/a", package.FilePath, "TARGETDIR=" + root);
            return Snapshot(Path.Combine(root, "PFiles64", "Nuvio"));
        }

        string Execute(string step, int expectedExit, params string[] arguments)
        {
            var log = Path.Combine(logs, step + ".log");
            var start = new ProcessStartInfo(Path.Combine(SystemDirectory, "msiexec.exe"))
                { UseShellExecute = false, CreateNoWindow = true };
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            foreach (var flag in new[] { "/qn", "/norestart", "/l*v", log }) start.ArgumentList.Add(flag);
            using var process = Process.Start(start) ?? throw new IOException("Cannot start Windows Installer.");
            Require(process.WaitForExit(300_000), $"Timeout during {step}. Inspect the VM before continuing");
            Require(process.ExitCode == expectedExit, $"Unexpected exit code {process.ExitCode} during {step}");
            CheckData();
            Console.WriteLine($"{step} returned {process.ExitCode} as expected.");
            return log;
        }
    }

    internal static Dictionary<string, string> SeedPendingChanges(string kotlin, string winui)
    {
        var hashes = new Dictionary<string, string>();
        Directory.CreateDirectory(kotlin);
        foreach (string name in new[] { "nuvio_library.properties", "nuvio_watch_progress.properties" })
        {
            using var source = typeof(Rehearsal).Assembly.GetManifestResourceStream(name) ??
                throw new InvalidOperationException("Missing synthetic pending edits");
            var path = Path.Combine(kotlin, name);
            using (var output = File.Open(path, FileMode.CreateNew, FileAccess.Write))
                source.CopyTo(output);
            hashes.Add(path, Hash(path));
        }

        Directory.CreateDirectory(winui);
        var state = SavedLibraryState.Empty.Edit("add", new LibraryTitle("add", "movie", "Pending"), true)
            .Edit("remove", null, true) with { Cursor = 42 };
        var library = Path.Combine(winui, "saved-library-1.bin");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(state);
        using (var output = File.Open(library, FileMode.CreateNew, FileAccess.Write))
            output.Write(DpapiProtector.Protect(bytes));
        Require(bytes.AsSpan().SequenceEqual(DpapiProtector.Unprotect(File.ReadAllBytes(library))),
            "Cannot recover the synthetic pending queue");
        hashes.Add(library, Hash(library));
        return hashes;
    }

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static Dictionary<string, string> Snapshot(string root) =>
        Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .ToDictionary(path => Path.GetRelativePath(root, path), Hash, StringComparer.OrdinalIgnoreCase);

    private static void Match(Dictionary<string, string> expected)
    {
        var files = Snapshot(InstallRoot);
        Require(files.Count > 0 && files.Count == expected.Count &&
            files.All(file => expected.GetValueOrDefault(file.Key) == file.Value), "Installed binaries differ");
        Console.WriteLine($"{files.Count} installed files match by path and SHA-256.");
    }

    private static void Verify(Package package, Dictionary<string, string> expected)
    {
        RequireRegistered(package);
        Match(expected);
        var exe = Path.Combine(InstallRoot, "Nuvio.Desktop.exe");
        var version = FileVersionInfo.GetVersionInfo(exe);
        Require(version.ProductVersion?.Split('+')[0] == package.Release, "Unexpected launcher release");
        Require(Value(Association, "nuvio") == "nuvio" && Value(Association, "stremio") == "Nuvio.Stremio",
            "Windows protocol capabilities missing");
        foreach (var name in Handlers)
            Require(Value(Classes + name + Command) == $"\"{exe}\" \"%1\"", "Protocol command mismatch");
        Require(File.Exists(Desktop) && File.Exists(Menu), "Expected machine-wide shortcuts");
    }

    private static string? Value(string key, string? name = null) =>
        Registry.GetValue(@"HKEY_LOCAL_MACHINE\" + key, name, null) as string;

    private static void RequireRegistered(Package package)
    {
        var code = new StringBuilder(39);
        Require(MsiEnumRelatedProductsW(Package.UpgradeCode, 0, 0, code) == 0 &&
            code.ToString().Equals(package.ProductCode, StringComparison.OrdinalIgnoreCase) &&
            MsiEnumRelatedProductsW(Package.UpgradeCode, 0, 1, code) == 259 &&
            Value(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + package.ProductCode, "DisplayVersion") ==
            package.Version.ToString(), "Expected one registered Nuvio product with the selected version");
    }

    private static void RequireAbsent()
    {
        Require(MsiEnumRelatedProductsW(Package.UpgradeCode, 0, 0, new StringBuilder(39)) == 259 &&
            !Path.Exists(InstallRoot) && !Path.Exists(Desktop) && !Path.Exists(Menu) &&
            Handlers.All(name => Value(Classes + name + Command) == null) &&
            Value(@"SOFTWARE\RegisteredApplications", "Nuvio") == null && Value(Association, "stremio") == null,
            "Nuvio installation, shortcuts or registrations already exist");
    }

    private static void Require(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    [DllImport("msi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint MsiEnumRelatedProductsW(string upgradeCode, uint reserved, uint index, StringBuilder productCode);
}
