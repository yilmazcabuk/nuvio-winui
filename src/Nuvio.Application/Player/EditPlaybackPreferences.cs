using Nuvio.Domain.Playback;

namespace Nuvio.Application.Player;

public enum PlaybackDelay { AudioOutput, PrimarySubtitle, SecondarySubtitle }

/// <summary>One snapshot per profile. Storage failures must leave playback usable.</summary>
public interface IPlaybackPreferenceStore
{
    PlayerTrackPreferences? LoadTracks(string contentId);
    void SaveTracks(string contentId, PlayerTrackPreferences preferences);
    int? LoadDelay(PlaybackDelay scope, string key);
    void SaveDelay(PlaybackDelay scope, string key, int delayMs);
    float? LoadBrightness();
    void SaveBrightness(float level);
}

public sealed class EditPlaybackPreferences(IPlaybackPreferenceStore store)
{
    private readonly Lock gate = new();

    public PlayerTrackPreferences? Tracks(string contentId)
    {
        if (string.IsNullOrWhiteSpace(contentId)) return null;
        lock (gate) return store.LoadTracks(contentId);
    }

    private void Update(string contentId, Func<PlayerTrackPreferences, PlayerTrackPreferences> change)
    {
        if (string.IsNullOrWhiteSpace(contentId)) return;
        lock (gate)
        {
            var current = store.LoadTracks(contentId) ?? new();
            var next = change(current);
            if (next != current) store.SaveTracks(contentId, next);
        }
    }

    private static TrackPreference Audio(PlaybackTrack track) =>
        TrackPreference.From(track.Id, track.Label, track.Language, track.IsExternal, false, track.Role);

    private static TrackPreference Subtitle(PlaybackTrack track) => TrackPreference.From(track.Id, track.Label,
        track.Language, track.IsExternal, new SubtitleTrack(track.Id, track.Language, track.Label, track.IsForced).IsForced, track.Role);

    public void SelectAudio(string contentId, PlaybackTrack? track) =>
        Update(contentId, current => current with { Audio = track == null ? null : Audio(track) });

    public void SelectInternalSubtitle(string contentId, PlaybackTrack? track, bool secondary = false, bool forced = false)
    {
        var preference = new SubtitlePreference(track == null ? null : Subtitle(forced ? track with { IsForced = true } : track));
        Update(contentId, current => secondary
            ? current with { Secondary = preference } : current with { Primary = preference });
    }

    public int? ResolveAudio(string contentId, IReadOnlyList<PlaybackTrack> tracks) =>
        Tracks(contentId)?.Audio?.Match(tracks.OrderByDescending(t => t.IsDefault).Select(Audio));

    public static int? AutomaticAudio(TrackLanguages? languages, string deviceLanguage, IReadOnlyList<PlaybackTrack> tracks)
    {
        // A commentary stream may be marked default or be the only stream matching a language.
        // A deliberate selection still wins through ResolveAudio above.
        var available = tracks.OrderByDescending(t => t.IsDefault).Select(Audio)
            .Where(t => t.Role != TrackRole.Commentary).ToArray();
        var main = available.Where(t => t.Role == TrackRole.Standard).ToArray();
        if (main.Length == 0) main = available;
        if (languages != null && AudioSelection.Choose(languages, deviceLanguage,
                main.Select(t => (t.Id, t.Language)).ToArray()) is { } selected) return selected;
        return main.Length != tracks.Count ? main.FirstOrDefault()?.Id : null;
    }

    public bool TryResolveSubtitle(string contentId, IReadOnlyList<PlaybackTrack> tracks, out int? id, bool secondary = false)
    {
        var saved = Tracks(contentId);
        var preference = secondary ? saved?.Secondary : saved?.Primary;
        id = preference?.Track?.Match(tracks.Where(t => !secondary || t.SupportsSecondLine)
            .OrderByDescending(t => t.IsDefault).Select(Subtitle));
        return preference != null && (preference.Track == null || id != null);
    }

    public int AudioDelay(string? outputKey) => Delay(PlaybackDelay.AudioOutput, outputKey);
    public int SetAudioDelay(string? outputKey, int delayMs) => SetDelay(PlaybackDelay.AudioOutput, outputKey, delayMs);
    public int SubtitleDelay(string videoId, bool secondary = false) => Delay(Layer(secondary), videoId);
    public int SetSubtitleDelay(string videoId, int delayMs, bool secondary = false) =>
        SetDelay(Layer(secondary), videoId, delayMs);

    private static PlaybackDelay Layer(bool secondary) =>
        secondary ? PlaybackDelay.SecondarySubtitle : PlaybackDelay.PrimarySubtitle;

    private int Delay(PlaybackDelay scope, string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return 0;
        lock (gate) return Math.Clamp(store.LoadDelay(scope, key) ?? 0, -60_000, 60_000);
    }

    private int SetDelay(PlaybackDelay scope, string? key, int milliseconds)
    {
        int bounded = Math.Clamp(milliseconds, -60_000, 60_000);
        if (!string.IsNullOrWhiteSpace(key))
        {
            lock (gate)
                if (store.LoadDelay(scope, key) != bounded) store.SaveDelay(scope, key, bounded);
        }
        return bounded;
    }

    public float? Brightness()
    {
        lock (gate) return store.LoadBrightness() is >= 0 and <= 1 and float value ? value : null;
    }

    public float? SetBrightness(float level, Func<float, float?> apply)
    {
        if (!float.IsFinite(level) || apply(Math.Clamp(level, 0, 1)) is not float actual || actual is not (>= 0 and <= 1))
            return null;
        lock (gate)
            if (store.LoadBrightness() != actual) store.SaveBrightness(actual);
        return actual;
    }
}
