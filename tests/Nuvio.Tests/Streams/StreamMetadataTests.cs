using Nuvio.Application.Streams;
using Nuvio.Domain.Streams;

namespace Nuvio.Tests.Streams;

public sealed class StreamMetadataTests
{
    [Fact]
    public void ParsesProviderAndReleaseFieldsSeparately()
    {
        var row = StreamMetadata.Parse(new("[RD+] Torrentio\nTeleSync",
            "Example.2026.V2.1080p.HDTS.CLEAN.English.Mic.Audio.x264\n👤 2,362 💾 4.46 GB ⚙️ 1337x 🇬🇧 / 🇨🇳", ""));
        Assert.Equal("Torrentio", row.Provider);
        Assert.Equal("RD+", row.Service);
        Assert.Equal(1080, row.Resolution);
        Assert.Equal("TeleSync", row.Source);
        Assert.Equal("English", row.Language);
        Assert.Equal("Mic audio", row.Audio);
        Assert.Equal("x264", row.Codec);
        Assert.Equal(2362, row.Peers);
        Assert.Equal("1337x", row.Indexer);
        Assert.Equal($"{4.46:0.##} GB", row.Size);
        Assert.Equal("Example.2026.V2.1080p.HDTS.CLEAN.English.Mic.Audio.x264", row.Release);
        Assert.Equal("GB / CN", row.Flags);
    }

    [Theory]
    [InlineData("TeleCine", "Example HDTC HIndi 480p 400MB", "Hindi", "", 480)]
    [InlineData("CAM", "Example.1080p.CAMRip.DUBLADO.PT-BR", "Portuguese", "Brazilian dub", 1080)]
    [InlineData("CAM", "Example Tamil HDCAM 720p x264 AAC", "Tamil", "AAC", 720)]
    [InlineData("SCR", "Example Telugu DVDScr x264", "Telugu", "", null)]
    [InlineData("", "Example 720p.CAM.EN-OnlyFlix", "English", "", 720)]
    [InlineData("", "Example HC DCPRip AAC5.1 [PT-BR Dub]", "Portuguese", "Brazilian dub", null)]
    public void RecognizesReleaseTagsWithoutUsingCountryFlags(string label, string release, string language,
        string audio, int? pixels)
    {
        var row = StreamMetadata.Parse(new($"[RD+] Torrentio {label}", $"{release}\n👤 9 💾 413.88 MB ⚙️ EXT 🇮🇳", ""));
        Assert.Equal(language, row.Language);
        Assert.Equal(audio, row.Audio);
        Assert.Equal(pixels, row.Resolution);
        Assert.Equal($"{413.88:0.##} MB", row.Size);
        Assert.Equal("Torrentio", row.Provider);
    }

    [Fact]
    public void StructuredHintsTakePrecedenceOverRoundedReleaseSizes()
    {
        var row = StreamMetadata.Parse(new StreamOption("Provider", "900MB 💾 1.50GB", "")
        {
            VideoSize = 1L << 30,
            Filename = "Show_S01E01_2160p_WEB-DL_HEVC.mkv"
        });
        Assert.Equal(2160, row.Resolution);
        Assert.Equal("WEB-DL", row.Source);
        Assert.Equal("HEVC", row.Codec);
        Assert.Equal(1L << 30, row.SizeBytes);
        Assert.Equal("1 GB", row.Size);
    }

    [Theory]
    [InlineData("Torrentio\nTeleCine", "Example (2026) TSRip", "TeleCine")]
    [InlineData("Torrentio SCR", "Example Telugu DVDScr", "Screener")]
    [InlineData("Torrentio", "Example.1080p.HD-CAM", "CAM")]
    [InlineData("Torrentio", "Example.720p.WEBRip", "WEBRip")]
    [InlineData("Torrentio", "Example DCPRip", "DCPRip")]
    [InlineData("Torrentio", "Example.BluRay.2160p.REMUX.mkv", "Remux")]
    [InlineData("Torrentio Blu-ray", "Example BDRemux", "Remux")]
    [InlineData("Torrentio", "Example 4K UHDRemux", "Remux")]
    [InlineData("Torrentio", "Example.1080p.HDRip", "HDRip")]
    [InlineData("Torrentio CAM", "Example BluRay REMUX", "CAM")]
    [InlineData("Torrentio", "En nombre de otro.1080p.ts", "")]
    public void SourceUsesExplicitLabelsAndRecognizedReleaseTypes(string name, string release, string expected)
    {
        var row = StreamMetadata.Parse(new(name, release, ""));
        Assert.Equal(expected, row.Source);
        Assert.Equal("Torrentio", row.Provider);
        if (expected.Length == 0) Assert.Empty(row.Language);
    }

    [Fact]
    public void SourceQualityRanksRecognizedFormatsIndependentlyOfResolution()
    {
        string[] formats = ["Remux", "BluRay", "WEB-DL", "BDRip", "BRRip", "WEBRip", "DCPRip",
            "HDTV", "HDRip", "DVDRip", "Screener", "TeleCine", "TeleSync", "CAM"];
        var rows = formats.Reverse().Select(source => StreamMetadata.Parse(new("Provider", source, ""))).ToArray();
        Assert.All(rows, row => Assert.NotNull(row.SourceQuality));
        Assert.Equal(formats, rows.OrderByDescending(row => row.SourceQuality).Select(row => row.Source));
        Assert.Null(StreamMetadata.Parse(new("Provider", "Example 4K", "")).SourceQuality);
    }

