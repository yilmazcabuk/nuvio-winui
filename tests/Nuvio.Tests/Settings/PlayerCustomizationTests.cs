using Nuvio.Application.Player.Controls;
using Nuvio.Application.Settings;
using Nuvio.Domain.Settings;
using Nuvio.Infrastructure.Settings;

namespace Nuvio.Tests.Settings;

public sealed class PlayerCustomizationTests
{
    [Fact]
    public async Task PlaybackChoicesRoundTripThroughLocalStorageAndPortableSettings()
    {
        var root = Directory.CreateTempSubdirectory("nuvio-player-");
        try
        {
            var settings = new ProfileSettings
            {
                Player = new()
                {
                    Layout = PlayerControlLayout.Unified, Hidden = PlayerTool.Audio | PlayerTool.Rewind,
                    ToolOrder = "Subtitles,Speed,Next,Resize,Sources,Chapters,Audio,Fullscreen",
                    BackSeconds = 5, ForwardSeconds = 30, AutoHideMilliseconds = 0, HoldSpeed = 2.5,
                    Intro = IntroMode.Automatic, NextEpisode = NextEpisodeMode.Countdown, CountdownSeconds = 5,
                    Shortcuts = new PlayerShortcuts().Assign(0, 'S'), TimelineColor = TimelineColor.Coral,
                    TimelineThickness = 8, PreviewWidth = 112, ChapterMarkers = false, SelectedCaption = 2,
                    Caption1 = new("Sofa", ScalePercent: 160),
                    Caption2 = new("Languages", CaptionTypeface.Consolas, CaptionColor.Yellow, CaptionColor.Cyan, 90, false, true)
                }
            };
            var pending = new ProfileSettingsState(new()).Edit(new(), settings, true);
            Assert.Equal(PreferenceFields.Player, pending.Pending);
            var remote = new ProfileSettings { ColorTheme = ProfileTheme.Gold };
            Assert.Equal(remote with { Player = settings.Player }, pending.Merge(remote));
            ProfileSettingsService Open() => new(new JsonProfileSettingsStore(root.FullName));
            var file = Path.Combine(root.FullName, "portable.json");
            await Open().SaveAsync(settings);
            var loaded = Open();
            await loaded.LoadAsync();
            Assert.Equal(settings, loaded.Current);
            await loaded.ExportAsync(file, loaded.Current);
            var imported = await Open().PreviewImportAsync(file, new());
            Assert.Equal(settings, imported);
            Assert.Equal(PlayerTool.Subtitles, imported.Player.Tools()[0]);
            Assert.False(imported.Player.IsVisible(PlayerTool.Audio));
            Assert.True(imported.Player.IsVisible(PlayerTool.Next));
            Assert.Equal(0, imported.Player.SetCaption(2, null).SelectedCaption);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void InvalidPlayerControlsAreRejected()
    {
        PlayerCustomization defaults = new();
        Assert.True(defaults.IsValid());
        foreach (var bad in new[]
        {
            defaults with { Layout = (PlayerControlLayout)12 },
            defaults with { Hidden = (PlayerTool)8192 },
            defaults with { ToolOrder = "Next,Next,Speed,Sources,Chapters,Audio,Subtitles,Fullscreen" },
            defaults with { ToolOrder = "Next,Resize,Speed,Sources,Chapters,Audio,Subtitles,FullScreen" },
            defaults with { BackSeconds = 0 }, defaults with { ForwardSeconds = 91 },
            defaults with { HoldSpeed = double.NaN }, defaults with { AutoHideMilliseconds = -1 },
            defaults with { CountdownSeconds = 0 }, defaults with { TimelineThickness = 0 },
            defaults with { PreviewWidth = 1 }, defaults with { SelectedCaption = 1 },
            defaults with { Caption1 = new(" ", CaptionTypeface.Arial) },
            defaults with { Caption1 = new("Default", ScalePercent: 200) },
            defaults with { Shortcuts = new(Play: 'A') }, defaults with { Shortcuts = new(Mute: ' ') }
        })
            Assert.False((new ProfileSettings { Player = bad }).IsValid());
    }

    [Fact]
    public void RemappingSwapsBoundLettersAndReleasesAnUnusedOne()
    {
        var keys = new PlayerShortcuts().Assign(0, 'M');
        Assert.Equal('M', keys.Play);
        Assert.Equal('K', keys.Mute);
        Assert.True(keys.IsValid());
        keys = keys.Assign(3, 'Q');
        Assert.Equal('Q', keys.Mute);
        Assert.DoesNotContain('K', keys.Letters());
        Assert.True(keys.IsValid());
        Assert.Throws<ArgumentOutOfRangeException>(() => keys.Assign(2, '#'));
    }

    [Fact]
    public void AutoHideRespectsHoverAndAlwaysVisible()
    {
        var chrome = new PlaybackOverlay { AutoHideMilliseconds = 1000 };
        chrome.Reveal(100);
        chrome.Update(1099, true, false, false, false);
        Assert.True(chrome.Visible);
        chrome.Hover = true;
        chrome.Update(1100, true, false, false, false);
        Assert.True(chrome.Visible);
        chrome.Hover = false;
        chrome.Update(1101, true, false, false, false);
        Assert.False(chrome.Visible);
        chrome.AutoHideMilliseconds = 0;
        chrome.Reveal(1200);
        chrome.Update(8000, true, false, false, false);
        chrome.Update(18000, false, false, false, false);
        chrome.Update(30000, false, false, false, false);
        Assert.True(chrome.Visible);
        Assert.False(chrome.ShowPauseInfo);
    }

    [Fact]
    public void EpisodeAndTimeLimitsReplaceEachOtherAndCanBeCancelled()
    {
        var timer = new PlaybackSleepTimer();
        timer.StartMinutes(5, 100);
        Assert.False(timer.Expired(300099));
        Assert.True(timer.Expired(300100));
        timer.StartEpisodes(2);
        Assert.False(timer.Expired(300101));
        Assert.False(timer.FinishEpisode());
        Assert.True(timer.FinishEpisode());
        Assert.False(timer.FinishEpisode());
        timer.StartEpisodes(1);
        timer.StartMinutes(1, 0);
        Assert.False(timer.FinishEpisode());
        timer.Cancel();
        Assert.False(timer.Expired(60000));
        Assert.Throws<ArgumentOutOfRangeException>(() => timer.StartEpisodes(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => timer.StartMinutes(-1, 0));
    }
}
