using System.Globalization;
using System.Resources;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Nuvio.Application.Localization;
using Nuvio.Domain.Localization;

namespace Nuvio.Tests.Localization;

public sealed class UiStringsTests
{
    private static string ResourceFolder([CallerFilePath] string path = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "../../../src/Nuvio.Application/Localization"));

    [Theory]
    [InlineData("ar-EG", true)]
    [InlineData("he", true)]
    [InlineData("iw-IL", true)]
    [InlineData("ur-PK", true)]
    [InlineData("tr-TR", false)]
    [InlineData("fa", false)] // The unsupported UI uses the neutral English resources.
    public void DirectionFollowsTheResolvedUi(string tag, bool rtl) =>
        Assert.Equal(rtl, new UiStrings(tag).IsRightToLeft);

    [Fact]
    public void LibraryEpisodeTitlesRespectTheResolvedLanguage()
    {
        var arabic = new UiStrings("ar-EG");
        Assert.Equal("الموسم 3", arabic.Format(LabelKey.EpisodesSeason, 3));
        Assert.Equal("تعديل الملف الشخصي", arabic[LabelKey.ProfileEditEditTitle]);
        Assert.Equal("الاستئناف من 10:24", arabic.Format(LabelKey.StreamsResumeFromTime, "10:24"));
        Assert.Equal("Next up S2 E3", new UiStrings("unknown").Format(LabelKey.ContinueWatchingUpNextEpisode, 2, 3));
    }

    [Fact]
    public void TranslatedLabelsKeepEveryFormatArgument()
    {
        static Dictionary<string, string[]> Read(string file) =>
            XDocument.Load(file).Root!.Elements("data")
                .Where(item => !item.Attribute("name")!.Value.Contains('_'))
                .ToDictionary(item => item.Attribute("name")!.Value, item =>
                    Regex.Matches(item.Element("value")!.Value, @"%(?:\d+\$)?[ds]")
                        .Select(match => match.Value).Order(StringComparer.Ordinal).ToArray());

        var neutral = Read(Path.Combine(ResourceFolder(), "Labels.resx"));
        foreach (var file in Directory.GetFiles(ResourceFolder(), "Labels.*.resx"))
        {
            var translation = Read(file);
            foreach (var (key, arguments) in translation)
                Assert.True(neutral[key].SequenceEqual(arguments), $"{file} {key}");
            Assert.Equal(neutral.Keys.Order(), translation.Keys.Order());
        }
    }

    [Theory]
    [InlineData("Home/HomeView.xaml", "Nuvio", "Wordmark.png")]
    [InlineData("Home/HomeView.xaml", "IMDb", "Details/rating_imdb.png")]
    [InlineData("Profiles/ProfilePicker.xaml", "Nuvio", "Wordmark.png")]
    [InlineData("Details/DetailsView.xaml", "TMDB", "Details/rating_tmdb.png")]
    public void BrandAssetsKeepTheirNameAndDirection(string view, string brand, string resource)
    {
        var path = Path.Combine(ResourceFolder(), "../../Nuvio.Desktop", view);
        var image = Assert.Single(XDocument.Load(path).Descendants(), item =>
            item.Name.LocalName == "Image" && item.Attribute("Source")?.Value == "ms-appx:///Assets/" + resource);
        Assert.Equal(brand, image.Attribute("AutomationProperties.Name")?.Value);
        Assert.Equal("LeftToRight", image.Attribute("FlowDirection")?.Value);
    }

    [Fact]
    public void PlayerTimingKeepsElapsedTimeBeforeDurationInRightToLeftLayouts()
    {
        var path = Path.Combine(ResourceFolder(), "../../Nuvio.Desktop/Player/PlayerView.xaml");
        var controls = XDocument.Load(path).Descendants();
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        foreach (var name in new[] { "Screen", "Timeline", "Elapsed", "SeekTrack", "Transport", "Next", "Clock", "VolumeTrack" })
        {
            var element = Assert.Single(controls, item => item.Attribute(xaml + "Name")?.Value == name);
            Assert.Equal("LeftToRight", element.Attribute("FlowDirection")?.Value);
        }
    }

    [Fact]
    public void XamlLabelsUseKnownKeysOnlyOnTextProperties()
    {
        string[] properties = ["Text", "AutomationProperties.Name", "Content", "ToolTipService.ToolTip", "Header",
            "CloseButtonText", "PrimaryButtonText", "SecondaryButtonText", "PlaceholderText", "Title"];
        var desktop = Path.Combine(ResourceFolder(), "../../Nuvio.Desktop");
        foreach (var folder in new[] { "Home", "Profiles", "Details", "Streams", "Player", "Integration",
            "Alignment", "Party", "Accounts", "Settings", "Servers", "Cloud", "Downloads", "Tracking", "Plugins", "Calendar" })
        foreach (var file in Directory.GetFiles(Path.Combine(desktop, folder), "*.xaml"))
        foreach (var attribute in XDocument.Load(file).Descendants().Attributes())
        {
            if (!attribute.Value.StartsWith("{loc:Label ", StringComparison.Ordinal)) continue;
            Assert.Contains(attribute.Name.LocalName, properties);
            var label = Regex.Match(attribute.Value, @"^\{loc:Label Key=(\w+)(?:, Shortcut=\w+)?\}$");
            Assert.True(label.Success && Enum.IsDefined(typeof(LabelKey), label.Groups[1].Value), $"{file} {attribute}");
        }
    }

    [Fact]
    public void SourceKeysMapUniquelyToTypedLabelsAndPluralForms()
    {
        var neutral = XDocument.Load(Path.Combine(ResourceFolder(), "Labels.resx")).Root!.Elements("data");
        var expected = Enum.GetNames<LabelKey>().Concat(Enum.GetNames<CountKey>()).ToHashSet();
        var mapping = new Dictionary<string, string>();
        foreach (var item in neutral)
        {
            var key = item.Attribute("name")!.Value.Split('_')[0];
            var source = item.Element("comment")!.Value;
            Assert.Equal(key, string.Concat(source.Split('_').Select(part => char.ToUpperInvariant(part[0]) + part[1..])));
            if (mapping.TryGetValue(key, out var previous)) Assert.Equal(previous, source);
            else mapping.Add(key, source);
        }
        Assert.Equal(expected.Order(), mapping.Keys.Order());
        foreach (var path in Directory.GetFiles(ResourceFolder(), "Labels*.resx"))
        {
            var entries = XDocument.Load(path).Root!.Elements("data").Select(item => item.Attribute("name")!.Value);
            var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in entries)
            {
                Assert.True(unique.Add(name), $"{path} duplicates {name}");
                Assert.Contains(name.Split('_')[0], expected);
            }
        }
    }

    [Theory]
    [InlineData(null, "en")]
    [InlineData("", "en")]
    [InlineData("en-US", "en")]
    [InlineData("es-419", "es")]
    [InlineData("ja-JP", "ja")]
    [InlineData("zh-TW", "zh-Hant")]
    [InlineData("zh-Hant-HK", "zh-Hant")]
    [InlineData("zh-Hans-TW", "zh")]
    [InlineData("zh_CN", "zh")]
    [InlineData("zh-MO", "zh-Hant")]
    [InlineData("pt-PT", "pt")]
    [InlineData("pt-br-u-nu-latn", "pt-BR")]
    [InlineData("pt-Latn-BR", "pt-BR")]
    [InlineData("iw-IL", "he")]
    [InlineData("no-NO", "nb")]
    [InlineData("in-ID", "id")]
    [InlineData("zz-XX", "en")]
    public void LanguageSelectionRespectsRegionAndScript(string? tag, string expected) =>
        Assert.Equal(expected, UiLocale.Resolve(tag));

    [Fact]
    public void LocalizedPlayerLabelsResolveRealRegionSpecificResources()
    {
        Assert.Equal("首頁", new UiStrings("zh-TW")[LabelKey.ComposeNavHome]);
        Assert.Equal("首页", new UiStrings("zh-CN")[LabelKey.ComposeNavHome]);
        Assert.Equal("章節（7）", new UiStrings("zh-Hant").Format(LabelKey.ComposePlayerPanelChapters, 7));
        Assert.Equal("T2 E8", new UiStrings("pt-BR").Format(LabelKey.ComposePlayerEpisodeCodeFull, 2, 8));
        Assert.Equal("S2 E8", new UiStrings("pt-PT").Format(LabelKey.ComposePlayerEpisodeCodeFull, 2, 8));
        Assert.Equal("Kapitel (7)", new UiStrings("de-DE").Format(LabelKey.ComposePlayerPanelChapters, 7));
        Assert.Equal("Chapters (7)", new UiStrings("unsupported").Format(LabelKey.ComposePlayerPanelChapters, 7));
        Assert.Equal("Who's watching?", new UiStrings("unknown")[LabelKey.ProfileWhoIsWatching]);
    }

    [Fact]
    public void CountsRespectLocalFormsThenUseTheFallbackLanguagesGrammar()
    {
        Assert.Equal("שתי כותרות", new UiStrings("he-IL").Count(CountKey.DownloadsTitles, 2));
        Assert.Equal("0 titre", new UiStrings("fr-FR").Count(CountKey.DownloadsTitles, 0));
        Assert.Equal("Premiera za 1 dzień", new UiStrings("pl").Count(CountKey.CwPremiereInDays, 1));
        Assert.Equal("Premiera za 3 dni", new UiStrings("pl").Count(CountKey.CwPremiereInDays, 3));
        Assert.Equal("few", UiLocale.Quantity("pl", 22));
        Assert.Equal("many", UiLocale.Quantity("pl", 12));
        Assert.Equal("1作品", new UiStrings("ja-JP").Count(CountKey.DownloadsTitles, 1));
        Assert.Equal("2作品", new UiStrings("ja-JP").Count(CountKey.DownloadsTitles, 2));
        Assert.Equal("22 tytuły", new UiStrings("pl-PL").Count(CountKey.DownloadsTitles, 22));
        Assert.Equal("Премьера через 11 дней", new UiStrings("ru-RU").Count(CountKey.CwPremiereInDays, 11));
        Assert.Equal("20 de titluri", new UiStrings("ro-RO").Count(CountKey.DownloadsTitles, 20));
        Assert.Equal("1 title", new UiStrings("fa-IR").Count(CountKey.DownloadsTitles, 1));
        Assert.Equal("2 titles", new UiStrings("fa-IR").Count(CountKey.DownloadsTitles, 2));
    }

    [Fact]
    public void FormattingRespectsReorderedArgumentsEscapedPercentAndLiteralMediaData()
    {
        var culture = CultureInfo.InvariantCulture;
        Assert.Equal("42% · a%2$d", UiStrings.Render("%2$d%% · %1$s", culture, "a%2$d", 42));
        Assert.Equal("1.2 · 4", UiStrings.Render("%s · %d", culture, 1.2, 4));
        Assert.Equal("75% · 3", UiStrings.Render("%1$d%% · %2$d", culture, 75, 3));
        Assert.Throws<FormatException>(() => UiStrings.Render("%3$s", culture, 1));
    }

    [Fact]
    public void DownloadAndCloudActionsKeepMediaNamesAndLocalizedWordOrder()
    {
        const string media = "Test %2$s";
        var turkish = new UiStrings("tr");
        var arabic = new UiStrings("ar");
        Assert.Equal($"{media} · {turkish[LabelKey.ActionPlay]}",
            turkish.Format(LabelKey.WindowsActionTarget, turkish[LabelKey.ActionPlay], media));
        Assert.Equal($"{arabic[LabelKey.ActionPlay]} · {media}",
            arabic.Format(LabelKey.WindowsActionTarget, arabic[LabelKey.ActionPlay], media));
    }

    [Fact]
    public void ThirtyResourceSetsAreDistinctAndEveryControlKeyRenders()
    {
        var locales = UiLocale.Supported;
        Assert.Equal(30, locales.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var manager = new ResourceManager("Nuvio.Application.Localization.Labels", typeof(UiStrings).Assembly);
        foreach (var locale in locales)
        {
            var culture = locale == "en" ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo(locale);
            var resources = manager.GetResourceSet(culture, createIfNotExists: true, tryParents: false);
            Assert.NotNull(resources);
            Assert.False(string.IsNullOrWhiteSpace(resources.GetString(nameof(LabelKey.ComposeNavHome))));
            foreach (var key in new[] { LabelKey.WindowsPeerConsent, LabelKey.WindowsActionTarget,
                LabelKey.WindowsCloudHashHint, LabelKey.WindowsRequiredField, LabelKey.WindowsHideSyncedHistory,
                LabelKey.UpdatesDismissForSession, LabelKey.WindowsInvalidDownloadLink, LabelKey.WindowsTrailerOpenFailed })
                Assert.False(string.IsNullOrWhiteSpace(resources.GetString(key.ToString())), $"{locale} {key}");
            var strings = new UiStrings(locale);
            foreach (var key in Enum.GetValues<LabelKey>())
            {
                var value = key switch
                {
                    LabelKey.WindowsPendingRemoval => strings.Format(key, 2),
                    LabelKey.LibraryRemoveFromListMessage or LabelKey.WindowsActionTarget => strings.Format(key, "Movie", "List"),
                    LabelKey.ProfileDeleteConfirmMessage or LabelKey.PartyMakeHostPrompt or LabelKey.SettingsTrackingDisconnectTitle or
                        LabelKey.WindowsPluginRemoval or LabelKey.WindowsDeleteOffline or LabelKey.WindowsShortcutHint => strings.Format(key, "Sample"),
                    LabelKey.ComposePlayerPanelChapters or LabelKey.ProfileLabelNumber
                        or LabelKey.EpisodesSeason or LabelKey.WindowsShortcutsDenied
                        or LabelKey.WindowsShortcutsFailed or LabelKey.WindowsShortcutsUpdated => strings.Format(key, 5),
                    LabelKey.ComposePlayerEpisodeCodeFull or LabelKey.ContinueWatchingUpNextEpisode => strings.Format(key, 2, 8),
                    LabelKey.ServersAddDescription or LabelKey.ServersSignInSubtitle or LabelKey.ServersRemoveConfirmMessage or
                    LabelKey.SettingsPlaybackTimeoutSeconds or LabelKey.PartyRemoveTitle or
                    LabelKey.ComposePlayerChapterRemaining or LabelKey.ComposePlayerVolumeLevel or LabelKey.ComposePlayerBrightnessLevel
                        or LabelKey.StreamsResumeFromTime or LabelKey.PinEnterFor or LabelKey.WindowsBothLayers
                        or LabelKey.WindowsDelay or LabelKey.WindowsSelected or LabelKey.WindowsVideoOutput
                        or LabelKey.WindowsOpenInPlayer => strings.Format(key, "5m"),
                    _ => strings[key]
                };
                Assert.False(string.IsNullOrWhiteSpace(value), $"{locale} {key}");
                if (key is LabelKey.PartyMakeHostPrompt or LabelKey.WindowsShortcutHint) Assert.Contains("Sample", value);
                Assert.DoesNotContain('%', value);
            }
            foreach (var key in Enum.GetValues<CountKey>())
            {
                Assert.False(string.IsNullOrWhiteSpace(resources.GetString($"{key}_other")), $"{locale} {key}");
                foreach (var count in new[] { 0, 1, 2, 5, 11, 22, 100, 1_000_000 })
                {
                    var form = UiLocale.Quantity(locale, count);
                    Assert.False(string.IsNullOrWhiteSpace(resources.GetString($"{key}_{form}")), $"{locale} {key} {form}");
                    Assert.DoesNotContain('%', strings.Count(key, count));
                }
            }
        }
    }
}
