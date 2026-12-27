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
        if (!Path.IsPathFullyQualified(path) || Path.GetFileName(path) != release.AssetName ||
            Environment.ProcessPath is not { } client || !SamePublisher(client, path))
            throw new UpdateException("Windows could not verify the same publisher for Nuvio and this installer.");
        if (!MatchesPackage(path, release.ProductVersion))
            throw new UpdateException("The installer does not match this Nuvio release.");

        Interlocked.Exchange(ref verifiedPath, path);
    }, ct);

    public Task StartAsync(string path, CancellationToken ct) => Task.Run(() =>
    {
        if (Interlocked.Exchange(ref verifiedPath, null) != path)
            throw new UpdateException("Verify the installer before opening it.");
        var command = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"))
        {
            UseShellExecute = false,
            WorkingDirectory = Environment.SystemDirectory,
            ArgumentList = { "/i", path, "/norestart" }
        };
        ct.ThrowIfCancellationRequested();
        using var child = Process.Start(command) ?? throw new UpdateException("Windows Installer could not start.");
    }, ct);

    public static bool SamePublisher(string client, string package) => WindowsPublisher.SameSigner(client, package);

    public static bool MatchesPackage(string path, Version expected)
    {
        if (MsiOpenDatabaseW(path, 0, out var db) != 0) return false; // MSIDBOPEN_READONLY
        try
        {
            if (MsiDatabaseOpenViewW(db, "SELECT `Property`, `Value` FROM `Property`", out var view) != 0)
                return false;
            try
            {
                if (MsiViewExecute(view, 0) != 0) return false;
                var found = new Dictionary<string, string>();
                while (true)
                {
                    uint result = MsiViewFetch(view, out var record);
                    if (result == 259) break; // ERROR_NO_MORE_ITEMS
                    if (result != 0) return false;
                    try
                    {
                        var key = Read(record, 1);
                        if (key is "ProductName" or "Manufacturer" or "ProductVersion" or "UpgradeCode")
                            if (!found.TryAdd(key, Read(record, 2))) return false;
                    }
                    finally { MsiCloseHandle(record); }
                }
                return found.GetValueOrDefault("ProductName") == "Nuvio" &&
                    found.GetValueOrDefault("Manufacturer") == "Nuvio Media" &&
                    found.GetValueOrDefault("UpgradeCode") == "{395990EE-9B8A-3548-922C-E7A23A495B8D}" &&
                    found.GetValueOrDefault("ProductVersion") == expected.ToString(3);
            }
            finally { MsiCloseHandle(view); }
        }
        finally { MsiCloseHandle(db); }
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
    private static extern uint MsiDatabaseOpenViewW(uint database, string query, out uint view);
    [DllImport("msi.dll", ExactSpelling = true)]
    private static extern uint MsiViewExecute(uint view, uint input);
    [DllImport("msi.dll", ExactSpelling = true)]
    private static extern uint MsiViewFetch(uint view, out uint record);
    [DllImport("msi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint MsiRecordGetStringW(uint record, uint field, StringBuilder value, ref uint length);
    [DllImport("msi.dll", ExactSpelling = true)]
    private static extern uint MsiCloseHandle(uint handle);
}
