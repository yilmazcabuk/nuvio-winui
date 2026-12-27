using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

/// <summary>
/// Normalize only the captured File.Language values that cannot be represented by Windows
/// Installer. The WinUI MUI resources retain their original bytes and culture subdirectories.
/// This runs before ICE validation, independently of application runtime code.
/// </summary>
public sealed class NormalizeInstallerLanguages : Task
{
    [Required] public string Database { get; set; }

    public override bool Execute()
    {
        if (!File.Exists(Database)) throw new FileNotFoundException("Missing WiX output", Database);
        uint database, view;
        Check(MsiOpenDatabaseW(Database, new IntPtr(1), out database)); // MSIDBOPEN_TRANSACT
        try
        {
            Check(MsiDatabaseOpenViewW(database, "SELECT `File`, `FileName`, `Language` FROM `File`", out view));
            try
            {
                Check(MsiViewExecute(view, 0));
                int count = 0;
                while (true)
                {
                    uint row;
                    var status = MsiViewFetch(view, out row);
                    if (status == 259) break; // ERROR_NO_MORE_ITEMS
                    Check(status);
                    try
                    {
                        var name = Field(row, 2);
                        name = name.Substring(name.LastIndexOf('|') + 1).ToLowerInvariant();
                        var language = Field(row, 3);
                        if (!NeedsNeutralLanguage(name, language)) continue;
                        Check(MsiRecordSetStringW(row, 3, "0"));
                        Check(MsiViewModify(view, 2, row)); // MSIMODIFY_UPDATE
                        count++;
                    }
                    finally { MsiCloseHandle(row); }
                }
                Log.LogMessage(MessageImportance.High, "Normalized {0} WinUI and bundled font language values.", count);
            }
            finally { MsiCloseHandle(view); }
            Check(MsiDatabaseCommit(database));
        }
        finally { MsiCloseHandle(database); }
        return true;
    }

    private static bool NeedsNeutralLanguage(string file, string language)
    {
        // File.Language is limited to 20 characters. WinUI binaries include 86 language IDs.
        if (file == "microsoft.ui.xaml.dll" || file == "microsoft.ui.xaml.phone.dll")
            return language.Length > 20;
        // These MUI resource IDs are rejected by the MSI language validator.
        if (file == "microsoft.ui.xaml.dll.mui" || file == "microsoft.ui.xaml.phone.dll.mui")
            return language == "1152" || language == "1153" || language == "1169";
        // Fonts are private assets, never system registrations. They ship without a language tag.
        return language.Length == 0 && (file == "jetbrains_sans_bold.ttf" ||
            file == "jetbrains_sans_semibold.ttf" || file == "jetbrains_sans_regular.ttf");
    }

    private static string Field(uint row, uint field)
    {
        var text = new StringBuilder(4096);
        uint size = (uint)text.Capacity;
        Check(MsiRecordGetStringW(row, field, text, ref size));
        return text.ToString();
    }

    private static void Check(uint status)
    {
        if (status != 0) throw new InvalidOperationException("Windows Installer returned " + status);
    }

    [DllImport("msi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint MsiOpenDatabaseW(string path, IntPtr mode, out uint database);
    [DllImport("msi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint MsiDatabaseOpenViewW(uint database, string query, out uint view);
    [DllImport("msi.dll")] private static extern uint MsiViewExecute(uint view, uint record);
    [DllImport("msi.dll")] private static extern uint MsiViewFetch(uint view, out uint record);
    [DllImport("msi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint MsiRecordGetStringW(uint row, uint index, StringBuilder text, ref uint length);
    [DllImport("msi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint MsiRecordSetStringW(uint row, uint index, string text);
    [DllImport("msi.dll")] private static extern uint MsiViewModify(uint view, int mode, uint record);
    [DllImport("msi.dll")] private static extern uint MsiDatabaseCommit(uint database);
    [DllImport("msi.dll")] private static extern uint MsiCloseHandle(uint handle);
}
