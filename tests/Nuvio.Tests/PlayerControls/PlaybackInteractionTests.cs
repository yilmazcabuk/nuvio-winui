using Nuvio.Application.Localization;
using Nuvio.Application.Player;
using Nuvio.Application.Player.Controls;
using Nuvio.Domain.Streams;

namespace Nuvio.Tests.PlayerControls;

public sealed class PlaybackInteractionTests
{
    private readonly PlaybackOverlay overlay = new();
    private readonly PlaybackInput input = new();

    [Fact]
    public void ProgressRetainsTracksWhileSelectionChangesOrRemovalRebuildThePanel()
    {
        var menu = new PlaybackMenu<PlaybackTrack>();
        PlaybackTrack[] tracks = [new(3, "English", "en"), new(8, "Japanese", "ja")];
        Assert.Equal(MenuChange.Replace, menu.Update(tracks, 3));
        Assert.Equal(MenuChange.None, menu.Update(null));
        Assert.Equal(tracks, menu.Rows);
        Assert.Equal(MenuChange.Replace, menu.Update(tracks, 8));
        Assert.Equal(MenuChange.None, menu.Update(tracks, 8));
        Assert.Equal(MenuChange.Replace, menu.Update([], null));
        Assert.Empty(menu.Rows);
    }

    [Fact]
    public void WheelSeeksOverTimelineOrWithShiftOtherwiseAdjustsVolume()
    {
        Assert.Equal(InputCommand.Volume, PlaybackInput.Wheel(PlayerFocus.Surface, false, false, false));
        Assert.Equal(InputCommand.Seek, PlaybackInput.Wheel(PlayerFocus.Timeline, false, false, false));
        Assert.Equal(InputCommand.Seek, PlaybackInput.Wheel(PlayerFocus.Surface, false, true, false));
        Assert.Equal(InputCommand.Ignore, PlaybackInput.Wheel(PlayerFocus.Surface, false, false, true));
        Assert.Equal(InputCommand.Ignore, PlaybackInput.Wheel(PlayerFocus.Surface, true, false, false));
    }

    [Fact]
    public void MotionImmediatelyRevealsControlsAndRestartsHideDeadline()
    {
        overlay.Update(3600, true, false, false, false);
        Assert.False(overlay.Visible);
        overlay.Reveal(3800);
        Assert.True(overlay.Visible);
        overlay.Reveal(6800);
        overlay.Update(7700, true, false, false, false);
        Assert.True(overlay.Visible);
        overlay.Update(10500, true, false, false, false);
        Assert.False(overlay.Visible);
    }

    [Fact]
    public void HoverHoldsControlsUntilPointerLeaves()
    {
        overlay.Hover = true;
        overlay.Update(3600, true, false, false, false);
        Assert.True(overlay.Visible);
        overlay.Hover = false;
        overlay.Reveal(3601);
        overlay.Update(7200, true, false, false, false);
        Assert.False(overlay.Visible);
    }

    [Fact]
    public void ArrowOnVolumeAdjustsItInsteadOfSeeking()
    {
        Assert.Equal(InputCommand.Volume, PlaybackInput.Arrow(PlayerFocus.Volume, false));
        Assert.Equal(InputCommand.Seek, PlaybackInput.Arrow(PlayerFocus.Surface, false));
    }

    [Fact]
    public void GlobalVolumeStopsAtNormalLevelAndTheSliderCanReverseAChangeAboveIt()
    {
        Assert.Equal(100, PlaybackInput.VolumeStep(95, 1, false));
        Assert.Equal(100, PlaybackInput.VolumeStep(100, 1, false));
        Assert.Equal(120, PlaybackInput.VolumeStep(120, 1, false));
        Assert.Equal(115, PlaybackInput.VolumeStep(120, -1, true));
        Assert.Equal(120, PlaybackInput.VolumeStep(115, 1, true));
        Assert.Equal(150, PlaybackInput.VolumeStep(148, 1, true));
        Assert.Equal(0, PlaybackInput.VolumeStep(3, -1, true));
    }

    [Theory]
    [InlineData(150)]
    [InlineData(350)]
    [InlineData(490)]
    public void SecondClickWinsEvenWhenTheFirstDeadlinePassesDuringThePress(long delay)
    {
        input.Tap(0, 500);
        Assert.Equal(InputCommand.Ignore, input.Tick(delay));
        Assert.True(input.Begin(PressTarget.Video, PlayerFocus.Surface, delay, 1, true));
        Assert.Equal(InputCommand.Ignore, input.Tick(delay + 40));
        Assert.Equal(InputCommand.Ignore, input.Release(PressTarget.Video));
        Assert.True(input.DoubleTap());
        Assert.Equal(InputCommand.Ignore, input.Tick(1200));
    }

