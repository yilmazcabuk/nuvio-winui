using System.Diagnostics;
using System.Globalization;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Settings;
using Nuvio.Media.Player;

namespace Nuvio.Tests.Player;

[Collection(nameof(FlyleafEngineCollection))]
public sealed class TrackLanguageTests
{
    [Theory]
    [InlineData("English", "JP", "en")]
    [InlineData(" ko_KR ", "CHN", "ko")]
    [InlineData("zh-Hant", null, "zh-TW")]
    [InlineData("GER", null, "de")]
    [InlineData(null, "Brazil", "pt")]
    [InlineData("und", "CZE", "cs")]
    [InlineData("en,jp", null, null)]
    [InlineData("device", "unknown", null)]
    public void ContentMetadataResolvesToKnownTags(string? language, string? country, string? expected) =>
        Assert.Equal(expected, ContentLanguage.Resolve(language, country));

    [Fact]
    public void ProfileTargetsPreserveRegionalCodesAndResolveTheDeviceAtPlayback()
    {
        var initial = new ProfileSettings().TrackLanguages();
        Assert.Equal("es-MX", initial.AudioTarget("es-MX"));
        Assert.Null(initial.SubtitleTarget("es-MX"));
        var selected = new TrackLanguages("pt-BR", "es-419");
        Assert.Equal("pt-BR", selected.AudioTarget("tr-TR"));
        Assert.Equal("es-419", selected.SubtitleTarget("tr-TR"));
        var automatic = new TrackLanguages("default", "device");
        Assert.Null(automatic.AudioTarget("zh-TW"));
        Assert.Equal("zh-TW", automatic.SubtitleTarget("zh-TW"));
        Assert.Throws<ArgumentException>(() => new TrackLanguages("en,tr", "none"));
        Assert.Throws<ArgumentException>(() => new TrackLanguages("en", "fr\0en"));
    }

    [Fact]
    public void FallbackTargetsRespectPriorityAndIgnoreDuplicateOrEmptyChoices()
    {
        var tracks = new TrackLanguages("device", "none", "fr", "zh-TW");
        Assert.Equal(["de-DE", "fr"], tracks.AudioTargets("de-DE"));
        Assert.Equal(["FR"], tracks.AudioTargets("FR"));
        Assert.Equal(["fr"], tracks.AudioTargets(""));
        Assert.Equal(["zh-TW"], tracks.SubtitleTargets("it"));
        Assert.Empty(new TrackLanguages("default", "none").AudioTargets("ja"));
        Assert.Throws<ArgumentException>(() => new TrackLanguages("device", "none", "device"));
        Assert.Throws<ArgumentException>(() => new TrackLanguages("device", "none", "none", "es,en"));
    }

