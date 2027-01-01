using System.Text.Json;
using Nuvio.Application.Settings;
using Nuvio.Domain.Settings;
using Nuvio.Infrastructure.Settings;

namespace Nuvio.Tests.Settings;

public sealed class SettingsTransferTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nuvio-transfer-");
    private readonly ProfileSettings custom = new(false, 30, false, true, LibrarySort.TitleDescending, LibraryFilter.Watched,
        ProfileTheme.Amber, true, true, "pt-BR", "zh-CN", ContinueWatchingStyle.Poster,
        ContinueWatchingOrder.SplitUpcoming, ContinueWatchingAction.DetailsForUpcoming, false, false, false,
        BlurNextUp: true, ShowPremieres: false, ResumePromptOnLaunch: false,
        SecondaryAudioLanguage: "en", SecondarySubtitleLanguage: "zh-TW", UseForcedSubtitles: false,
        DesktopNavigation: DesktopNavigationLayout.Sidebar, HomeLayout: HomeLayout.Compact, DetailsLayout: DetailsLayout.Cinematic)
    {
        Ambient = new(Enabled: false, Intensity: 38, Motion: false, Player: false, Home: false,
            Details: false, Streams: false, Browse: false, Other: false)
    };
    private string Transfer => Path.Combine(root.FullName, "preferences.json");
    private string Active => Path.Combine(root.FullName, "settings.json");
    private ProfileSettingsService Open() => new(new JsonProfileSettingsStore(root.FullName));

    [Fact]
    public async Task ExportIncludesOnlyAllowedSettingsAndPreviewNeverCommits()
    {
        await File.WriteAllTextAsync(Active, """
            {"Version":1,"Future":{"flag":true},"Settings":{"ProviderToken":"secret","Theme":"night"}}
            """);
        var settings = Open();
        await settings.LoadAsync();
        await settings.ExportAsync(Transfer, custom);
        var text = await File.ReadAllTextAsync(Transfer);
        Assert.DoesNotContain("secret", text);
        using var json = JsonDocument.Parse(text);
        Assert.Equal("nuvio-winui.preferences", json.RootElement.GetProperty("Format").GetString());
        Assert.Equal(1, json.RootElement.GetProperty("Version").GetInt32());
        var fields = json.RootElement.GetProperty("Settings");
        Assert.Equal(27, fields.EnumerateObject().Count());
        Assert.Equal(9, fields.GetProperty("Ambient").EnumerateObject().Count());
        var before = await File.ReadAllTextAsync(Active);
        var draft = await settings.PreviewImportAsync(Transfer, settings.Current);
        Assert.Equal(custom, draft);
        Assert.Equal(new ProfileSettings(), settings.Current);
        Assert.Equal(before, await File.ReadAllTextAsync(Active));

        await settings.SaveAsync(draft);
        var restarted = Open();
        await restarted.LoadAsync();
        Assert.Equal(custom, restarted.Current);
        var saved = await File.ReadAllTextAsync(Active);
        Assert.Contains("night", saved);
        Assert.Contains("Future", saved);
    }

    [Fact]
    public async Task PartialImportsKeepUnspecifiedChoicesAndDiscardUnknownExternalFields()
    {
        await File.WriteAllTextAsync(Transfer, """
            {"Format":"nuvio-winui.preferences","Version":1,"Settings":{"StartFullscreen":false,"Token":"unused"}}
            """);
        var settings = Open();
        var candidate = await settings.PreviewImportAsync(Transfer, custom);
        Assert.Equal(custom with { StartFullscreen = false }, candidate);
        await settings.SaveAsync(candidate);
        Assert.DoesNotContain("unused", await File.ReadAllTextAsync(Active));
    }

    [Fact]
    public async Task PartialAmbientImportsLeaveOtherChoicesAndLocalExtensionsInPlace()
    {
        await File.WriteAllTextAsync(Active, """{"Version":1,"Settings":{"Ambient":{"LocalExtension":"private"}}}""");
        await File.WriteAllTextAsync(Transfer, """
            {"Format":"nuvio-winui.preferences","Version":1,"Settings":{"Ambient":{"Intensity":0,"Home":true,"Token":"unused"}}}
            """);
        var service = Open();
        await service.LoadAsync();
        var draft = await service.PreviewImportAsync(Transfer, custom);
        Assert.Equal(custom with { Ambient = custom.Ambient with { Intensity = 0, Home = true } }, draft);
        await service.SaveAsync(draft);
        var saved = await File.ReadAllTextAsync(Active);
        Assert.Contains("private", saved);
        Assert.DoesNotContain("unused", saved);
        await service.ExportAsync(Transfer, draft);
        Assert.DoesNotContain("private", await File.ReadAllTextAsync(Transfer));
    }

    [Theory]
    [InlineData("""{"Version":1,"Settings":{"RotationSeconds":5}}""")]
    [InlineData("""{"Format":"other","Version":1,"Settings":{"RotationSeconds":5}}""")]
    [InlineData("""{"Format":"nuvio-winui.preferences","Version":2,"Settings":{"RotationSeconds":5}}""")]
    [InlineData("""{"Format":"nuvio-winui.preferences","Version":1,"Settings":{"Token":"unsupported"}}""")]
    [InlineData("""{"Format":"nuvio-winui.preferences","Version":1,"Settings":{"RotationSeconds":0}}""")]
    [InlineData("""{"Format":"nuvio-winui.preferences","Version":1,"Settings":{"Filter":"unexpected"}}""")]
    [InlineData("""{"Format":"nuvio-winui.preferences","Version":1,"Settings":{"ColorTheme":"unsupported"}}""")]
    [InlineData("""{"Format":"nuvio-winui.preferences","Version":1,"Settings":{"DesktopNavigation":"unsupported"}}""")]
    [InlineData("""{"Format":"nuvio-winui.preferences","Version":1,"Settings":{"HomeLayout":1}}""")]
    [InlineData("""{"Format":"nuvio-winui.preferences","Version":1,"Settings":{"DetailsLayout":"Balanced"}}""")]
    [InlineData("""{"Format":"nuvio-winui.preferences","Version":1,"Settings":{"Ambient":{"Intensity":-1}}}""")]
    [InlineData("""{"Format":"nuvio-winui.preferences","Version":1,"Settings":{"Ambient":{"Future":true}}}""")]
    [InlineData("""{"Format":"nuvio-winui.preferences","Version":1,"Settings":{"PreferredSubtitleLanguage":"auto"}}""")]
    [InlineData("""{"Format":"nuvio-winui.preferences","Version":1,"Settings":{"PreferredAudioLanguage":null}}""")]
    [InlineData("""{"Format":"nuvio-winui.preferences","Version":1,"Settings":{"SecondaryAudioLanguage":"device"}}""")]
    [InlineData("""{"Format":"nuvio-winui.preferences","Version":1,"Settings":{"SecondarySubtitleLanguage":"en,fr"}}""")]
    [InlineData("""{"Format":"nuvio-winui.preferences","Version":1,"Settings":{"Filter":null}}""")]
    [InlineData("""{"Format":"nuvio-winui.preferences","Version":1,"Settings":{"Filter":"All","Filter":"Watched"}}""")]
    [InlineData("""{"Format":"nuvio-winui.preferences","Version":1,"Settings":null}""")]
    public async Task IncompatibleFilesAreRejectedWithoutChangingTheActiveProfile(string text)
    {
        await File.WriteAllTextAsync(Transfer, text);
        var settings = Open();
        await settings.SaveAsync(custom);
        await Assert.ThrowsAsync<InvalidDataException>(() => settings.PreviewImportAsync(Transfer, new()));
        Assert.Equal(custom, settings.Current);
        await settings.LoadAsync();
        Assert.Equal(custom, settings.Current);
    }

    [Fact]
    public async Task InterruptedExportsLeaveTheDestinationIntact()
    {
        var settings = Open();
        await File.WriteAllTextAsync(Transfer, new string('x', 18 * 1024));
        await Assert.ThrowsAsync<InvalidDataException>(() => settings.PreviewImportAsync(Transfer, new()));
        await Assert.ThrowsAsync<InvalidDataException>(() => settings.ExportAsync(Active, custom));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            settings.ExportAsync(Transfer, custom, new CancellationToken(true)));
        Assert.Equal(18 * 1024, new FileInfo(Transfer).Length);
        Assert.Single(root.GetFiles());
    }

    public void Dispose() => root.Delete(true);
}
