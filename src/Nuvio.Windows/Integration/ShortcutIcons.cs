using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;
using System.Text;

namespace Nuvio.Windows.Integration;

public enum ShortcutResult { Skipped, Updated, Denied, Failed }

[SupportedOSPlatform("windows")]
public static class ShortcutIcons
{
    // Only edit explicitly named current-user links. Never resolve a target, enumerate shell
    // folders, recreate someone else's shortcut, request elevation or run a script.
    public static IReadOnlyList<ShortcutResult> Apply(WindowsPreferences preferences)
    {
        if (Environment.ProcessPath is not { } process) return [ShortcutResult.Failed];
        var candidates = new List<string>();
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        string[] names = ["Nuvio", "Nuvio Preview"];
        foreach (var name in names)
        {
            if (desktop.Length > 0) candidates.Add(Path.Combine(desktop, name + ".lnk"));
            if (programs.Length > 0)
            {
                candidates.Add(Path.Combine(programs, name + ".lnk"));
                candidates.Add(Path.Combine(programs, name, name + ".lnk"));
            }
        }
        var icon = preferences.IconPath(AppContext.BaseDirectory);
        return candidates.Select(candidate => Update(candidate, process, icon)).ToArray();
    }

    public static ShortcutResult Update(string shortcut, string executable, string icon)
    {
        if (!string.Equals(Path.GetExtension(shortcut), ".lnk", StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(shortcut)) return ShortcutResult.Skipped;
        if (!File.Exists(icon)) return ShortcutResult.Failed;
        var temporary = shortcut + "." + Guid.NewGuid().ToString("N") + ".lnk";
        IShellLinkW? link = null;
        try
        {
            var flags = File.GetAttributes(shortcut);
            if (flags.HasFlag(FileAttributes.ReparsePoint)) return ShortcutResult.Skipped;
            if (flags.HasFlag(FileAttributes.ReadOnly)) return ShortcutResult.Denied;
            link = (IShellLinkW)new ShellLink();
            var file = (IPersistFile)link;
            file.Load(shortcut, 0);
            var target = new StringBuilder(32768);
            link.GetPath(target, target.Capacity, 0, 4); // SLGP_RAWPATH
            if (!string.Equals(executable, target.ToString(), StringComparison.OrdinalIgnoreCase)) return ShortcutResult.Skipped;
            link.SetIconLocation(icon, 0);
            file.Save(temporary, false);
            File.Move(temporary, shortcut, true);
            return ShortcutResult.Updated;
        }
        catch (Exception error) when (error is UnauthorizedAccessException || (error.HResult & 0xffff) is 5 or 32)
        {
            return ShortcutResult.Denied;
        }
        catch (Exception error) when (error is IOException or COMException or InvalidCastException or ArgumentException)
        {
            return ShortcutResult.Failed;
        }
        finally
        {
            if (link != null) Marshal.FinalReleaseComObject(link);
            try { File.Delete(temporary); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder buffer, int count, nint data, uint flags);
        void GetIDList(out nint idList);
        void SetIDList(nint idList);
        void GetDescription(nint buffer, int count);
        void SetDescription(nint description);
        void GetWorkingDirectory(nint buffer, int count);
        void SetWorkingDirectory(nint directory);
        void GetArguments(nint buffer, int count);
        void SetArguments(nint arguments);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int command);
        void SetShowCmd(int command);
        void GetIconLocation(nint buffer, int count, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string iconPath, int index);
    }
}
