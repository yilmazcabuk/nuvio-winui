using System.Diagnostics;
using Nuvio.Media.Player;

namespace Nuvio.Tests.Player;

[Collection(nameof(FlyleafEngineCollection))]
public sealed class SubtitleConfirmationTests
{
    [Fact]
    public async Task DecoderConfirmsSelectionAndKeepsTheLastChoiceOnFailure()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(folder.FullName, "show.mp4");
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "resume.mp4"), file);
            var sidecar = Path.Combine(folder.FullName, "show.en.srt");
            const string content = "1\n00:00:00,000 --> 00:00:07,000\nDialogue\n\n";
            await File.WriteAllTextAsync(sidecar, content);
            await using var player = new FlyleafPlayer(file, 320, 180, paused: true, volume: 0, textCaptions: true);
            await WaitFor(player, () => player.Snapshot.IsReady);
            var id = Assert.Single(player.SubtitleTracks).Id;
            File.Delete(sidecar);
            Assert.False(await player.SelectPrimarySubtitleAsync(id, default));
            Assert.Null(player.SubtitleId);
            await File.WriteAllTextAsync(sidecar, content);
            Assert.True(await player.SelectPrimarySubtitleAsync(id, default));
            Assert.Equal(id, player.SubtitleId);
            Assert.Equal(sidecar, player.ExternalSubtitlePath);
            player.SetPaused(false);
            player.Seek(TimeSpan.FromSeconds(1));
            await WaitFor(player, () => player.Snapshot.HasUserSeek && player.SubtitleText.Contains("Dialogue"));
            Assert.False(await player.LoadPrimarySubtitleAsync(Path.Combine(folder.FullName, "missing.srt"), default));
            Assert.False(await player.SelectPrimarySubtitleAsync(999, default));
            var invalid = Path.Combine(folder.FullName, "broken.srt");
            await File.WriteAllTextAsync(invalid, "Not a subtitle file");
            Assert.False(await player.LoadPrimarySubtitleAsync(invalid, default));
            Assert.Null(player.Snapshot.Error);
            Assert.Equal(id, player.SubtitleId);
            player.Seek(TimeSpan.FromSeconds(2));
            await WaitFor(player, () => player.Snapshot.LastSeek?.Sequence == 2 && player.SubtitleText.Contains("Dialogue"));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                player.SelectPrimarySubtitleAsync(null, new CancellationToken(canceled: true)));
            Assert.Equal(id, player.SubtitleId);
            Assert.True(await player.SelectPrimarySubtitleAsync(null, default));
            Assert.Null(player.SubtitleId);
            Assert.True(await player.LoadPrimarySubtitleAsync(sidecar, default));
            await player.DisposeAsync();
            Assert.False(await player.LoadPrimarySubtitleAsync(sidecar, default));
        }
        finally { folder.Delete(recursive: true); }
    }

    [Fact]
    public async Task ClosingDuringStartupCannotLeaveAnOutstandingSubtitleRequest()
    {
        var clip = Path.Combine(AppContext.BaseDirectory, "Fixtures", "resume.mp4");
        await using var player = new FlyleafPlayer(clip, 320, 180, paused: true, volume: 0);
        var task = player.SelectPrimarySubtitleAsync(1000, default);
        await player.DisposeAsync();
        Assert.False(await task.WaitAsync(TimeSpan.FromSeconds(3)));
    }

    [Fact]
    public async Task SecondaryLayerRetainsLongDialogueAcrossShortSignsAndDelayChanges()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(folder.FullName, "overlap.srt");
            await File.WriteAllTextAsync(path,
                "1\n00:00:00,200 --> 00:00:06,000\nDialogue\n\n2\n00:00:02,000 --> 00:00:03,000\nSign\n\n");
            var clip = Path.Combine(AppContext.BaseDirectory, "Fixtures", "resume.mp4");
            await using var player = new FlyleafPlayer(clip, 320, 180, TimeSpan.FromSeconds(4), paused: true, volume: 0);
            await WaitFor(player, () => player.Snapshot.IsReady);
            player.LoadSubtitle(path, secondary: true);
            await WaitFor(player, () => player.SecondarySubtitleId.HasValue);
            Assert.Equal("Dialogue", player.SecondarySubtitleText);
            player.SetSubtitleDelay(TimeSpan.FromMilliseconds(1500), secondary: true);
            await WaitFor(player, () => player.SecondarySubtitleText == "Dialogue\nSign");
            player.SetSubtitleDelay(TimeSpan.Zero, secondary: true);
            await WaitFor(player, () => player.SecondarySubtitleText == "Dialogue");
        }
        finally { folder.Delete(recursive: true); }
    }

    private static async Task WaitFor(FlyleafPlayer player, Func<bool> ready)
    {
        var timer = Stopwatch.StartNew();
        while (!ready())
        {
            Assert.Null(player.Snapshot.Error);
            Assert.True(timer.Elapsed.TotalSeconds < 8, $"Timed out during playback. Last snapshot: {player.Snapshot}");
            await Task.Delay(20);
        }
    }
}
