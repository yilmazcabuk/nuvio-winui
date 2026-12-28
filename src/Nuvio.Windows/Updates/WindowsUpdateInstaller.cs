using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Nuvio.Application.Updates;
using Nuvio.Domain.Updates;

namespace Nuvio.Windows.Updates;

/// <summary>The application retains its verified read lease through launch. Only Windows Installer handles elevation.</summary>
public sealed class WindowsUpdateInstaller(DesktopUpdate release) : IUpdateInstaller
{
    private string? verifiedPath;

    public Task VerifyAsync(string path, CancellationToken ct) => Task.Run(() =>
    {
        if (!Path.IsPathFullyQualified(path) || Path.GetFileName(path) != release.AssetName)
            throw new UpdateException(UpdateFailure.Incompatible, "The installer does not match this Nuvio release.");
        if (Environment.ProcessPath is not { } client || !SamePublisher(client, path))
            throw new UpdateException(UpdateFailure.Publisher,
                "Windows could not verify the same publisher for Nuvio and this installer.");
        if (!MatchesPackage(path, release.ProductVersion))
            throw new UpdateException(UpdateFailure.Incompatible, "The installer does not match this Nuvio release.");

        Interlocked.Exchange(ref verifiedPath, path);
    }, ct);

    public Task StartAsync(string path, CancellationToken ct) => Task.Run(() =>
    {
        if (Interlocked.Exchange(ref verifiedPath, null) != path)
            throw new UpdateException(UpdateFailure.Recheck, "Verify the installer before opening it.");
        var command = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"))
        {
            UseShellExecute = false,
            WorkingDirectory = Environment.SystemDirectory,
            ArgumentList = { "/i", path, "/norestart" }
        };
        ct.ThrowIfCancellationRequested();
        using var child = Process.Start(command)
            ?? throw new UpdateException(UpdateFailure.Start, "Windows Installer could not start.");
    }, ct);

    public static bool SamePublisher(string client, string package) => WindowsPublisher.SameSigner(client, package);

    public static bool MatchesPackage(string path, Version expected) =>
        MatchesImage(path, expected, administrative: false);

    public static bool MatchesAdministrativeImage(string path, Version expected) =>
        MatchesImage(path, expected, administrative: true);

    private static bool MatchesImage(string path, Version expected, bool administrative)
    {
        if (expected.Build < 0 || expected.Revision != -1) return false;
        if (MsiOpenDatabaseW(path, 0, out var db) != 0) return false; // MSIDBOPEN_READONLY
        try
        {
            if (!MatchesSummary(db, administrative)) return false;
            var found = new Dictionary<string, string>();
            if (!CheckRows(db, "SELECT `Property`, `Value` FROM `Property`", record =>
            {
                var key = Read(record, 1);
                return key is not ("ProductName" or "Manufacturer" or "ProductVersion" or "UpgradeCode" or "ALLUSERS")
                    || found.TryAdd(key, Read(record, 2));
            })) return false;
            if (found.GetValueOrDefault("ProductName") != "Nuvio" ||
                found.GetValueOrDefault("Manufacturer") != "Nuvio Media" ||
                found.GetValueOrDefault("UpgradeCode") != "{395990EE-9B8A-3548-922C-E7A23A495B8D}" ||
                found.GetValueOrDefault("ProductVersion") != expected.ToString(3) ||
                found.GetValueOrDefault("ALLUSERS") != "1") return false;

            // An administrative extraction lists the original media, but the files live outside the MSI.
            return CheckRows(db, "SELECT `FileName`, `Version` FROM `File` WHERE `File` = 'NuvioExe'", record =>
                    Read(record, 1).Split('|')[^1] == "Nuvio.Desktop.exe" && Read(record, 2) == expected + ".0") &&
                (administrative || HasEmbeddedMedia(db));
        }
        finally { MsiCloseHandle(db); }
    }

    private static bool HasEmbeddedMedia(uint db)
    {
        var streams = new HashSet<string>(StringComparer.Ordinal);
        if (!CheckRows(db, "SELECT `Name`, `Data` FROM `_Streams`", record =>
        {
            if (MsiRecordDataSize(record, 2) > 0) streams.Add(Read(record, 1));
            return true;
        })) return false;
        return CheckRows(db, "SELECT `Cabinet` FROM `Media`", record =>
            Read(record, 1) is ['#', .. var name] && name.Length > 0 && streams.Contains(name));
    }

    private static bool MatchesSummary(uint db, bool administrative)
    {
        if (MsiGetSummaryInformationW(db, null, 0, out var summary) != 0) return false;
        try
        {
            const uint template = 7; // PID_TEMPLATE, platform followed by language identifiers
            const uint wordCount = 15; // PID_WORDCOUNT, source image flags
            const int compressed = 2, extracted = 4;
            var text = new StringBuilder(256);
            var size = (uint)text.Capacity;
            if (MsiSummaryInfoGetPropertyW(summary, wordCount, out _, out var flags, out _, text, ref size) != 0 ||
                (flags & (compressed | extracted)) != (administrative ? extracted : compressed)) return false;
            size = (uint)text.Capacity;
            return MsiSummaryInfoGetPropertyW(summary, template, out _, out _, out _, text, ref size) == 0 &&
                text.ToString().StartsWith("x64;", StringComparison.OrdinalIgnoreCase);
        }
        finally { MsiCloseHandle(summary); }
    }

    private static bool CheckRows(uint db, string query, Func<uint, bool> check)
    {
        if (MsiDatabaseOpenViewW(db, query, out var view) != 0) return false;
        try
        {
            if (MsiViewExecute(view, 0) != 0) return false;
            bool any = false;
            while (true)
            {
                uint result = MsiViewFetch(view, out var record);
                if (result == 259) return any; // ERROR_NO_MORE_ITEMS
                if (result != 0) return false;
                try { if (!check(record)) return false; }
                finally { MsiCloseHandle(record); }
                any = true;
            }
        }
        finally { MsiCloseHandle(view); }
    }

    private static string Read(uint record, uint column)
    {
        var text = new StringBuilder(256);
        var size = (uint)text.Capacity;
        return MsiRecordGetStringW(record, column, text, ref size) == 0 ? text.ToString() : "";
    }

    [DllImport("msi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint MsiOpenDatabaseW(string path, nint mode, out uint database);
    [DllImport("msi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint MsiGetSummaryInformationW(uint db, string? path, uint updates, out uint summary);
    [DllImport("msi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint MsiSummaryInfoGetPropertyW(uint summary, uint property, out uint type, out int value,
        out long fileTime, StringBuilder text, ref uint length);
    [DllImport("msi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint MsiDatabaseOpenViewW(uint database, string query, out uint view);
    [DllImport("msi.dll", ExactSpelling = true)]
    private static extern uint MsiViewExecute(uint view, uint input);
    [DllImport("msi.dll", ExactSpelling = true)]
    private static extern uint MsiViewFetch(uint view, out uint record);
    [DllImport("msi.dll", ExactSpelling = true)]
    private static extern uint MsiRecordDataSize(uint record, uint field);
    [DllImport("msi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint MsiRecordGetStringW(uint record, uint field, StringBuilder value, ref uint length);
    [DllImport("msi.dll", ExactSpelling = true)]
    private static extern uint MsiCloseHandle(uint handle);
}
