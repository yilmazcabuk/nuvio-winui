namespace Nuvio.Domain.Playback;

public static class AudioSelection
{
    public static int? Choose(TrackLanguages preferences, string deviceLanguage,
        IReadOnlyList<(int Id, string? Language)> tracks)
    {
        foreach (var target in preferences.AudioTargets(deviceLanguage))
        {
            if (ContentLanguage.Normalize(target) is not { } tag) continue;
            int? fallback = null;
            foreach (var (id, language) in tracks)
            {
                var current = ContentLanguage.Normalize(language);
                if (current == tag) return id;
                if (current != null && tag.StartsWith(current + "-", StringComparison.Ordinal)) fallback ??= id;
            }
            if (fallback != null) return fallback;
        }
        return null;
    }
}
