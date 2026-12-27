using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Nuvio.Application.Migration;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Migration;
using Nuvio.Domain.Playback;

namespace Nuvio.Infrastructure.Migration;

public sealed partial class KotlinProfileCodec
{
    private static (string Type, string Id) LibraryKey(string type, string id) =>
        string.IsNullOrWhiteSpace(type) || string.IsNullOrWhiteSpace(id)
            ? throw InvalidPayload()
            : (type.Trim().ToLowerInvariant(), id.Trim());

    private static IEnumerable<(string Type, string Id)> PendingKeys(JsonObject? payload, string key) =>
        Rows(payload, key).Select(row => LibraryKey(Required<string>(row, "content_type"),
            Required<string>(row, "content_id")));

    private static LibraryTitle[] ReadTitles(JsonObject? payload)
    {
        // LibraryLocalState.completeProfileLoad hides pending deletes, except when the same
        // item has a pending upsert. Neither the hidden title nor its queue enters the guest.
        var deleted = PendingKeys(payload, "pendingDeleteKeys").ToHashSet();
        foreach (var key in PendingKeys(payload, "pendingUpsertKeys")) deleted.Remove(key);
        return Rows(payload, "items").Where(row => !deleted.Contains(
            LibraryKey(Required<string>(row, "type"), Required<string>(row, "id")))).Select(ReadTitle).ToArray();
    }

    private void PatchLibrary(Dictionary<string, byte[]> files, LegacyCopy original,
        IReadOnlyList<LibraryTitle> before, IReadOnlyList<LibraryTitle> current)
    {
        var saved = before.ToDictionary(title => title.ContentId, StringComparer.Ordinal);
        var desired = current.ToDictionary(title => title.ContentId, StringComparer.Ordinal);
        var added = current.Where(title => !saved.ContainsKey(title.ContentId)).ToArray();
        if (added.Length == 0 && current.Count == before.Count) return;

        // Kotlin keys trim the ID. WinUI allows one saved title per ID, regardless of type.
        // Refuse to let an alias or a replacement type take over another row or pending key.
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in saved.Keys.Concat(added.Select(title => title.ContentId)))
            if (!ids.Add(id.Trim())) throw UnsafeLibraryEdit();
        if (added.Length != 0 && !IsProtected(original, Library) &&
            (IsProtected(original, Watched) || IsProtected(original, Progress))) throw UnsafeLibraryEdit();

        var payload = Payload(original, Library) ?? new JsonObject { ["items"] = new JsonArray() };
        var items = payload["items"]?.AsArray() ?? throw InvalidPayload();
        var pending = PendingKeys(payload, "pendingUpsertKeys").Concat(PendingKeys(payload, "pendingDeleteKeys"))
            .Select(key => key.Id).ToHashSet(StringComparer.Ordinal);

        var result = new List<JsonObject>(current.Count);
        foreach (var row in Rows(payload, "items"))
        {
            var id = Required<string>(row, "id");
            if (!saved.ContainsKey(id) || desired.ContainsKey(id)) result.Add(row);
            else if (!HistoryIdentity.SafeToken(id) || pending.Contains(id) || !CanRemoveTitle(row))
                throw UnsafeLibraryEdit();
        }
        foreach (var title in added.OrderBy(title => title.ContentId, StringComparer.Ordinal))
        {
            if (pending.Contains(title.ContentId)) throw UnsafeLibraryEdit();
            result.Add(EncodeTitle(title));
        }

        // Match LibraryStoragePayloadCodec's stable newest-first order. Keep retained objects,
        // including provider metadata, list membership, opaque extensions and original timestamps.
        items.Clear();
        foreach (var row in result.OrderByDescending(row => Required<long>(row, "savedAtEpochMs")))
            items.Add(row);
        files[Library] = Patch(files.GetValueOrDefault(Library) ?? [], Key(Library, original.Slot), payload);
    }

    private static JsonObject EncodeTitle(LibraryTitle title)
    {
        static bool PrivateText(string? value) => value != null &&
            (value.Contains("://", StringComparison.Ordinal) || value.Contains("enc:dpapi:", StringComparison.OrdinalIgnoreCase));

        if (title.AddedAt <= 0 || title.AddedAt > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds() ||
            !HistoryIdentity.SafeToken(title.ContentId) || title.CatalogType() == null ||
            title.ContentType != title.ContentType.Trim() || PrivateText(title.Description) ||
            PrivateText(title.ReleaseInfo) || title.Genres.Any(PrivateText) ||
            title.ImdbRating is { } score && !(score is >= 0 and <= 10)) throw UnsafeLibraryEdit();

        // Only the portable display fields. Never serialize the guest's whole catalog response.
        return new JsonObject
        {
            ["id"] = title.ContentId, ["type"] = title.ContentType, ["name"] = title.Name,
            ["description"] = title.Description, ["releaseInfo"] = title.ReleaseInfo,
            ["genres"] = JsonSerializer.SerializeToNode(title.Genres),
            ["imdbRating"] = title.ImdbRating?.ToString("R", CultureInfo.InvariantCulture),
            ["posterShape"] = title.PosterShape.ToUpperInvariant() switch
            {
                "POSTER" => "Poster", "LANDSCAPE" => "Landscape", "SQUARE" => "Square",
                _ => throw UnsafeLibraryEdit()
            },
            ["savedAtEpochMs"] = title.AddedAt
        };
    }

    // Kotlin encodes defaults on every item. A nonempty set, tracker reference, provider URL
    // or unknown field cannot be recovered from a guest title after deletion.
    private static bool CanRemoveTitle(JsonObject row) => row.All(pair => pair.Key switch
    {
        "id" or "type" or "name" or "description" or "releaseInfo" or "genres" or "imdbRating" or
        "posterShape" or "savedAtEpochMs" => true,
        "listKeys" => pair.Value is JsonArray { Count: 0 },
        "listRanks" => pair.Value is JsonObject { Count: 0 },
        "poster" or "banner" or "logo" or "addonBaseUrl" or "traktRank" or "imdbId" or "tmdbId" or
        "traktId" or "mediaCategory" or "rawPosterUrl" or "landscapePoster" or "trackingProviderId" or
        "trackingProviderItemId" or "trackingSourceUrl" => pair.Value == null,
        _ => false
    });

    private static MigrationException UnsafeLibraryEdit() =>
        new("A saved title conflicts with metadata, a pending change or an unsupported value. Keep the original copy.");
}
