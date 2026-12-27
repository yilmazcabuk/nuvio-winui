using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Nuvio.Application.Migration;
using Nuvio.Application.Playback;
using Nuvio.Application.Settings;
using Nuvio.Domain.Migration;
using Nuvio.Domain.Settings;
using Nuvio.Infrastructure.Migration;
using Nuvio.Infrastructure.Playback;
using Nuvio.Infrastructure.Settings;
using Nuvio.Windows.Accounts;
using Nuvio.Windows.Migration;

namespace Nuvio.Tests.Migration;

public sealed class ProtectedCopyTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nuvio-copy-protected-");
    private readonly MigrationWorkspace files = new(DpapiProtector.Protect, DpapiProtector.Unprotect);
    private ProfileMigration Tool => new(files, new KotlinProfileCodec(new KotlinDataProtection()));
    private string Source => root.CreateSubdirectory("input").FullName;
    private string Work => Path.Combine(root.FullName, "work");
    private string Output => Path.Combine(root.FullName, "output");
    private string Guest => Path.Combine(Work, "profile");
    private const string Display = "nuvio_library_display_settings.properties";
    private const string Progress = "nuvio_watch_progress.properties";
    private const string Library = "nuvio_library.properties";
    private const string Prefix = @"enc\:dpapi\:v1\:";

    private static string Protected(string value) =>
        Prefix + Convert.ToBase64String(LegacyDpapi(Encoding.UTF8.GetBytes(value), true)).Replace("=", @"\=");

    private static JsonDocument ReadProtected(string line, string key)
    {
        var header = key + "=" + Prefix;
        Assert.StartsWith(header, line);
        var bytes = Convert.FromBase64String(line[header.Length..].Replace(@"\=", "="));
        return JsonDocument.Parse(LegacyDpapi(bytes, false));
    }

    [Fact]
    public async Task EditedProtectedValuesRemainCompatibleWithEntropyFreeCurrentUserDpapi()
    {
        var unrelated = "account_session=" + Protected("SYNTHETIC-ONLY");
        await File.WriteAllLinesAsync(Path.Combine(Source, Display),
        [
            "library_display_settings_payload_2=" + Protected("""{"sort_option":"TITLE_ASC","unknown":"keep"}"""),
            unrelated
        ]);
        await File.WriteAllTextAsync(Path.Combine(Source, Library), "library_2=" + Protected("""
            {"items":[{"id":"film","type":"movie","name":"Café 🌍","savedAtEpochMs":100}]}
            """));
        await File.WriteAllTextAsync(Path.Combine(Source, Progress), "watch_progress_2=" + Protected("""
            {"entries":[{"parentMetaType":"movie","contentType":"movie","parentMetaId":"film","videoId":"film",
            "title":"Café 🌍","lastPositionMs":35000,"durationMs":180000,"lastUpdatedEpochMs":99,
            "streamUrl":"https://fixture.invalid/private"}],"deltaCursorEventId":42}
            """));
        Assert.Equal(new MigrationSummary(2, 3, 1, 1, "TITLE_ASC"), await Tool.ImportAsync(Source, 2, Work));
        var untouched = Path.Combine(root.FullName, "untouched");
        await Tool.ExportAsync(Work, untouched);
        var profile = await files.ReadGuestAsync(Work, 2, default);
        Assert.Equal("Café 🌍", Assert.Single(profile.Titles).Name);
        var playback = new PlaybackProgressService(new JsonPlaybackProgressStore(Guest), TimeProvider.System);
        await playback.RecordAsync(Assert.Single(profile.Progress).Session, 61_000, 180_000);
        var settings = new ProfileSettingsService(new JsonProfileSettingsStore(Guest));
        await settings.LoadAsync();
        await settings.SaveAsync(settings.Current with { Sort = LibrarySort.TitleDescending });
        Assert.Equal("TITLE_DESC", (await Tool.ExportAsync(Work, Output)).Sort);
        var display = await File.ReadAllLinesAsync(Path.Combine(Output, Display));
        Assert.Equal(unrelated, display[1]);
        using var sort = ReadProtected(display[0], "library_display_settings_payload_2");
        Assert.Equal("TITLE_DESC", sort.RootElement.GetProperty("sort_option").GetString());
        Assert.Equal("keep", sort.RootElement.GetProperty("unknown").GetString());
        using var playbackJson = ReadProtected(await File.ReadAllTextAsync(Path.Combine(Output, Progress)), "watch_progress_2");
        Assert.Equal(61_000, playbackJson.RootElement.GetProperty("entries")[0].GetProperty("lastPositionMs").GetInt64());
        Assert.Equal(42, playbackJson.RootElement.GetProperty("deltaCursorEventId").GetInt32());
        Assert.Equal(await File.ReadAllBytesAsync(Path.Combine(Source, Library)), await File.ReadAllBytesAsync(Path.Combine(Output, Library)));
        var restored = Path.Combine(root.FullName, "rollback");
        await Tool.RollbackAsync(Work, restored);
        foreach (var name in new[] { Display, Library, Progress })
        {
            var original = await File.ReadAllBytesAsync(Path.Combine(Source, name));
            foreach (var dir in new[] { untouched, restored })
                Assert.Equal(original, await File.ReadAllBytesAsync(Path.Combine(dir, name)));
        }
        foreach (var directory in new[] { Output, Work })
        foreach (var path in Directory.GetFiles(directory, "*", SearchOption.AllDirectories))
        {
            var text = await File.ReadAllTextAsync(path);
            Assert.DoesNotContain("fixture.invalid", text);
            Assert.DoesNotContain("SYNTHETIC-ONLY", text);
        }
    }

    [Fact]
    public async Task ProtectionFailureCannotDowngradeAnExportToPlaintext()
    {
        await File.WriteAllTextAsync(Path.Combine(Source, Display), "library_display_settings_payload_2=" +
            Protected("""{"sort_option":"ADDED_ASC"}"""));
        await Tool.ImportAsync(Source, 2, Work);
        var settings = new ProfileSettingsService(new JsonProfileSettingsStore(Guest));
        await settings.SaveAsync(new(Sort: LibrarySort.TitleAscending));
        var broken = new ProfileMigration(files, new KotlinProfileCodec(new BrokenWriter()));
        var error = await Assert.ThrowsAsync<MigrationException>(() => broken.ExportAsync(Work, Output));
        Assert.DoesNotContain("synthetic", error.ToString());
        Assert.False(Directory.Exists(Output));
    }

    [Fact]
    public async Task WrongPurposeUnsupportedVersionsOrUnrelatedObjectsFailClosed()
    {
        var bad = new[]
        {
            Prefix + Convert.ToBase64String(DpapiProtector.Protect("""{"items":[]}"""u8.ToArray())),
            Prefix + "AQID", Prefix + "bad-encoding",
            Protected("""{"items":[]}""").Replace("v1", "v2"),
            Protected("""{"unrelated":"synthetic"}""")
        };
        foreach (var data in bad)
        {
            await File.WriteAllTextAsync(Path.Combine(Source, Library), "library_2=" + data);
            var error = await Assert.ThrowsAsync<MigrationException>(() => Tool.ImportAsync(Source, 2, Work));
            Assert.DoesNotContain("synthetic", error.ToString());
            Assert.False(Directory.Exists(Work));
        }
    }

    private sealed class BrokenWriter : IKotlinValueProtection
    {
        public byte[] Protect(byte[] plain) => throw new CryptographicException("synthetic");
        public byte[] Unprotect(byte[] encrypted) => LegacyDpapi(encrypted, false);
    }

    // Independent Windows calls with null optional entropy, like the Kotlin client's JNA overloads.
    [StructLayout(LayoutKind.Sequential)]
    private struct Blob { public int Length; public nint Data; }

    [DllImport("crypt32.dll", ExactSpelling = true)]
    private static extern bool CryptProtectData(ref Blob input, nint description, nint entropy, nint reserved,
        nint prompt, uint flags, out Blob output);

    [DllImport("crypt32.dll", ExactSpelling = true)]
    private static extern bool CryptUnprotectData(ref Blob input, nint description, nint entropy, nint reserved,
        nint prompt, uint flags, out Blob output);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nint LocalFree(nint pointer);

    private static byte[] LegacyDpapi(byte[] bytes, bool protect)
    {
        var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        var output = new Blob();
        try
        {
            var input = new Blob { Length = bytes.Length, Data = handle.AddrOfPinnedObject() };
            Assert.True(protect
                ? CryptProtectData(ref input, 0, 0, 0, 0, 1, out output)
                : CryptUnprotectData(ref input, 0, 0, 0, 0, 1, out output));
            var result = new byte[output.Length];
            Marshal.Copy(output.Data, result, 0, result.Length);
            return result;
        }
        finally
        {
            handle.Free();
            if (output.Data != 0) LocalFree(output.Data);
        }
    }

    public void Dispose() => root.Delete(recursive: true);
}
