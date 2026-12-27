using Nuvio.Domain.Playback;

namespace Nuvio.Tests.Player;

public sealed class SubtitleSelectionTests
{
    private static readonly SubtitleTrack[] Tracks =
    [
        new(1, "ja", Forced: true), new(2, "eng"), new(3, "en", "Songs & Signs"),
        new(4, "fr", "Forced"), new(5, "fre"), new(6, "pt-BR"), new(7, "pt")
    ];

    [Theory]
    [InlineData("eng", "en", "ja", true, 3)]
    [InlineData("eng", "en", "ja", false, 2)]
    [InlineData("jpn", "en", "ja", true, 2)]
    [InlineData("fr", "en", "fr", true, 2)]
    [InlineData("fra", "device", "none", true, 4)]
    [InlineData("eng", "ja", "fr", true, 5)]
    [InlineData("eng", "forced", "fr", true, 3)]
    [InlineData("jpn", "forced", "none", true, null)]
    [InlineData("eng", "none", "forced", true, 3)]
    [InlineData("eng", "forced", "none", false, null)]
    [InlineData(null, "forced", "none", true, null)]
    [InlineData("ja", "pt", "none", true, 7)]
    [InlineData("ja", "pt-BR", "none", true, 6)]
    public void UsesOnlyTheMatchingKindOfSubtitle(string? audio, string primary, string secondary,
        bool useForced, int? expected)
    {
        var prefs = new TrackLanguages("en", primary, "fr", secondary, useForced);
        Assert.Equal(expected, SubtitleSelection.Choose(prefs, "fr-CA", audio, Tracks));
    }

    [Fact]
    public void MatchingAudioWithoutForcedTranslationsLeavesFullCaptionsOff()
    {
        var prefs = new TrackLanguages("default", "en", "none", "fr");
        Assert.Null(SubtitleSelection.Choose(prefs, "de", "eng", [new(1, "en"), new(2, "fr", Forced: true)]));
        Assert.Equal(9L, SubtitleSelection.Choose(prefs, "de", "eng", [new(9, "und", "English (Forced)")]));
    }
}
