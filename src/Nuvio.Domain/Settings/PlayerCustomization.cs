namespace Nuvio.Domain.Settings;

public enum PlayerControlLayout { Floating, Unified, Minimal }
public enum NextEpisodeMode { Manual, Automatic, Countdown }
public enum IntroMode { Button, Automatic, Disabled }
public enum TimelineColor { Accent, White, Cyan, Gold, Coral }
public enum CaptionTypeface { Default, SegoeUI, Arial, Georgia, Consolas }
public enum CaptionColor { White, Gold, Cyan, Yellow, Green }

[Flags]
public enum PlayerTool
{
    None = 0, Next = 1, Resize = 2, Speed = 4, Sources = 8, Chapters = 16, Audio = 32, Subtitles = 64,
    Fullscreen = 128, Volume = 256, Rewind = 512, Forward = 1024, PictureInPicture = 2048, External = 4096
}

public sealed record CaptionPreset(string Name, CaptionTypeface Typeface = CaptionTypeface.Default,
    CaptionColor Primary = CaptionColor.White, CaptionColor Secondary = CaptionColor.Gold,
    int ScalePercent = 100, bool Shade = true, bool Top = false)
{
    public bool IsValid() => Name is { Length: > 0 and <= 32 } && !string.IsNullOrWhiteSpace(Name) &&
        !Name.Any(char.IsControl) && Enum.IsDefined(Typeface) && Enum.IsDefined(Primary) &&
        Enum.IsDefined(Secondary) && ScalePercent is >= 60 and <= 180 && ScalePercent % 10 == 0;
}

/// <summary>Letters supplement fixed platform, accessibility and gamepad bindings.</summary>
public sealed record PlayerShortcuts(char Play = 'K', char Back = 'J', char Forward = 'L',
    char Mute = 'M', char Fullscreen = 'F', char PictureInPicture = 'P', char Audio = 'A',
    char Subtitles = 'C', char Information = 'I')
{
    public const string Defaults = "KJLMFPACI";
    public string Letters() => new([Play, Back, Forward, Mute, Fullscreen, PictureInPicture, Audio, Subtitles, Information]);

    public bool IsValid() => Letters().All(char.IsAsciiLetterUpper) && Letters().Distinct().Count() == Defaults.Length;

    // Swapping resolves collisions without leaving any command unassigned.
    public PlayerShortcuts Assign(int index, char letter)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Defaults.Length);
        if (!char.IsAsciiLetterUpper(letter)) throw new ArgumentOutOfRangeException(nameof(letter));
        var keys = Letters().ToCharArray();
        var other = Array.IndexOf(keys, letter);
        if (other >= 0) keys[other] = keys[index];
        keys[index] = letter;
        return new(keys[0], keys[1], keys[2], keys[3], keys[4], keys[5], keys[6], keys[7], keys[8]);
    }
}

public sealed record PlayerCustomization
{
    public const string DefaultOrder = "Next,Resize,Speed,Sources,Chapters,Audio,Subtitles,Fullscreen";
    public PlayerControlLayout Layout { get; init; }
    public PlayerTool Hidden { get; init; }
    public string ToolOrder { get; init; } = DefaultOrder;
    public int AutoHideMilliseconds { get; init; } = 3500;
    public int BackSeconds { get; init; } = 10;
    public int ForwardSeconds { get; init; } = 10;
    public double HoldSpeed { get; init; } = 2;
    public NextEpisodeMode NextEpisode { get; init; }
    public int CountdownSeconds { get; init; } = 10;
    public IntroMode Intro { get; init; }
    public int TimelineThickness { get; init; } = 4;
    public TimelineColor TimelineColor { get; init; }
    public bool ChapterMarkers { get; init; } = true;
    public int PreviewWidth { get; init; } = 160;
    public PlayerShortcuts Shortcuts { get; init; } = new();
    public CaptionPreset? Caption1 { get; init; }
    public CaptionPreset? Caption2 { get; init; }
    public CaptionPreset? Caption3 { get; init; }
    public int SelectedCaption { get; init; }

    public CaptionPreset? Caption(int slot) => slot switch { 1 => Caption1, 2 => Caption2, 3 => Caption3, _ => null };

    public PlayerCustomization SetCaption(int slot, CaptionPreset? style)
    {
        var changed = slot switch
        {
            1 => this with { Caption1 = style },
            2 => this with { Caption2 = style },
            3 => this with { Caption3 = style },
            _ => throw new ArgumentOutOfRangeException(nameof(slot))
        };
        return style == null && SelectedCaption == slot ? changed with { SelectedCaption = 0 } : changed;
    }

    public bool IsVisible(PlayerTool tool) => !Hidden.HasFlag(tool);
    public PlayerTool[] Tools() => ToolOrder.Split(',').Select(Enum.Parse<PlayerTool>).ToArray();

    public bool IsValid() => Enum.IsDefined(Layout) && ((int)Hidden & ~((int)PlayerTool.External * 2 - 1)) == 0 &&
        ToolOrder?.Length == DefaultOrder.Length &&
        ToolOrder.Split(',').Order(StringComparer.Ordinal).SequenceEqual(DefaultOrder.Split(',').Order(StringComparer.Ordinal)) &&
        (AutoHideMilliseconds is 0 or 3500 || AutoHideMilliseconds is >= 1000 and <= 10000 && AutoHideMilliseconds % 1000 == 0) &&
        BackSeconds is >= 1 and <= 90 && ForwardSeconds is >= 1 and <= 90 && HoldSpeed is 1.5 or 2 or 2.5 or 3 &&
        Enum.IsDefined(NextEpisode) && CountdownSeconds is >= 1 and <= 30 && Enum.IsDefined(Intro) &&
        TimelineThickness is 2 or 4 or 6 or 8 && Enum.IsDefined(TimelineColor) && PreviewWidth is 0 or 112 or 160 or 240 &&
        Shortcuts?.IsValid() == true && Caption1?.IsValid() != false && Caption2?.IsValid() != false &&
        Caption3?.IsValid() != false && (SelectedCaption == 0 || Caption(SelectedCaption) != null);
}
