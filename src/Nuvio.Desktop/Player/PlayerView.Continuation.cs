using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Localization;
using Nuvio.Application.Player;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Player;

public sealed partial class PlayerView
{
    private TextBlock? _countdown;
    private long _countdownEnd;
    private int _secondsShown;
    private bool _continuing;

    private bool ContinuePlayback(PlaybackSnapshot state, long now)
    {
        if (!state.IsEnded)
        {
            if (_continuing && MenuOpen) CloseMenu();
            offeredNext = _continuing = false;
            return true;
        }
        if (party?.Snapshot != null) return StayForNextEpisode();
        if (!CanPlayNext || _loadStreams == null || _playStream == null) return false;
        if (!_continuing)
        {
            if (_sleep.FinishEpisode()) return false;
            bool immediate = _custom.NextEpisode == NextEpisodeMode.Automatic;
            if (_custom.NextEpisode == NextEpisodeMode.Manual && _sleep.EpisodesRemaining == 0) return false;
            _continuing = true;
            UnlockControls();
            if (immediate)
            {
                OpenStreams(Next, next: true, automatic: true);
                return true;
            }
            var labels = UiStrings.Current;
            OpenMenu(labels[LabelKey.PlayerNextEpisode]);
            _countdown = Label("", true);
            _countdownEnd = now + _custom.CountdownSeconds * 1000L;
            _secondsShown = 0;
            Row(labels[LabelKey.WindowsPlayNextEpisode], () => OpenStreams(Next, next: true, automatic: true));
            Row(labels[LabelKey.ComposePlayerSources], () => OpenStreams(Next, next: true));
            Row(labels[LabelKey.ActionCancel], RequestBack);
        }
        if (_countdown != null)
        {
            int seconds = (int)Math.Ceiling((_countdownEnd - now) / 1000d);
            if (seconds <= 0) OpenStreams(Next, next: true, automatic: true);
            else if (seconds != _secondsShown)
            {
                _secondsShown = seconds;
                _countdown.Text = $"{UiStrings.Current[LabelKey.PlayerNextEpisode]} · {seconds} s";
            }
        }
        // Closing the countdown or source chooser cancels continuation.
        return MenuOpen;
    }

    private string SleepLabel()
    {
        const string title = "Sleep timer";
        if (_sleep.Deadline is { } end)
            return $"{title} · {Math.Max(0, Math.Ceiling((end - Environment.TickCount64) / 60000d))} min";
        return _sleep.EpisodesRemaining > 0 ? $"{title} · {_sleep.EpisodesRemaining} left" : title;
    }

    private void ShowSleepTimer()
    {
        OpenMenu(SleepLabel());
        Row(UiStrings.Current[LabelKey.ComposeActionOff], () => Complete(_sleep.Cancel),
            _sleep.Deadline == null && _sleep.EpisodesRemaining == 0);
        Label("Stop playback in", true);
        foreach (var minutes in new[] { 5, 10, 15, 30, 45, 60, 90, 120 })
            Row($"{minutes} min", () => Complete(() => _sleep.StartMinutes(minutes, Environment.TickCount64)));
        if (!CanPlayNext || party?.Snapshot != null) return;
        Label("Play through and stop after", true);
        Label("Includes the current episode. The next episode will start automatically when available.");
        for (int i = 1; i <= 6; i++)
        {
            int count = i;
            Row(i == 1 ? "This episode" : $"{count} episodes",
                () => Complete(() => _sleep.StartEpisodes(count)), _sleep.EpisodesRemaining == count);
        }
    }

    private void ShowCaptionPresets()
    {
        OpenMenu("Subtitle presets");
        Row(UiStrings.Current[LabelKey.ComposePlayerReset], () => Complete(() => UseCaption(new("Default"))));
        for (int slot = 1; slot <= 3; slot++)
            if (_custom.Caption(slot) is { } preset) Row(preset.Name, () => Complete(() => UseCaption(preset)));
    }
}
