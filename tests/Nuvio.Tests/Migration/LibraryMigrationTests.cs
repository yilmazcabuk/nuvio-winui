using System.Text;
using System.Text.Json.Nodes;
using Nuvio.Application.Library;
using Nuvio.Application.Migration;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Migration;
using Nuvio.Infrastructure.Library;
using Nuvio.Infrastructure.Migration;
using Nuvio.Windows.Accounts;
using Nuvio.Windows.Migration;

namespace Nuvio.Tests.Migration;

public sealed class LibraryMigrationTests : IDisposable
{
    private const string Library = "nuvio_library.properties";
    private const string OtherSlot = @"library_1=enc\:dpapi\:v1\:OTHER-SLOT";
    private const string Sibling = @"aliases_2=[""one"",""two\:two"",""\u00E9""]";
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nuvio-saved-migration-");
    private readonly MigrationWorkspace files = new(DpapiProtector.Protect, DpapiProtector.Unprotect, WindowsCopyGuard.VerifyInput);
    private readonly KotlinDataProtection protection = new();
    private ProfileMigration Tool => new(files, new KotlinProfileCodec(protection));
    private string Source => root.CreateSubdirectory("source").FullName;
    private string Work => Path.Combine(root.FullName, "guest");
    private string Output => Path.Combine(root.FullName, "output");
    private static ProtectedLibraryStore Store(string workspace) =>
        new(Path.Combine(workspace, "profile"), DpapiProtector.Protect, DpapiProtector.Unprotect);
    private SavedLibraryService Saved => new(Store(Work), 2, TimeProvider.System);

    private async Task ImportAsync(string json, bool encrypted = false)
    {
        var value = encrypted ? @"enc\:dpapi\:v1\:" + Convert.ToBase64String(protection.Protect(Encoding.UTF8.GetBytes(json)))
            : JsonNode.Parse(json)!.ToJsonString();
        await File.WriteAllTextAsync(Path.Combine(Source, Library),
            $"{OtherSlot}\r\nlibrary_2={{\"items\":[]}}\r\nlibrary_2={value}\r\n{Sibling}\r\n");
        await Tool.ImportAsync(Source, 2, Work);
    }

    private async Task VerifyRollbackAsync()
    {
        var recovery = Path.Combine(root.FullName, "original");
        await Tool.RollbackAsync(Work, recovery);
        Assert.Equal(Directory.GetFiles(Source).Length, Directory.GetFiles(recovery).Length);
        foreach (var path in Directory.GetFiles(Source))
            Assert.Equal(await File.ReadAllBytesAsync(path),
                await File.ReadAllBytesAsync(Path.Combine(recovery, Path.GetFileName(path))));
    }

