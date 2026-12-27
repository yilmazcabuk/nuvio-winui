using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Nuvio.Application.Migration;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Migration;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Settings;

namespace Nuvio.Infrastructure.Migration;

/// <summary>Read only known profile fields. Keep all other values opaque in the original copy.</summary>
public sealed partial class KotlinProfileCodec(IKotlinValueProtection? protection = null) : ILegacyProfileCodec
{
    private const string ProtectedPrefix = "enc:dpapi:v1:";
    private static readonly JsonDocumentOptions StrictJson = new() { AllowDuplicateProperties = false };
    private const string Display = "nuvio_library_display_settings.properties";
    private const string Library = "nuvio_library.properties";
    private const string Progress = "nuvio_watch_progress.properties";
    private const string Watching = "nuvio_continue_watching_preferences.properties";
    private const string Watched = "nuvio_watched.properties";
    internal static readonly string[] Names = [Display, Library, Progress, Watching, Theme, Search, Player, Watched];

    private static string Key(string name, int slot) => (name switch
    {
        Display => "library_display_settings_payload_",
        Library => "library_",
        Progress => "watch_progress_",
        Watching => "continue_watching_preferences_",
        Watched => "watched_",
        _ => throw new MigrationException("Unsupported preference store.")
    }) + slot.ToString(CultureInfo.InvariantCulture);