    [Fact]
    public void SingleTapWaitsForSystemTimingAndCancellationOrBoostSuppressesIt()
    {
        input.Tap(0, 750);
        Assert.True(input.TapPending);
        Assert.Equal(InputCommand.Ignore, input.Tick(500));
        Assert.Equal(InputCommand.Toggle, input.Tick(751));
        Assert.Equal(InputCommand.Ignore, input.Tick(790));
        input.Tap(800, 500);
        input.Cancel();
        Assert.False(input.TapPending);
        Assert.Equal(InputCommand.Ignore, input.Tick(1400));
        input.Begin(PressTarget.Video, PlayerFocus.Surface, 1500, 1, true);
        Assert.Equal(InputCommand.Boost, input.Tick(1720));
        Assert.Equal(InputCommand.Restore, input.Release(PressTarget.Video));
        input.Tap(1730, 500);
        Assert.False(input.TapPending);
        Assert.False(input.DoubleTap());
    }

    [Fact]
    public void ExternalHandoffRequiresSupportAndNamesTheDestination()
    {
        var english = new UiStrings("en");
        Assert.Null(PlayerLayout.ExternalLabel(false, "VLC", english));
        Assert.Equal("Open in VLC", PlayerLayout.ExternalLabel(true, "VLC", english));
        Assert.Equal("Open in external player", PlayerLayout.ExternalLabel(true, " ", english));
        Assert.Equal("VLC %1$s で開く", PlayerLayout.ExternalLabel(true, "VLC %1$s", new UiStrings("ja")));
    }

    [Fact]
    public void SpaceOnButtonLeavesActivationToTheButton()
    {
        Assert.False(input.Begin(PressTarget.Space, PlayerFocus.Button, 0, 1, true));
        Assert.Equal(InputCommand.Ignore, input.Release(PressTarget.Space));
    }

    [Fact]
    public void QuickSpaceOnTimelineResumesPlayback()
    {
        Assert.True(input.Begin(PressTarget.Space, PlayerFocus.Timeline, 0, 1, true));
        Assert.Equal(InputCommand.Ignore, input.Tick(160));
        Assert.Equal(InputCommand.Toggle, input.Release(PressTarget.Space));
    }

    [Fact]
    public void FirstTouchRevealsControlsWithoutPausing()
    {
        overlay.Update(3600, true, false, false, false);
        input.Begin(PressTarget.Video, PlayerFocus.Surface, 3601, 1, true, !overlay.Visible);
        overlay.Reveal(3601);
        Assert.True(input.SuppressTap);
        input.Begin(PressTarget.Video, PlayerFocus.Surface, 4100, 1, true, !overlay.Visible);
        Assert.False(input.SuppressTap);
    }

    [Fact]
    public void TabRevealsControlsUntilKeyboardFocusLeaves()
    {
        overlay.Update(3600, true, false, false, false);
        Assert.False(overlay.Visible);
        overlay.Reveal(3601);
        overlay.Update(7200, true, true, false, false);
        Assert.True(overlay.Visible);
        overlay.Update(10800, true, false, false, false);
        Assert.False(overlay.Visible);
    }

    [Theory]
    [InlineData(PressTarget.Space, false)]
    [InlineData(PressTarget.Space, true)]
    [InlineData(PressTarget.Video, true)]
    [InlineData(PressTarget.Video, false)]
    public void HoldRestoresOriginalSpeedOnReleaseOrFocusLoss(PressTarget target, bool lostFocus)
    {
        input.Begin(target, PlayerFocus.Surface, 0, 1.25, true);
        Assert.Equal(InputCommand.Boost, input.Tick(300));
        Assert.Equal(InputCommand.Ignore, input.Tick(500));
        Assert.Equal(InputCommand.Restore, lostFocus ? input.Cancel() : input.Release(target));
        Assert.Equal(1.25, input.OriginalRate);
        Assert.Equal(InputCommand.Ignore, input.Release(target));
    }

    [Fact]
    public void WheelInsideMenusLeavesScrollingAlone() =>
        Assert.Equal(InputCommand.Ignore, PlaybackInput.Wheel(PlayerFocus.Menu, false, true, false));

    [Fact]
    public void ReducedMotionKeepsSkipAndPauseWindows()
    {
        overlay.ReduceMotion = true;
        overlay.Update(0, true, false, true, false);
        overlay.Update(9000, true, false, true, false);
        Assert.True(overlay.ShowSkip);
        Assert.False(overlay.Animate);
        overlay.Update(10500, false, false, true, false);
        Assert.False(overlay.ShowSkip);
        overlay.Update(14500, false, false, false, false);
        Assert.False(overlay.ShowPauseInfo);
        overlay.Update(16000, false, false, false, false);
        Assert.True(overlay.ShowPauseInfo);
    }

