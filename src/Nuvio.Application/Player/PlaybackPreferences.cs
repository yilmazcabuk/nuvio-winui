using Nuvio.Domain.Playback;

namespace Nuvio.Application.Player;

/// <summary>Binds the profile preferences to the original playback identity, independent of stream URLs.</summary>
public sealed class PlaybackPreferences(EditPlaybackPreferences editor, PlaybackSession session)
{
    public int? PreferredAudio(IReadOnlyList<PlaybackTrack> tracks) =>
        editor.ResolveAudio(session.ParentMetaId, tracks);

    public bool PreferredSubtitle(IReadOnlyList<PlaybackTrack> tracks, out int? id, bool secondary = false) =>
        editor.TryResolveSubtitle(session.ParentMetaId, tracks, out id, secondary);

    public void AudioSelected(PlaybackTrack track) => editor.SelectAudio(session.ParentMetaId, track);

    public void SubtitleSelected(PlaybackTrack? track, bool secondary) =>
        editor.SelectInternalSubtitle(session.ParentMetaId, track, secondary);

    public TimeSpan AudioDelay(string? device) => TimeSpan.FromMilliseconds(editor.AudioDelay(device));
    public TimeSpan SubtitleDelay(bool secondary) => TimeSpan.FromMilliseconds(editor.SubtitleDelay(session.VideoId, secondary));
    public void SaveAudioDelay(string? device, TimeSpan delay) => editor.SetAudioDelay(device, Milliseconds(delay));
    public void SaveSubtitleDelay(bool secondary, TimeSpan delay) =>
        editor.SetSubtitleDelay(session.VideoId, Milliseconds(delay), secondary);

    private static int Milliseconds(TimeSpan delay) => (int)Math.Clamp(delay.TotalMilliseconds, int.MinValue, int.MaxValue);

    public float? Brightness => editor.Brightness();
    public void SaveBrightness(float applied) => editor.SetBrightness(applied, _ => applied);
}
