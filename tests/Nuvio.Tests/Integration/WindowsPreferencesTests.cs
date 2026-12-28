using System.Runtime.InteropServices;
using Nuvio.Windows.Integration;

namespace Nuvio.Tests.Integration;

public sealed class WindowsPreferencesTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();
    private string PathFor(string name) => Path.Combine(folder.FullName, name);
    public void Dispose() => folder.Delete(recursive: true);

    [Fact]
    public void TrayAndIconBelongToTheDeviceButSharingRequiresIndividualConsent()
    {
        string first = PathFor("First"), second = PathFor("Second");
        var store = new WindowsPreferencesStore(folder.FullName);
        Assert.Equal(new WindowsPreferences(), store.Load(first));
        var requested = new WindowsPreferences(true, WindowIcon.ArcticBlue, "123456789012345678");
        store.Save(first, requested);
        store = new(folder.FullName);
        Assert.Equal(requested, store.Load(first));
        Assert.Equal(requested with { DiscordApplicationId = null }, store.Load(second));
        Assert.Null(store.Load().DiscordApplicationId);
        Assert.DoesNotContain("First", File.ReadAllText(PathFor("windows.json")));
        store.Save(second, requested with { DiscordApplicationId = "987654321098765432" });
        store.Save(first, new());
        Assert.Null(store.Load(first).DiscordApplicationId);
        Assert.Equal("987654321098765432", store.Load(second).DiscordApplicationId);
        Assert.False(store.Load(second).CloseToTray);
        Assert.DoesNotContain("123456789012345678", File.ReadAllText(PathFor("windows.json")));
    }

    [Fact]
    public void ReducedMotionDefaultsToSystemPolicyAndPersistsAcrossProfiles()
    {
        File.WriteAllText(PathFor("windows.json"), """{"CloseToTray":true,"Icon":1,"Sharing":{}}""");
        var store = new WindowsPreferencesStore(folder.FullName);
        var legacy = store.Load();
        Assert.Equal(new WindowsPreferences(true, WindowIcon.ArcticBlue), legacy);
        store.Save(PathFor("First"), legacy with { ReduceMotion = true });
        var reopened = new WindowsPreferencesStore(folder.FullName);
        Assert.True(reopened.Load().ReduceMotion);
        Assert.True(reopened.Load(PathFor("Second")).ReduceMotion);
        reopened.Save(PathFor("Second"), legacy);
        Assert.False(reopened.Load(PathFor("First")).ReduceMotion);
    }

    [Fact]
    public void InvalidConfigurationNeverEnablesTheTrayOrPresence()
    {
        var store = new WindowsPreferencesStore(folder.FullName);
        File.WriteAllText(PathFor("windows.json"), """{"CloseToTray":true,"Icon":500,"Sharing":{}}""");
        Assert.Equal(new WindowsPreferences(), store.Load(folder.FullName));
        Assert.Throws<ArgumentException>(() => store.Save(folder.FullName, new(DiscordApplicationId: "non-numeric-key")));
        File.WriteAllText(PathFor("windows.json"), "[malformed]");
        Assert.Equal(new WindowsPreferences(), store.Load(folder.FullName));
    }

    [Fact]
    public void OnlyAnExistingMatchingWritableShortcutIsChanged()
    {
        var path = PathFor("Nuvio Preview.lnk");
        var icon = PathFor("synthetic.ico");
        var target = PathFor("Preview.exe");
        File.WriteAllBytes(icon, []);
        File.WriteAllBytes(target, []);
        Assert.Equal(ShortcutResult.Skipped, ShortcutIcons.Update(path, target, icon));
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        try
        {
            // Create a real shortcut in an isolated directory. Never open the target or access shell folders.
            dynamic synthetic = shell.CreateShortcut(path);
            try
            {
                synthetic.TargetPath = target;
                synthetic.Arguments = "--guest";
                synthetic.Save();
            }
            finally { Marshal.FinalReleaseComObject(synthetic); }

            var original = File.ReadAllBytes(path);
            Assert.Equal(ShortcutResult.Skipped, ShortcutIcons.Update(path, PathFor("Other.exe"), icon));
            File.SetAttributes(path, FileAttributes.ReadOnly);
            try { Assert.Equal(ShortcutResult.Denied, ShortcutIcons.Update(path, target, icon)); }
            finally { File.SetAttributes(path, FileAttributes.Normal); }
            Assert.Equal(original, File.ReadAllBytes(path));
            Assert.Equal(ShortcutResult.Updated, ShortcutIcons.Update(path, target, icon));

            dynamic actual = shell.CreateShortcut(path);
            try
            {
                Assert.Equal(target, (string)actual.TargetPath, ignoreCase: true);
                Assert.Equal("--guest", (string)actual.Arguments);
                Assert.StartsWith(icon, (string)actual.IconLocation, StringComparison.OrdinalIgnoreCase);
            }
            finally { Marshal.FinalReleaseComObject(actual); }
        }
        finally { Marshal.FinalReleaseComObject(shell); }
        Assert.Single(folder.GetFiles("*.lnk"));
    }
}
