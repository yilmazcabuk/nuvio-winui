using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Nuvio.Windows.Updates;

internal sealed record Package(string FilePath, string ProductCode, Version Version, string Release)
{
    public const string UpgradeCode = "{395990EE-9B8A-3548-922C-E7A23A495B8D}";
    public const string LegacyCode = "{F595C415-A8BB-3A4F-834C-C56C447EEC44}";
    private static readonly Version LegacyVersion = new(1, 1, 44);

    // Pin the exact recovery image documented in docs/reference.
    public static Package ReadLegacy(string file)
    {
        var path = Path.GetFullPath(file);
        using var input = File.OpenRead(path);
        Require(Convert.ToHexString(SHA256.HashData(input)) ==
            "989D797DCEFA76A451BEE5B74E93022DF531EA5BA70C237EA2206475C9E9E9B4", "Kotlin recovery hash");
        return new(path, LegacyCode, LegacyVersion, "0.1.44-beta");
    }

    public static Package ReadImage(string file)
    {
        var path = Path.GetFullPath(file);
        if (!File.Exists(path)) throw new FileNotFoundException("Missing installer.", path);
        var installerType = Type.GetTypeFromProgID("WindowsInstaller.Installer", throwOnError: true)!;
        dynamic installer = Activator.CreateInstance(installerType)!;
        try
        {
            dynamic database = installer.OpenDatabase(path, 0);
            Package image;
            try { image = Inspect(database, path); }
            finally { Marshal.FinalReleaseComObject(database); }
            Require(WindowsUpdateInstaller.MatchesPackage(path, image.Version), "updater compatibility");
            return image;
        }
        finally { Marshal.FinalReleaseComObject(installer); }
    }

