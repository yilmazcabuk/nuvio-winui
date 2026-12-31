using Microsoft.UI.Xaml;
using Nuvio.Application.Localization;
using global::Windows.System;

namespace Nuvio.Desktop.Player;

public sealed partial class PlayerView
{
    private async Task CheckPlayerUpdatesAsync(MediaFixture media, Action<bool, string> check)
    {
        var labels = UiStrings.Current;
        Width = 640;
        Height = 480;
        UpdateLayout();
        Reveal();
        var original = media.Snapshot;
        int seeks = media.Seeks;
        int retries = 0;
        void Retry() => retries++;
        RetryRequested += Retry;
        long now = Environment.TickCount64;
        var stalled = original with { IsPaused = false, IsBuffering = true };
        RefreshOverlays(stalled, now);
        RefreshOverlays(stalled, now + 200);
        check(Opening.Visibility == Visibility.Collapsed, "Short stalls stay silent");
        RefreshOverlays(stalled, now + 500);
        check(LoadingLabel.Text == labels[LabelKey.PartyBuffering] && Opening.Visibility == Visibility.Visible &&
            StallActions.Visibility == Visibility.Collapsed, "Sustained buffering shows a localized live status");
        RefreshOverlays(stalled, now + 10500);
        check(StallActions.Visibility == Visibility.Visible && Opening.IsHitTestVisible &&
            StallRetry.Visibility == Visibility.Visible && StallSources.Visibility == Visibility.Visible &&
            !Failed && retries == 0, "Stalls expose recovery without replacing playback");
        await CapturePartyAsync("player-stall");
        RetryRequested -= Retry;
        var seeking = stalled with { IsSeeking = true, IsPaused = true };
        RefreshOverlays(seeking, now + 11000);
        RefreshOverlays(seeking, now + 11500);
        check(LoadingLabel.Text == labels[LabelKey.WindowsSeeking] && StallActions.Visibility == Visibility.Collapsed,
            "A paused seek has its own feedback and recovery deadline");
        RefreshOverlays(original with { IsPaused = true }, now + 12000);
        check(Opening.Visibility == Visibility.Collapsed, "A confirmed frame clears waiting feedback");

        var details = media.Details;
        media.Details = new(0, 0, 0, false, false);
        RouteKey(VirtualKey.I);
        check(_videoInfo != null && !_videoInfo.Text.Contains("0 × 0"),
            "Playback information waits for the decoder's first dimensions");
        media.Details = details;
        RefreshPlaybackInfo(now);
        check(MenuOpen && _videoInfo?.Text.Contains("1920") == true && _waitInfo?.Text.Contains("×") == true,
            "Playback information exposes video format and stall totals");
        GoBack();
        RouteKey(VirtualKey.GamepadView);
        check(MenuOpen && VolumeTrack.Visibility == Visibility.Collapsed && _compactVolume != null,
            "Compact audio menu exposes the full volume slider");
        await CapturePartyAsync("player-volume");
        _compactVolume!.Value = 125;
        check(media.Snapshot.Volume == 125, "Compact volume reaches boosted levels");
        _compactVolume.Value = original.Volume;
        GoBack();
        RouteKey(VirtualKey.GamepadX);
        check(_subtitleMenu != null, "Controller X opens subtitle selection");
        GoBack();

        media.LocalVideoPath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "resume.mp4");
        PreviewAt(.01, true);
        PreviewAt(.04, true);
        for (int i = 0; i < 160 && previewWork != null; i++) await Task.Delay(50);
        UpdateLayout();
        check(PreviewPicture.Source != null && PreviewFrame.ActualHeight >= 89 && PreviewTime.Text == "00:04" &&
            media.Seeks == seeks && _seekBubble.X >= 0 &&
            _seekBubble.X + SeekBubble.ActualWidth <= SeekTrack.ActualWidth + 1,
            "Local hover shows the latest frame without moving the main player");
        await CapturePartyAsync("player-thumbnail");
        PreviewAt(.02, true);
        ClearPreview();
        await Task.Delay(200);
        check(PreviewPicture.Source == null && previewWork == null && SeekBubble.Visibility == Visibility.Collapsed,
            "Leaving the timeline cancels pending thumbnails");
        media.LocalVideoPath = null;
        PreviewAt(.8, true);
        check(PreviewTime.Text == "01:20" && PreviewPicture.Source == null,
            "Other sources keep the timestamp fallback");
        ClearPreview();
        media.Snapshot = original;
    }
}