    private JsonObject? Payload(LegacyCopy copy, string name)
    {
        if (!copy.Files.TryGetValue(name, out var bytes)) return null;
        var raw = new JavaProperties(bytes).Read(Key(name, copy.Slot));
        if (raw == null) return null;
        if (!raw.StartsWith("enc:dpapi:", StringComparison.OrdinalIgnoreCase))
            return JsonNode.Parse(raw, documentOptions: StrictJson)?.AsObject() ?? throw InvalidPayload();

        if (protection == null || !raw.StartsWith(ProtectedPrefix, StringComparison.Ordinal))
            throw ProtectionFailed();
        var encoded = raw[ProtectedPrefix.Length..];
        if (encoded.Length == 0 || encoded.Any(char.IsWhiteSpace)) throw ProtectionFailed();
        var plain = protection.Unprotect(Convert.FromBase64String(encoded));
        try
        {
            // Only project known payloads. Never treat an unrelated protected JSON
            // document (for example a session) as an empty editable preference.
            var payload = JsonNode.Parse(plain, documentOptions: StrictJson)?.AsObject() ?? throw InvalidPayload();
            var recognized = name switch
            {
                Display => payload["sort_option"] != null,
                Library or Watched => payload["items"] != null,
                Progress => payload["entries"] != null,
                Watching => WatchingFields.Any(payload.ContainsKey),
                _ => false
            };
            return recognized ? payload : throw InvalidPayload();
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    private byte[] Patch(byte[] bytes, string key, JsonObject payload)
    {
        var store = new JavaProperties(bytes);
        if (store.Read(key)?.StartsWith(ProtectedPrefix, StringComparison.Ordinal) != true)
            return store.Set(key, payload.ToJsonString());
        if (protection == null) throw ProtectionFailed();
        var plain = JsonSerializer.SerializeToUtf8Bytes(payload);
        try
        {
            var encrypted = protection.Protect(plain);
            return store.Set(key, ProtectedPrefix + Convert.ToBase64String(encrypted));
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    public GuestProfile Decode(LegacyCopy source) => ReadJson(() =>
    {
        var display = Payload(source, Display);
        var library = Payload(source, Library);
        var playback = Payload(source, Progress);
        var watching = Payload(source, Watching);
        var watched = Payload(source, Watched);
        var settings = ReadChoices(source, ReadWatching(watching), out var hasChoices);
        if (display == null && library == null && playback == null && watching == null && watched == null && !hasChoices)
            throw new MigrationException("No supported properties for this profile.");
        settings = settings with { Sort = GuestProfile.Sort(display?["sort_option"]?.GetValue<string>()) };
        var titles = Rows(library, "items").Select(ReadTitle).ToArray();
        var progress = Rows(playback, "entries").Select(row => ReadProgress(row, source.Slot)).ToArray();
        var guest = new GuestProfile(source.Slot, settings, titles, progress);
        // Deliberately exclude providerPayloads, sibling aliases, tracking metadata and queue state.
        return guest.WithWatchedItems(Rows(watched, "items").Select(ReadMark));
    });

    private static IEnumerable<JsonObject> Rows(JsonObject? payload, string name)
    {
        if (payload == null || !payload.TryGetPropertyValue(name, out var value)) return [];
        return value?.AsArray().Select(node => node?.AsObject() ?? throw InvalidPayload()) ?? throw InvalidPayload();
    }

    private static T Required<T>(JsonObject item, string key) =>
        item[key] is { } value ? value.GetValue<T>() : throw InvalidPayload();

    private static GuestWatch ReadMark(JsonObject item) => new(
        new WatchedItem(Required<string>(item, "id"), Required<string>(item, "type"), Required<string>(item, "name"),
            item["season"]?.GetValue<int>(), item["episode"]?.GetValue<int>(), Required<long>(item, "markedAtEpochMs")),
        item["videoId"]?.GetValue<string>());

    private static LibraryTitle ReadTitle(JsonObject item) =>
        new(Required<string>(item, "id"), Required<string>(item, "type"), Required<string>(item, "name"))
        {
            AddedAt = Required<long>(item, "savedAtEpochMs"),
            ReleaseInfo = item["releaseInfo"]?.GetValue<string>(),
            Description = item["description"]?.GetValue<string>(),
            Genres = item["genres"]?.AsArray().Select(g => g?.GetValue<string>() ?? throw InvalidPayload()).ToArray() ?? [],
            PosterShape = item["posterShape"]?.GetValue<string>()?.ToUpperInvariant() ?? "POSTER",
            ImdbRating = float.TryParse(item["imdbRating"]?.GetValue<string>(), NumberStyles.Float,
                CultureInfo.InvariantCulture, out var score) && score is >= 0 and <= 10 ? score : null
        };

    private static PlaybackProgress ReadProgress(JsonObject item, int slot)
    {
        var session = new PlaybackSession(slot, Required<string>(item, "parentMetaId"), Required<string>(item, "videoId"),
            Required<string>(item, "title"), item["seasonNumber"]?.GetValue<int>(), item["episodeNumber"]?.GetValue<int>())
            { IsCatalog = true };
        var type = LibraryTitle.NormalizeCatalogType(Required<string>(item, "parentMetaType"));
        if (string.IsNullOrWhiteSpace(Required<string>(item, "contentType")) ||
            type != (session.SeasonNumber.HasValue ? "series" : "movie")) throw InvalidPayload();
        var key = item["progressKey"]?.GetValue<string>();
        return new PlaybackProgress(session, string.IsNullOrWhiteSpace(key) ? session.DefaultProgressKey() : key,
            Required<long>(item, "lastPositionMs"), Required<long>(item, "durationMs"),
            Required<long>(item, "lastUpdatedEpochMs"), item["isCompleted"]?.GetValue<bool>() ?? false,
            item["progressPercent"]?.GetValue<float>(),
            item["source"]?.GetValue<string>() is "trakt_history" or "trakt_show_progress").Normalize();
    }

    // Never infer changes to saved titles, tracker state or pending queues.
    public LegacyCopy Export(LegacyCopy original, GuestProfile before, GuestProfile current) => ReadJson(() =>
    {
        var files = new Dictionary<string, byte[]>(original.Files, StringComparer.Ordinal);
        if (current.Slot != before.Slot || current.Slot != original.Slot ||
            before.Progress.Select(p => p.ProgressKey).Except(current.Progress.Select(p => p.ProgressKey)).Any() ||
            !before.Titles.Select(t => (t.ContentId, t.ContentType)).ToHashSet()
                .SetEquals(current.Titles.Select(t => (t.ContentId, t.ContentType))))
            throw new MigrationException("Saved titles and playback keys must stay intact.");
        PatchWatching(files, original, before.Settings, current.Settings);
        PatchChoices(files, original.Slot, before.Settings, current.Settings);
        if (before.Settings.Sort != current.Settings.Sort)
        {
            var display = Payload(original, Display) ?? new JsonObject();
            display["sort_option"] = current.SortToken();
            files[Display] = Patch(files.GetValueOrDefault(Display) ?? [], Key(Display, current.Slot), display);
        }

        // Compare edits with the projected guest baseline. An independent watched mark can
        // suppress a resume without changing the underlying Kotlin checkpoint.
        var baseline = before.Progress.ToDictionary(p => p.ProgressKey, StringComparer.Ordinal);
        var edits = current.Progress.Where(p => !baseline.TryGetValue(p.ProgressKey, out var prior) || prior != p)
            .ToDictionary(p => p.ProgressKey, StringComparer.Ordinal);
        var progress = edits.Count == 0 ? null : Payload(original, Progress);
        var dirty = Keys(progress, "dirtyProgressKeys").ToHashSet(StringComparer.Ordinal);
        PatchWatched(files, original, baseline, edits, dirty);
        if (edits.Count != 0 && progress != null)
        {
            var changed = false;
            foreach (var row in Rows(progress, "entries"))
            {
                var prior = ReadProgress(row, current.Slot);
                if (!edits.Remove(prior.ProgressKey, out var edit)) continue;
                if (prior.Session != edit.Session)
                    throw new MigrationException("Playback identities changed. Keep the original copy.");
                if (dirty.Contains(prior.ProgressKey) || edit.HistoryOnly || prior.HistoryOnly ||
                    baseline[prior.ProgressKey].Watched != null && edit.Watched == null)
                    throw new MigrationException("A pending, hidden or manually edited row cannot be returned safely.");
                row["lastPositionMs"] = edit.LastPositionMs;
                row["durationMs"] = edit.DurationMs;
                row["lastUpdatedEpochMs"] = edit.LastUpdatedEpochMs;
                row["isCompleted"] = edit.IsCompleted;
                row["progressPercent"] = edit.ProgressPercent;
                changed = true;
            }
            if (changed)
                files[Progress] = Patch(files[Progress], Key(Progress, current.Slot), progress);
        }
        if (edits.Count != 0)
            throw new MigrationException("Changes to watched-only entries or playback keys cannot be returned safely.");
        return new LegacyCopy(original.Slot, files);
    });

    private static T ReadJson<T>(Func<T> read)
    {
        try { return read(); }
        catch (CryptographicException) { throw ProtectionFailed(); }
        catch (Exception error) when (error is JsonException or FormatException or InvalidOperationException or ArgumentException)
        {
            throw InvalidPayload();
        }
    }

    private static MigrationException InvalidPayload() => new("Invalid or unsupported value in a selected preference.");
    private static MigrationException ProtectionFailed() =>
        new("Cannot process a protected preference. Check the original Windows user and the offline copy.");
}