    public void Checksum(bool write)
    {
        using var stream = File.OpenRead(FilePath);
        var hash = Convert.ToHexStringLower(SHA256.HashData(stream));
        var line = $"{hash}  {Path.GetFileName(FilePath)}\n";
        var directory = Path.GetDirectoryName(FilePath)!;
        var manifest = Path.Combine(directory, "SHA256SUMS.txt");
        if (write)
        {
            Require(Directory.EnumerateFiles(directory, "*.msi").Count() == 1, "release folder");
            var temp = manifest + "." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(temp, line);
                File.Move(temp, manifest, overwrite: true);
            }
            finally { File.Delete(temp); }
        }
        Require(File.ReadAllBytes(manifest).AsSpan().SequenceEqual(System.Text.Encoding.UTF8.GetBytes(line)), "checksum");
        Console.WriteLine($"Verified {Path.GetFileName(manifest)} for {Release}.");
    }

    private static Package Inspect(dynamic database, string path)
    {
        var properties = Read("Property", "Property", "Value").ToDictionary(row => row[0], row => row[1]);
        const string executable = "[INSTALLDIR]Nuvio.Desktop.exe";
        Require(properties["ProductName"] == "Nuvio" && properties["Manufacturer"] == "Nuvio Media", "product identity");
        Require(properties["ALLUSERS"] == "1" && properties["ProductLanguage"] == "1033", "installation scope");
        Require(properties["UpgradeCode"] == UpgradeCode && properties["ProductCode"] != LegacyCode, "upgrade identity");
        var version = properties["ProductVersion"];
        Require(Version.Parse(version) > LegacyVersion, "numeric version");
        var asset = Path.GetFileName(path);
        const string prefix = "Nuvio-Windows-x64-";
        Require(asset.StartsWith(prefix, StringComparison.Ordinal) && asset.EndsWith(".msi", StringComparison.Ordinal), "filename");
        var release = asset[prefix.Length..^4];
        var numeric = release.EndsWith("-beta", StringComparison.Ordinal) ? release[..^5] : release;
        Require(Version.TryParse(numeric, out var parsed) && parsed.Build >= 0 && parsed.ToString(3) == numeric &&
            new Version(Math.Max(1, parsed.Major), parsed.Minor, parsed.Build).ToString() == version, "filename version");
        var upgrades = Read("Upgrade", "UpgradeCode", "VersionMin", "VersionMax", "ActionProperty");
        Require(upgrades.Any(row => row.SequenceEqual(new[] { UpgradeCode, "", version, "WIX_UPGRADE_DETECTED" })), "upgrade detection");
        Require(upgrades.Any(row => row.SequenceEqual(new[] { UpgradeCode, version, "", "WIX_DOWNGRADE_DETECTED" })), "downgrade detection");
        var actions = Read("InstallExecuteSequence", "Action", "Sequence").ToDictionary(row => row[0], row => int.Parse(row[1]));
        Require(actions["InstallInitialize"] < actions["RemoveExistingProducts"] &&
                actions["RemoveExistingProducts"] < actions["InstallFiles"], "rollback sequencing");

        var folders = Read("Directory", "Directory", "Directory_Parent", "DefaultDir");
        Require(folders.Any(row => row is ["INSTALLDIR", "ProgramFiles64Folder", "Nuvio"]), "installation folder");
        Require(folders.Any(row => row is ["NuvioMenu", "ProgramMenuFolder", "Nuvio"]), "Start menu folder");
        var links = Read("Shortcut", "Directory_", "Name", "Target", "WkDir");
        foreach (string folder in new[] { "DesktopFolder", "NuvioMenu" })
            Require(links.Any(row => row.SequenceEqual(new[] { folder, "Nuvio", executable, "INSTALLDIR" })), folder + " shortcut");
        var registry = Read("Registry", "Root", "Key", "Name", "Value");
        foreach (var handler in new[] { "nuvio", "Nuvio.Stremio" })
        {
            var key = @"Software\Classes\" + handler;
            Require(registry.Any(row => row.SequenceEqual(new[] { "2", key, "URL Protocol", "" })), handler + " marker");
            Require(registry.Any(row => row.SequenceEqual(new[] { "2", key + @"\shell\open\command", "", $"\"{executable}\" \"%1\"" })),
                handler + " open command");
        }
        Require(!registry.Any(row => row[1].StartsWith(@"Software\Classes\stremio", StringComparison.OrdinalIgnoreCase)),
            "third-party protocol ownership");
        Require(registry.Any(row => row is ["2", @"Software\Nuvio Media\Nuvio\Capabilities\URLAssociations", "stremio", "Nuvio.Stremio"]),
            "optional Stremio association");
        Require(Read("Media", "Cabinet").All(row => row[0].StartsWith('#')), "embedded cabinets");

        var entries = Read("File", "FileName", "Version");
        Require(entries.Any(row => row[0].Split('|').Last() == "Nuvio.Desktop.exe" && row[1] == version + ".0"), "launcher version");
        var files = entries.Select(row => row[0].Split('|').Last()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var required in new[] { "Nuvio.Desktop.exe", "Nuvio.Desktop.dll", "FlyleafLib.dll", "coreclr.dll", "Nuvio.ico" })
            Require(files.Contains(required), required);
        Require(!files.Any(file => file.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) ||
            file.StartsWith("libmpv", StringComparison.OrdinalIgnoreCase) ||
            file.Equals("nuvio_core.dll", StringComparison.OrdinalIgnoreCase)), "retired runtime");
        Console.WriteLine($"Verified Nuvio {version} MSI identity, upgrade order, shortcuts, protocol handlers and embedded package.");
        return new(path, properties["ProductCode"], Version.Parse(version), release);

        List<string[]> Read(string table, params string[] columns)
        {
            var fields = string.Join(", ", columns.Select(name => "`" + name + "`"));
            dynamic view = database.OpenView($"SELECT {fields} FROM `{table}`");
            var rows = new List<string[]>();
            try
            {
                view.Execute();
                while (true)
                {
                    dynamic item = view.Fetch();
                    if (item == null) return rows;
                    try
                    {
                        var row = new string[columns.Length];
                        for (int i = 0; i < row.Length; i++) row[i] = item.StringData[i + 1];
                        rows.Add(row);
                    }
                    finally { Marshal.FinalReleaseComObject(item); }
                }
            }
            finally
            {
                view.Close();
                Marshal.FinalReleaseComObject(view);
            }
        }
    }

    private static void Require(bool valid, string section)
    {
        if (!valid) throw new InvalidDataException($"Unexpected MSI {section}.");
    }
}