    private async Task VerifyRefusalAsync()
    {
        var error = await Assert.ThrowsAsync<MigrationException>(() => Tool.ExportAsync(Work, Output));
        Assert.DoesNotContain("private", error.Message);
        Assert.False(Directory.Exists(Output));
        await VerifyRollbackAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReturningMembershipChangesPreservesOtherTitlesListsQueuesCursorsAndSlots(bool encrypted)
    {
        const string original = """
            {"version":4,"items":[
             {"id":"id:a","type":"movie","name":"Keep","savedAtEpochMs":123,"poster":"https://private.invalid/poster",
              "listKeys":["custom","favorites"],"listRanks":{"custom":2},"trackingProviderId":"other","future":{"a":1}},
             {"id":"remove","type":"series","name":"Remove","savedAtEpochMs":121,"posterShape":"Square","genres":["Drama"],
              "traktRank":null,"trackingSourceUrl":null,"listKeys":[],"listRanks":{}}],
             "pendingUpsertKeys":[{"content_id":"id:a","content_type":"movie","future":11}],
             "pendingDeleteKeys":[{"content_id":"retired","content_type":"series"}],
             "deltaCursorEventId":901,"deltaInitialized":true,"future":{"keys":["a","b"]}}
            """;
        await ImportAsync(original, encrypted);
        await Saved.RemoveAsync("remove");
        var added = new LibraryTitle("id:A", "series", "New show")
        {
            Description = "Description", ReleaseInfo = "2030", PosterShape = "LANDSCAPE",
            Genres = ["Drama", "Comedy"], ImdbRating = 8.75f, AddedAt = 600,
            Poster = "https://private.invalid/poster2", Background = "https://private.invalid/banner",
            AddonBaseUrl = "https://private.invalid/provider", Runtime = "83 min"
        };
        await Saved.AddAsync(added);
        Assert.Equal(2, (await Tool.ExportAsync(Work, Output)).Titles);
        var lines = await File.ReadAllLinesAsync(Path.Combine(Output, Library));
        Assert.Equal(4, lines.Length);
        Assert.Equal(OtherSlot, lines[0]);
        Assert.Equal("library_2={\"items\":[]}", lines[1]);
        Assert.Equal(Sibling, lines[3]);
        var value = lines[2]["library_2=".Length..].Replace(@"\:", ":").Replace(@"\=", "=");
        if (encrypted)
        {
            const string prefix = "enc:dpapi:v1:";
            Assert.StartsWith(prefix, value);
            value = Encoding.UTF8.GetString(protection.Unprotect(Convert.FromBase64String(value[prefix.Length..])));
        }
        var expected = JsonNode.Parse(original)!;
        var items = expected["items"]!.AsArray();
        items.RemoveAt(1);
        items.Insert(0, JsonNode.Parse("""
            {"id":"id:A","type":"series","name":"New show","savedAtEpochMs":600,"description":"Description",
             "releaseInfo":"2030","posterShape":"Landscape","genres":["Drama","Comedy"],"imdbRating":"8.75"}
            """));
        Assert.True(JsonNode.DeepEquals(expected, JsonNode.Parse(value)));

        var check = Path.Combine(root.FullName, "reimported");
        await Tool.ImportAsync(Output, 2, check);
        var state = await Store(check).ReadAsync(2, default);
        Assert.Empty(state.Pending);
        Assert.Null(state.Cursor);
        Assert.Equal(0, state.Revision);
        Assert.Equal(2, state.Items.Count);
        Assert.DoesNotContain("remove", state.Items.Keys);
        var returned = state.Items[added.ContentId];
        Assert.Equal(added.Name, returned.Name);
        Assert.Equal(added.AddedAt, returned.AddedAt);
        Assert.Equal(added.Genres, returned.Genres);
        Assert.Null(returned.Poster);
        Assert.Null(returned.AddonBaseUrl);
        Assert.Null(returned.Runtime);
        await VerifyRollbackAsync();
    }

    [Fact]
    public async Task SavingFirstTitleCreatesOnlyItsSlotWithDeterministicEscapesAndTime()
    {
        const string display = "nuvio_library_display_settings.properties";
        await File.WriteAllTextAsync(Path.Combine(Source, display), "library_display_settings_payload_2={}");
        await Tool.ImportAsync(Source, 2, Work);
        var movie = new LibraryTitle("film:=42", "movie", "Café 🌍: #2! = \\") { Description = "A\nB\tC" };
        await Saved.AddAsync(movie);
        var saved = Assert.Single(await Saved.ListAsync());
        var result = await Tool.ExportAsync(Work, Output);
        Assert.Equal(2, result.Stores);
        var check = Path.Combine(root.FullName, "reimported");
        await Tool.ImportAsync(Output, 2, check);
        var returned = Assert.Single((await files.ReadGuestAsync(check, 2, default)).Titles);
        Assert.Equal(saved, returned);
        var again = Path.Combine(root.FullName, "again");
        await Tool.ExportAsync(Work, again);
        Assert.Equal(await File.ReadAllBytesAsync(Path.Combine(Output, Library)),
            await File.ReadAllBytesAsync(Path.Combine(again, Library)));
        Assert.Equal(await File.ReadAllBytesAsync(Path.Combine(Source, display)),
            await File.ReadAllBytesAsync(Path.Combine(Output, display)));
        await VerifyRollbackAsync();
    }

    [Theory]
    [InlineData("""{"items":[],"pendingDeleteKeys":[{"content_id":"old","content_type":"movie"}]}""")]
    [InlineData("""{"items":[],"pendingUpsertKeys":[{"content_id":" old ","content_type":"Series"}]}""")]
    [InlineData("""{"items":[{"id":"old","type":"movie","name":"Hidden","savedAtEpochMs":12}],"pendingDeleteKeys":[{"content_id":"old","content_type":"Movie"}]}""")]
    [InlineData("""{"items":[{"id":" old ","type":"movie","name":"Alias","savedAtEpochMs":100}]}""")]
    public async Task AddingCannotTakeOverATombstoneOrAmbiguousKey(string payload)
    {
        await ImportAsync(payload);
        await Saved.AddAsync(new LibraryTitle("old", "movie", "New"));
        await VerifyRefusalAsync();
    }

    [Fact]
    public async Task PendingDeleteHidesTheExactTitleUnlessItsPendingUpsertWins()
    {
        await ImportAsync("""
            {"items":[{"id":"a:b","type":"movie","name":"Hidden","savedAtEpochMs":100,"listKeys":["private"]},
                      {"id":"A:b","type":"movie","name":"Keep","savedAtEpochMs":80},
                      {"id":"both","type":"series","name":"Upsert wins","savedAtEpochMs":70},
                      {"id":"same","type":"movie","name":"Other type","savedAtEpochMs":60}],
             "pendingDeleteKeys":[{"content_id":" a:b ","content_type":" Movie "},
                                  {"content_id":"both","content_type":"Series"},{"content_id":"same","content_type":"series"}],
             "pendingUpsertKeys":[{"content_id":"both","content_type":"series"}]}
            """);
        Assert.Equal(["A:b", "both", "same"], (await Saved.ListAsync()).Select(title => title.ContentId));
        await Saved.AddAsync(new LibraryTitle("unrelated", "series", "Added") { AddedAt = 120 });
        Assert.Equal(4, (await Tool.ExportAsync(Work, Output)).Titles);
        var raw = await File.ReadAllTextAsync(Path.Combine(Output, Library));
        Assert.Contains("Hidden", raw);
        Assert.Contains("private", raw);
        var check = Path.Combine(root.FullName, "check");
        await Tool.ImportAsync(Output, 2, check);
        var state = await Store(check).ReadAsync(2, default);
        Assert.DoesNotContain("a:b", state.Items.Keys);
        Assert.Contains("both", state.Items.Keys);
        Assert.Empty(state.Pending);
        await VerifyRollbackAsync();
    }

    [Theory]
    [InlineData("""{"items":[],"pendingDeleteKeys":[{"content_id":"other"}]}""")]
    [InlineData("""{"items":[],"pendingUpsertKeys":[{"content_type":"movie","content_id":" "}]}""")]
    public async Task AmbiguousPendingKeysCannotLeakADeletedTitleIntoTheGuest(string payload)
    {
        await Assert.ThrowsAsync<MigrationException>(() => ImportAsync(payload));
        Assert.False(Directory.Exists(Work));
    }

    [Theory]
    [InlineData("\"future\":null")]
    [InlineData("\"listKeys\":[\"private\"]")]
    [InlineData("\"listRanks\":{\"private\":1}")]
    [InlineData("\"trackingSourceUrl\":\"https://private.invalid/tracker\"")]
    [InlineData("\"poster\":\"https://private.invalid/cover\"")]
    public async Task RemovingNeverDropsUnknownMetadataListsOrProviderFields(string extra)
    {
        await ImportAsync($$"""
            {"items":[{"id":"old","type":"movie","name":"Feature","savedAtEpochMs":123,{{extra}}}]}
            """);
        await Saved.RemoveAsync("old");
        await VerifyRefusalAsync();
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("replaced")]
    [InlineData("timestamp")]
    [InlineData("queue")]
    public async Task PendingOrReplacedIdentitiesNeverOverwriteTheOriginal(string change)
    {
        await ImportAsync("""
            {"items":[{"id":"old","type":"movie","name":"Film","savedAtEpochMs":123}],
             "pendingUpsertKeys":[{"content_id":"old","content_type":"movie"}]}
            """);
        var old = Assert.Single(await Saved.ListAsync());
        await Saved.RemoveAsync("old");
        if (change == "replaced") await Saved.AddAsync(old with { ContentType = "series" });
        if (change == "timestamp") await Saved.AddAsync(old with { AddedAt = 124 });
        if (change == "queue") await Store(Work).EditAsync(2, state => state.Edit("new", null, true), default);
        await VerifyRefusalAsync();
    }

    [Theory]
    [InlineData("shape")]
    [InlineData("url")]
    [InlineData("protected")]
    [InlineData("rating")]
    [InlineData("timestamp")]
    public async Task InvalidNewDisplayValuesAreRejectedBeforePublication(string failure)
    {
        await ImportAsync("""{"items":[]}""");
        await Saved.AddAsync(new LibraryTitle("new", "movie", "Feature")
        {
            Description = failure == "url" ? "https://private.invalid/token" : null,
            AddedAt = failure == "timestamp" ? long.MaxValue : 1,
            Genres = failure == "protected" ? ["enc:dpapi:v1:private"] : [],
            ImdbRating = failure == "rating" ? 10.5f : null,
            PosterShape = failure == "shape" ? "unsupported" : "Poster"
        });
        await VerifyRefusalAsync();
    }

    public void Dispose() => root.Delete(recursive: true);
}
