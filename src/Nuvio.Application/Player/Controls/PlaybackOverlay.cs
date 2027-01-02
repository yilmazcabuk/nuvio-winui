namespace Nuvio.Application.Player.Controls;

public sealed record PlayerChapter(TimeSpan Start, string Title);
public sealed record PlayerSkip(TimeSpan Start, TimeSpan End, string Label)
{
    /// <summary>Offer a button for a labeled, bounded opening. Never infer an end from the movie duration.</summary>
    public static PlayerSkip? Opening(IReadOnlyList<PlayerChapter> chapters)
    {
        for (int i = 0; i + 1 < chapters.Count; i++)
        {
            var chapter = chapters[i];
            if (chapter.Title.Trim().ToUpperInvariant() is not ("OPENING" or "INTRO" or "OPENING CREDITS" or "OP"))
                continue;
            var end = chapters[i + 1].Start;
            if (chapter.Start >= TimeSpan.Zero && chapter.Start < end && end - chapter.Start <= TimeSpan.FromMinutes(3))
                return new(chapter.Start, end, "Skip intro");
        }
        return null;
    }
}

/// <summary>Interaction deadlines do not depend on animations or the display refresh rate.</summary>
public sealed class PlaybackOverlay
{
    private long? skipStarted;
    private long? guideStarted;
    private long? paused;
    private string? loading;
    public long Activity { get; private set; }
    public bool Hover { get; set; }
    public int AutoHideMilliseconds { get; set; } = 3500;
    public bool Visible { get; private set; } = true;
    public bool ShowPauseInfo { get; private set; }
    public bool ShowGuide { get; private set; }
    public double SkipProgress { get; private set; } = 1;
    public bool ShowSkip => SkipProgress < 1;
    public bool SystemAnimations { get; set; } = true;
    public bool ReduceMotion { get; set; }
    public bool Animate => SystemAnimations && !ReduceMotion;

    public void Reveal(long now)
    {
        Activity = now;
        Visible = true;
        ShowPauseInfo = false;
    }

    public void Update(long now, bool playing, bool focusInside, bool skipAvailable, bool guideAvailable)
    {
        if (playing) paused = null;
        else paused ??= now;
        bool pinned = focusInside || Hover || AutoHideMilliseconds == 0;
        long idle = now - Activity;
        ShowPauseInfo = !pinned && paused.HasValue && now - paused >= 5000 && idle >= 5000;
        if (Visible && !pinned && (playing ? idle >= AutoHideMilliseconds : ShowPauseInfo)) Visible = false;
        if (skipAvailable) skipStarted ??= now;
        else skipStarted = null;
        SkipProgress = skipStarted.HasValue ? Math.Clamp((now - skipStarted.Value) / 10000d, 0, 1) : 1;
        if (guideAvailable) guideStarted ??= now;
        ShowGuide = guideAvailable && now - guideStarted < 5000;
    }

    public bool StartLoadingAnimation(string? text)
    {
        bool start = text != null && text != loading && Animate;
        loading = text;
        return start;
    }

    public static (TimeSpan Position, string? Chapter) Preview(double fraction, TimeSpan duration,
        IReadOnlyList<PlayerChapter> chapters)
    {
        var position = duration * Math.Clamp(fraction, 0, 1);
        for (int i = chapters.Count - 1; i >= 0; i--)
            if (chapters[i].Start <= position) return (position, chapters[i].Title);
        return (position, null);
    }
}