    [Fact]
    public void PreferredAudioRanksExactThenNeutralTagsBeforeTheNextTarget()
    {
        string[] targets = ["pt-BR", "en"];
        var rows = new[] { "French", "ENG", "Portuguese", "PT-BR" }
            .Select(tag => StreamMetadata.Parse(new("Provider", tag, "")));
        Assert.Equal(["pt-BR", "pt", "en", "fr"],
            rows.OrderBy(row => row.AudioPriority(targets)).Select(row => row.LanguageCode));
        Assert.Null(StreamMetadata.Parse(new("Provider", "English subtitles 🇧🇷", "")).AudioPriority(targets));
    }

    [Fact]
    public void AcceptsPluginQualityAndDecimalCommaSizes()
    {
        var row = StreamMetadata.Parse(new("Release", "Example Media · 4K Blu-ray 1,5 GiB · Seeders: 0", ""));
        Assert.Equal("Example Media", row.Provider);
        Assert.Equal("BluRay", row.Source);
        Assert.Equal(2160, row.Resolution);
        Assert.Equal(1536L << 20, row.SizeBytes);
        Assert.Equal(0, row.Peers);
        Assert.Equal("Release\n4K Blu-ray 1,5 GiB", row.Release);
    }

    [Fact]
    public void PreservesDistinctNotesAndFilenamesWithoutRepeatingMetadata()
    {
        var row = StreamMetadata.Parse(new StreamOption("[RD+] Torrentio\nCAM",
            "Example [H.264/1080p]\r\nexample_dub.MKV\r\n👤 5 💾 700 MB ⚙️ Test_Index 🇯🇵 / 🇫🇷 · Commentary included", "")
        {
            Filename = "example_dub.mkv"
        });
        Assert.Equal("Example [H.264/1080p]\nexample_dub.MKV\nCommentary included", row.Release);
        Assert.Equal("JP / FR", row.Flags);
        Assert.Equal("Test_Index", row.Indexer);
        Assert.Empty(row.Language);
    }

    [Fact]
    public void UsesFilenameWhenDescriptionContainsOnlyProviderFields()
    {
        var row = StreamMetadata.Parse(new StreamOption("[RD+] Torrentio 1080p",
            "👥 42 💾 1 GB ⚙️ EXT\n🇫🇷🇺🇸/🇨🇦/🇫🇷", "") { Filename = "Show.S01E01.mkv" });
        Assert.Equal("Show.S01E01.mkv", row.Release);
        Assert.Equal("FR / US / CA", row.Flags);
        Assert.Empty(row.Language);
    }

    [Theory]
    [InlineData("Director's cut", "", "Director's cut")]
    [InlineData("Direct stream", "", "Direct stream")]
    [InlineData("An original title", "Plugin · 1080p", "An original title")]
    [InlineData("Example", "Example (2026) 1080p", "Example (2026) 1080p")]
    [InlineData("Provider", "👤 many 💾 unknown ⚙️\nCommentary", "👤 many 💾 unknown ⚙️\nCommentary")]
    [InlineData("Provider", "360° VR · 🇬", "360° VR · 🇬")]
    public void KeepsOriginalNamesAndUnrecognizedText(string name, string description, string expected)
    {
        var row = StreamMetadata.Parse(new(name, description, ""));
        Assert.Equal(expected, row.Release);
        Assert.Empty(row.Flags);
    }

    [Theory]
    [InlineData("https://cdn.test/private/720p.mkv?token=private")]
    [InlineData("C:\\private\\clip.720p.mkv")]
    [InlineData("/private/clip.720p.mkv")]
    [InlineData("private/clip.720p.mkv")]
    [InlineData("private/subdir/key")]
    [InlineData("clip.720p.mkv#token=private")]
    [InlineData("clip.720p.mkv?token=private")]
    public void ExcludesAddressesAndPathsFromDisplayFields(string unsafeLabel)
    {
        var row = StreamMetadata.Parse(new StreamOption(unsafeLabel, $"Human label\n{unsafeLabel}", "")
            { Filename = unsafeLabel });
        Assert.Equal("Human label", row.Release);
        Assert.Empty(row.Provider);
        Assert.Null(row.Resolution);
        Assert.DoesNotContain("private", row.ToString());
    }

    [Fact]
    public void KeepsUnknownsEmptyAndNeverInspectsPlaybackUrls()
    {
        var row = StreamMetadata.Parse(new("Direct stream", "French subtitles · 🇷🇺 / 🇬🇧 / 🇯🇵",
            "https://cdn.test/private/720p.English.CAM.H264.5GB?token=private"));
        Assert.Null(row.Resolution);
        Assert.Null(row.SizeBytes);
        Assert.Null(row.Peers);
        Assert.Empty(row.Size);
        Assert.Empty(row.Source);
        Assert.Empty(row.Codec);
        Assert.Empty(row.Language);
        Assert.Empty(row.Audio);
        Assert.Empty(row.Provider);
        Assert.Empty(row.Service);
        Assert.Empty(row.Indexer);
        Assert.Equal("French subtitles", row.Release);
        Assert.Equal("RU / GB / JP", row.Flags);
        Assert.DoesNotContain("private", row.ToString());
    }

    [Fact]
    public void UntrustedCountersCannotOverflow()
    {
        var row = StreamMetadata.Parse(new("Provider", "👤 9,999,999,999 💾 999999999999 TB", ""));
        Assert.Null(row.Peers);
        Assert.Null(row.SizeBytes);
        Assert.Equal("👤 9,999,999,999 💾 999999999999 TB", row.Release);
    }
}