    [Fact]
    public void ReducedMotionKeepsParentalGuideReadableForFiveSeconds()
    {
        overlay.ReduceMotion = true;
        overlay.Update(2000, true, false, false, true);
        overlay.Update(6999, true, false, false, true);
        Assert.True(overlay.ShowGuide);
        overlay.Update(7000, true, false, false, true);
        Assert.False(overlay.ShowGuide);
    }

    [Fact]
    public void OverlayRespectsLiveSystemAnimationSettingAndAppOverride()
    {
        Assert.True(overlay.Animate);
        overlay.SystemAnimations = false;
        Assert.False(overlay.Animate);
        overlay.SystemAnimations = true;
        Assert.True(overlay.Animate);
        overlay.ReduceMotion = true;
        Assert.False(overlay.Animate);
    }

    [Fact]
    public void PreviewTracksPointerFocusAndDragWithoutCommittingASeek()
    {
        var duration = TimeSpan.FromSeconds(100);
        PlayerChapter[] chapters = [new(TimeSpan.Zero, "Opening"), new(TimeSpan.FromMinutes(1), "Finale")];
        var hover = PlaybackOverlay.Preview(.75, duration, chapters);
        Assert.Equal(75, hover.Position.TotalSeconds);
        Assert.Equal("Finale", hover.Chapter);
        var focus = PlaybackOverlay.Preview(.3, duration, chapters);
        Assert.Equal(30, focus.Position.TotalSeconds);
        Assert.Equal("Opening", focus.Chapter);
        var drag = PlaybackOverlay.Preview(.85, duration, []);
        Assert.Equal(85, drag.Position.TotalSeconds);
        Assert.Null(drag.Chapter);
    }

    [Fact]
    public void OnlyBoundedOpeningChaptersOfferTheSkipButton()
    {
        var intro = new PlayerChapter(TimeSpan.FromSeconds(5), "Opening credits");
        var episode = new PlayerChapter(TimeSpan.FromSeconds(80), "Part one");
        Assert.Equal(new PlayerSkip(intro.Start, episode.Start, "Skip intro"), PlayerSkip.Opening([intro, episode]));
        Assert.Null(PlayerSkip.Opening([intro]));
        Assert.Null(PlayerSkip.Opening([intro, episode with { Start = TimeSpan.FromMinutes(10) }]));
        Assert.Null(PlayerSkip.Opening([intro with { Title = "Opening scene" }, episode]));
    }

    [Fact]
    public void LoadingTextAnimatesOnlyOnChangeWhenMotionIsAllowed()
    {
        Assert.True(overlay.StartLoadingAnimation("Opening"));
        Assert.False(overlay.StartLoadingAnimation("Opening"));
        Assert.True(overlay.StartLoadingAnimation("Preparing video"));
        overlay.ReduceMotion = true;
        Assert.False(overlay.StartLoadingAnimation("Buffering"));
    }

    [Fact]
    public void LateSourcesAppendWithoutResettingOrRestartingPanelAnimation()
    {
        var menu = new PlaybackMenu<StreamOption>();
        var original = new StreamOption("HD", "", "https://example.test/1");
        var late = new StreamOption("SD", "", "https://example.test/2");
        Assert.Equal(MenuChange.Replace, menu.Update([original]));
        Assert.Equal(MenuChange.Append, menu.Update([original, late]));
        Assert.Same(original, menu.Rows[0]);
        Assert.Equal(MenuChange.None, menu.Update([original, late]));
    }

    [Fact]
    public void IdenticalEpisodeStreamsReturnAfterRefreshingAnEmptyList()
    {
        var menu = new PlaybackMenu<StreamOption>();
        var stream = new StreamOption("HD", "", "https://example.test/1");
        menu.Update([stream]);
        menu.Update([]);
        Assert.Equal(MenuChange.Replace, menu.Update([stream]));
        Assert.Equal("HD", Assert.Single(menu.Rows).Name);
    }

    [Theory]
    [InlineData(767, 18)]
    [InlineData(768, 22)]
    [InlineData(1023, 22)]
    [InlineData(1024, 24)]
    [InlineData(1439, 24)]
    [InlineData(1440, 28)]
    public void ResponsiveSizingUsesLogicalPixels(double width, int title)
    {
        Assert.Equal(title, PlayerLayout.For(width, 720).Title);
        Assert.True(PlayerLayout.For(width, 339).Short);
        Assert.False(PlayerLayout.For(width, 340).Short);
    }
}
