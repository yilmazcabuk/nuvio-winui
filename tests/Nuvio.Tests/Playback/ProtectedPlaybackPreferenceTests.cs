using System.Text;
using Nuvio.Application.Player;
using Nuvio.Windows.Playback;

namespace Nuvio.Tests.Playback;

public sealed class ProtectedPlaybackPreferenceTests : IDisposable
{
    private readonly DirectoryInfo sandbox = Directory.CreateTempSubdirectory();
    private string Folder(string profile) => Path.Combine(sandbox.FullName, profile);
    private EditPlaybackPreferences Open(string profile = "original") =>
        new(new DpapiPlaybackPreferenceStore(Folder(profile)));
    private string Snapshot => Assert.Single(Directory.GetFiles(Folder("original"), "*.dat"));
    public void Dispose() => sandbox.Delete(recursive: true);

    [Fact]
    public void DpapiRoundTripIsProfileBoundAndPreservesTheThreeTrackScopes()
    {
        var edit = Open();
        edit.SelectAudio("title", new(7, "synthetic title", "eng"));
        edit.SelectInternalSubtitle("title", null);
        edit.SelectInternalSubtitle("title", new(4, "English", "eng", IsForced: true), secondary: true);
        edit.SetAudioDelay("hdmi", 230);
        edit.SetSubtitleDelay("ep2", 123);
        edit.SetSubtitleDelay("ep2", 321, secondary: true);
        edit.SetBrightness(.6f, level => level);

        var restored = Open();
        Assert.Equal(edit.Tracks("title"), restored.Tracks("title"));
        Assert.Equal(230, restored.AudioDelay("hdmi"));
        Assert.Equal(123, restored.SubtitleDelay("ep2"));
        Assert.Equal(321, restored.SubtitleDelay("ep2", true));
        Assert.Equal(.6f, restored.Brightness());
        Assert.DoesNotContain("synthetic title", Encoding.UTF8.GetString(File.ReadAllBytes(Snapshot)));

        Directory.CreateDirectory(Folder("different"));
        File.Copy(Snapshot, Path.Combine(Folder("different"), Path.GetFileName(Snapshot)));
        var wrongProfile = Open("different");
        Assert.Null(wrongProfile.Tracks("title"));
        Assert.Null(wrongProfile.Brightness());
        Assert.Equal(0, wrongProfile.AudioDelay("hdmi"));
    }

    [Fact]
    public void CorruptSnapshotIsPreservedWhileEditsStillWorkInMemory()
    {
        Open().SetAudioDelay("speaker", 123);
        var file = Snapshot;
        byte[] damage = [4, 2, 2, 7, 1];
        File.WriteAllBytes(file, damage);
        var damaged = Open();
        Assert.Equal(0, damaged.AudioDelay("speaker"));
        Assert.Equal(77, damaged.SetAudioDelay("speaker", 77));
        Assert.Equal(77, damaged.AudioDelay("speaker"));
        Assert.Equal(damage, File.ReadAllBytes(file));
    }

    [Fact]
    public void LockedDestinationDoesNotLoseExistingSettingsOrBlockNewPlayback()
    {
        var preferences = Open();
        preferences.SetSubtitleDelay("episode", 400);
        var file = Snapshot;
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Equal(500, preferences.SetSubtitleDelay("episode", 500));
            Assert.Equal(500, preferences.SubtitleDelay("episode"));
            Assert.Equal(400, Open().SubtitleDelay("episode"));
        }
        Assert.Single(Directory.GetFiles(Folder("original")));
        preferences.SetAudioDelay("headset", 120);
        Assert.Equal(500, Open().SubtitleDelay("episode"));
    }
}
