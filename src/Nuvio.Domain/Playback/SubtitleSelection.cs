namespace Nuvio.Domain.Playback;

public sealed record SubtitleTrack(long Id, string? Language, string? Label = null, bool Forced = false)
{
    public bool IsForced => Forced || HasHint(Label, "forced") || HasHint(Language, "forced") ||
        HasHint(Label, "songs") && HasHint(Label, "sign");

    private static bool HasHint(string? label, string hint) =>
        label?.Contains(hint, StringComparison.OrdinalIgnoreCase) == true;
}

/// <summary>Only the selected audio can trigger forced captions. Never substitute a full translation for them.</summary>
public static class SubtitleSelection
{
    public static long? Choose(TrackLanguages preferences, string deviceLanguage, string? selectedAudio,
        IReadOnlyList<SubtitleTrack> tracks)
    {
        var audio = ContentLanguage.Normalize(selectedAudio);
        var targets = preferences.SubtitleTargets(deviceLanguage);
        var primary = targets.Count > 0 ? ContentLanguage.Normalize(targets[0]) : null;
        if (preferences.UseForcedSubtitles && audio != null)
        {
            var matches = primary != null ? Matches(audio, primary) :
                preferences.AudioTargets(deviceLanguage).Any(t => Matches(audio, ContentLanguage.Normalize(t)));
            if (matches)
                return Find(tracks, primary ?? audio, forced: true);
        }

        foreach (var target in targets)
            if (ContentLanguage.Normalize(target) is { } tag && Find(tracks, tag, forced: false) is { } id)
                return id;
        return null;
    }

    private static long? Find(IReadOnlyList<SubtitleTrack> tracks, string target, bool forced)
    {
        long? generic = null;
        foreach (var track in tracks)
        {
            if (track.IsForced != forced) continue;
            var tag = ContentLanguage.Normalize(track.Language) ?? LanguageFromLabel(track.Label);
            if (tag == target) return track.Id;
            if (tag != null && Matches(tag, target)) generic ??= track.Id;
        }
        return generic;
    }

    private static bool Matches(string tag, string? target) =>
        target != null && (tag == target || target.StartsWith(tag + "-", StringComparison.Ordinal));

    private static string? LanguageFromLabel(string? label)
    {
        if (label is not { Length: > 0 and <= 256 }) return null;
        foreach (var word in label.Split([' ', '.', '(', ')', '[', ']'], StringSplitOptions.RemoveEmptyEntries))
            if (ContentLanguage.Normalize(word) is { } tag) return tag;
        return null;
    }
}
