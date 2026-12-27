using Nuvio.Application.Alignment;
using Nuvio.Application.Player;

namespace Nuvio.Desktop.Player;

public sealed partial class PlayerView
{
    private SpeechMonitor? _speechMonitor;
    private long _nextSpeechPoll;

    private static AlignmentSelection SpeechSelection(IPlaybackControls controls, PlaybackSnapshot state) =>
        new(controls.Source, controls.AudioId, controls.SubtitleId, controls.ExternalSubtitlePath, null,
            (long)state.Position.TotalMilliseconds, (long)controls.AudioDelay.TotalMilliseconds);

    private void MonitorSpeech(bool enabled)
    {
        _speechMonitor?.Dispose();
        _speechMonitor = null;
        if (enabled && _alignment != null && _controls != null)
        {
            _speechMonitor = _alignment.StartMonitoring(SpeechSelection(_controls, _player.Snapshot),
                (long)_controls.SubtitleDelay.TotalMilliseconds);
            ShowMessage("Speech sync started.");
        }
    }

    private void PollSpeech(PlaybackSnapshot state, long now)
    {
        _nextSpeechPoll = now + SpeechMonitor.IntervalMs;
        if (_controls == null || _speechMonitor == null) return;
        if (state.IsEnded || state.Error != null)
        {
            MonitorSpeech(false);
            return;
        }

        var update = _speechMonitor.Poll(SpeechSelection(_controls, state),
            (long)_controls.SubtitleDelay.TotalMilliseconds, state.IsReady && !state.IsPaused && !MenuOpen);
        if (update.SetDelayMs is long delay) _controls.SetSubtitleDelay(TimeSpan.FromMilliseconds(delay));
        switch (update.Event)
        {
            case SpeechEvent.Confirmed: ShowMessage("Speech sync confirmed."); break;
            case SpeechEvent.Adjusted: ShowMessage("Speech sync adjusted."); break;
            case SpeechEvent.Withdrawn: ShowMessage("Speech match lost. Original delay restored."); break;
            case SpeechEvent.Unmatched: ShowMessage("No speech match after five minutes. Try manual timing."); break;
            case SpeechEvent.Failed:
                MonitorSpeech(false);
                ShowMessage("Speech sync stopped. Select local audio and text subtitles.");
                break;
            case SpeechEvent.Stopped: MonitorSpeech(false); break;
        }
    }
}
