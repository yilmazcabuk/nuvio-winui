using System.Runtime.InteropServices;

// Read MSI tables in read-only mode. This tool never invokes Windows Installer actions.
if (args.Length != 1) throw new ArgumentException("Pass the x64 Nuvio MSI path.");
var path = Path.GetFullPath(args[0]);
if (!File.Exists(path)) throw new FileNotFoundException("Missing installer.", path);
var installerType = Type.GetTypeFromProgID("WindowsInstaller.Installer", throwOnError: true)!;
dynamic installer = Activator.CreateInstance(installerType)!;
try
{
    dynamic database = installer.OpenDatabase(path, 0);
    try { Verify(database); }
    finally { Marshal.FinalReleaseComObject(database); }
}
finally { Marshal.FinalReleaseComObject(installer); }

static void Verify(dynamic database)
{
    const string upgrade = "{395990EE-9B8A-3548-922C-E7A23A495B8D}";
    const string previous = "{F595C415-A8BB-3A4F-834C-C56C447EEC44}";
    const string executable = "[INSTALLDIR]Nuvio.Desktop.exe";
    var properties = Read("Property", "Property", "Value").ToDictionary(row => row[0], row => row[1]);
    Require(properties["ProductName"] == "Nuvio" && properties["Manufacturer"] == "Nuvio Media", "product identity");
    Require(properties["ALLUSERS"] == "1" && properties["ProductLanguage"] == "1033", "installation scope");
    Require(properties["UpgradeCode"] == upgrade && properties["ProductCode"] != previous, "upgrade identity");
    var version = properties["ProductVersion"];
    Require(Version.Parse(version) > new Version(1, 1, 44), "numeric version");
    var upgrades = Read("Upgrade", "UpgradeCode", "VersionMin", "VersionMax", "ActionProperty");
    Require(upgrades.Any(row => row.SequenceEqual(new[] { upgrade, "", version, "WIX_UPGRADE_DETECTED" })), "upgrade detection");
    Require(upgrades.Any(row => row.SequenceEqual(new[] { upgrade, version, "", "WIX_DOWNGRADE_DETECTED" })), "downgrade detection");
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

    var files = Read("File", "FileName").Select(row => row[0].Split('|').Last()).ToHashSet(StringComparer.OrdinalIgnoreCase);
    foreach (var required in new[] { "Nuvio.Desktop.exe", "Nuvio.Desktop.dll", "FlyleafLib.dll", "coreclr.dll", "Nuvio.ico" })
        Require(files.Contains(required), required);
    Require(!files.Any(file => file.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) ||
        file.StartsWith("libmpv", StringComparison.OrdinalIgnoreCase) ||
        file.Equals("nuvio_core.dll", StringComparison.OrdinalIgnoreCase)), "retired runtime");
    Console.WriteLine($"Verified Nuvio {version} MSI identity, upgrade order, shortcuts, protocol handlers and embedded package.");
    return;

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

static void Require(bool valid, string section)
{
    if (!valid) throw new InvalidDataException($"Unexpected MSI {section}.");
}
