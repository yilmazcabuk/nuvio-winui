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
        var pending = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in Rows(payload, "pendingUpsertKeys").Concat(Rows(payload, "pendingDeleteKeys")))
        {
            var id = Required<string>(row, "content_id").Trim();
            if (id.Length == 0 || string.IsNullOrWhiteSpace(Required<string>(row, "content_type")))
                throw InvalidPayload();
            pending.Add(id);
        }

        var result = new List<JsonObject>(current.Count);
        foreach (var row in Rows(payload, "items"))
        {
            var id = Required<string>(row, "id");
            if (desired.ContainsKey(id)) result.Add(row);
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