    [Theory]
    [InlineData("pt-BR", "pt-BR", "es", true)]
    [InlineData("default", "device", "pt", false)]
    [InlineData("device", "none", "none", null)]
    [InlineData("device", "ja", "pt-BR", true)]
    [InlineData("device", "none", "es-419", false)]
    public async Task FactoryPrefersMatchingSubtitlesOrDisablesThem(string audio, string subtitle, string fallback, bool? red)
    {
        var temp = Directory.CreateTempSubdirectory("nuvio-tracks-");
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("es-MX");
            var video = Path.Combine(temp.FullName, "sample.mp4");
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "resume.mp4"), video);
            await File.WriteAllTextAsync(Path.Combine(temp.FullName, "sample.es.ass"), Caption("FF0000"));
            await File.WriteAllTextAsync(Path.Combine(temp.FullName, "sample.pt.ass"), Caption("0000FF"));
            var profile = new ProfileSettings(PreferredAudioLanguage: audio, PreferredSubtitleLanguage: subtitle,
                SecondarySubtitleLanguage: fallback);
            var factory = new FlyleafPlayerFactory(profile.TrackLanguages());
            await using var player = factory.Create(video, TimeSpan.FromSeconds(1));
            player.SetPaused(true);
            var frame = new byte[player.Width * player.Height * 4];
            var timer = Stopwatch.StartNew();
            while (timer.Elapsed < TimeSpan.FromSeconds(6))
            {
                Assert.Null(player.Snapshot.Error);
                if (player.Snapshot is { IsReady: true, IsPaused: true } && player.TryCopyFrame(frame))
                {
                    var actual = CaptionIsRed(frame, player.Width, player.Height);
                    if (red.HasValue && actual == null)
                    {
                        await Task.Delay(20);
                        continue;
                    }
                    if (!red.HasValue) Assert.Null(((Nuvio.Application.Player.IPlaybackControls)player).SubtitleId);
                    Assert.Equal(red, actual);
                    return;
                }
                await Task.Delay(20);
            }
            Assert.Fail($"Expected the {subtitle} subtitle.");
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void UnknownOriginalFallsBackToDeviceOnlyForPrimaryAudio()
    {
        var primary = new TrackLanguages("original", "none", "fr");
        Assert.Equal(["en", "fr"], primary.AudioTargets("en"));
        Assert.Equal(["fr"], primary.ForContent("French").AudioTargets("en"));
        var secondary = new TrackLanguages("ja", "none", "original");
        Assert.Equal(["ja"], secondary.ForContent("invalid").AudioTargets("en"));
        Assert.Equal(["ja", "cs"], secondary.ForContent("ces").AudioTargets("en"));
    }

    // The fixture has silent English (default), Slovak, then Czech AAC tracks.
    [Theory]
    [InlineData("cs", "sk", "ces")]
    [InlineData("ja", "sk", "slk")]
    [InlineData("default", "cs", "ces")]
    [InlineData("default", "none", "eng")]
    [InlineData("original", "sk", "ces")]
    [InlineData("ja", "original", "ces")]
    public async Task SelectsAudioFromCompetingTracks(string primary, string secondary, string expected)
    {
        var profile = new ProfileSettings(PreferredAudioLanguage: primary, SecondaryAudioLanguage: secondary);
        var video = Path.Combine(AppContext.BaseDirectory, "Fixtures", "languages.mp4");
        var factory = new FlyleafPlayerFactory(profile.TrackLanguages());
        await using var player = factory.Create(video, TimeSpan.Zero, "cs");
        player.SetPaused(true);
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed < TimeSpan.FromSeconds(6))
        {
            var state = player.Snapshot;
            Assert.Null(state.Error);
            if (state.IsReady && state.IsPaused && state.AudioLanguage == expected) return;
            await Task.Delay(20);
        }
        Assert.Fail($"Expected {expected}, got {player.Snapshot.AudioLanguage ?? "no audio tag"}.");
    }

    [Theory]
    [InlineData("en", "en", true, true)]
    [InlineData("en", "forced", true, true)]
    [InlineData("en", "en", false, false)]
    [InlineData("cs", "en", true, false)]
    public async Task EmbeddedDispositionDistinguishesFullFromForcedCaptions(
        string audio, string subtitle, bool useForced, bool red)
    {
        var prefs = new TrackLanguages(audio, subtitle, useForcedSubtitles: useForced);
        var video = Path.Combine(AppContext.BaseDirectory, "Fixtures", "captions.mkv");
        await using var player = new FlyleafPlayerFactory(prefs).Create(video, TimeSpan.FromSeconds(1));
        player.SetPaused(true);
        var frame = new byte[player.Width * player.Height * 4];
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed < TimeSpan.FromSeconds(6))
        {
            Assert.Null(player.Snapshot.Error);
            if (player.Snapshot is { IsReady: true, IsPaused: true } && player.TryCopyFrame(frame) &&
                CaptionIsRed(frame, player.Width, player.Height) is { } result)
            {
                Assert.Equal(red, result);
                return;
            }
            await Task.Delay(20);
        }
        Assert.Fail("Expected embedded captions on the paused frame.");
    }

    // ASS drawings make language selection visible without depending on installed fonts.
    private static string Caption(string color) => $$"""
        [Script Info]
        ScriptType: v4.00+
        PlayResX: 320
        PlayResY: 180

        [Events]
        Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
        Dialogue: 0,0:00:00.00,0:00:03.00,Default,,0,0,0,,{\an7\pos(0,0)\bord0\shad0\1c&H{{color}}&\p1}m 0 0 l 320 0 320 180 0 180
        """;

    private static bool? CaptionIsRed(byte[] frame, int width, int height)
    {
        bool red = true, blue = true;
        for (int y = height / 4; y < height; y += height / 4)
        for (int x = width / 4; x < width; x += width / 4)
        {
            int pixel = (y * width + x) * 4;
            blue &= frame[pixel] > 220 && frame[pixel + 1] < 35 && frame[pixel + 2] < 35;
            red &= frame[pixel] < 35 && frame[pixel + 1] < 35 && frame[pixel + 2] > 220;
        }
        return red ? true : blue ? false : null;
    }
}
