using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Nuvio.Application.Migration;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Migration;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Settings;

namespace Nuvio.Infrastructure.Migration;

/// <summary>Allowlist the three Kotlin stores. No account, provider, token or PIN store is loaded.</summary>
public sealed class KotlinProfileCodec : ILegacyProfileCodec
{
    private const string Display = "nuvio_library_display_settings.properties";
    private const string Library = "nuvio_library.properties";
    private const string Progress = "nuvio_watch_progress.properties";
    internal static readonly string[] Names = [Display, Library, Progress];

    private static string Key(string name, int slot) => (name switch
    {
        Display => "library_display_settings_payload_",
        Library => "library_",
        Progress => "watch_progress_",
        _ => throw new MigrationException("Unsupported preference store.")
    }) + slot.ToString(CultureInfo.InvariantCulture);

    private static JsonObject? Payload(LegacyCopy copy, string name)
    {
        if (!copy.Files.TryGetValue(name, out var bytes)) return null;
        var raw = new JavaProperties(bytes).Read(Key(name, copy.Slot));
        if (raw == null) return null;
        if (raw.StartsWith("enc:dpapi:", StringComparison.OrdinalIgnoreCase))
            throw new MigrationException("A selected payload is protected. It cannot be imported.");
        return JsonNode.Parse(raw, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false })
            ?.AsObject() ?? throw InvalidPayload();
    }

    public GuestProfile Decode(LegacyCopy source) => ReadJson(() =>
    {
        var display = Payload(source, Display);
        var library = Payload(source, Library);
        var playback = Payload(source, Progress);
        if (display == null && library == null && playback == null)
            throw new MigrationException("No supported properties for this profile.");
        var settings = new ProfileSettings(Sort: GuestProfile.Sort(display?["sort_option"]?.GetValue<string>()));
        var titles = Rows(library, "items").Select(ReadTitle).ToArray();
        var progress = Rows(playback, "entries").Select(row => ReadProgress(row, source.Slot)).ToArray();
        return new GuestProfile(source.Slot, settings, titles, progress);
    });

    private static IEnumerable<JsonObject> Rows(JsonObject? payload, string name)
    {
        if (payload == null || !payload.TryGetPropertyValue(name, out var value)) return [];
        return value?.AsArray().Select(node => node?.AsObject() ?? throw InvalidPayload()) ?? throw InvalidPayload();
    }

    private static T Required<T>(JsonObject item, string key) =>
        item[key] is { } value ? value.GetValue<T>() : throw InvalidPayload();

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

    // Patch existing rows only. Never infer changes to Kotlin membership, tracker state or pending queues.
    public LegacyCopy Export(LegacyCopy original, GuestProfile before, GuestProfile current) => ReadJson(() =>
    {
        var files = new Dictionary<string, byte[]>(original.Files, StringComparer.Ordinal);
        if (current.Slot != before.Slot || current.Progress.Count != before.Progress.Count ||
            !before.Titles.Select(t => (t.ContentId, t.ContentType)).ToHashSet()
                .SetEquals(current.Titles.Select(t => (t.ContentId, t.ContentType))))
            throw new MigrationException("Only existing playback rows and sort preferences can be returned.");
        if (before.Settings.Sort != current.Settings.Sort)
        {
            var display = Payload(original, Display) ?? new JsonObject();
            display["sort_option"] = current.SortToken();
            files[Display] = new JavaProperties(files.GetValueOrDefault(Display) ?? [])
                .Set(Key(Display, current.Slot), display.ToJsonString());
        }

        var progress = Payload(original, Progress);
        if (progress != null)
        {
            var dirty = progress["dirtyProgressKeys"]?.AsArray().Select(k => k?.GetValue<string>()).ToHashSet();
            var updated = current.Progress.ToDictionary(p => p.ProgressKey, StringComparer.Ordinal);
            var changed = false;
            foreach (var row in Rows(progress, "entries"))
            {
                var prior = ReadProgress(row, current.Slot);
                if (!updated.TryGetValue(prior.ProgressKey, out var edit) || prior.Session != edit.Session)
                    throw new MigrationException("Playback identities changed. Keep the original copy.");
                if (prior == edit) continue;
                if (dirty?.Contains(prior.ProgressKey) == true || edit.HistoryOnly || prior.HistoryOnly ||
                    edit.ManualCompletion || edit.ClearedWatch != null)
                    throw new MigrationException("A pending, hidden or manually edited row cannot be returned safely.");
                row["lastPositionMs"] = edit.LastPositionMs;
                row["durationMs"] = edit.DurationMs;
                row["lastUpdatedEpochMs"] = edit.LastUpdatedEpochMs;
                row["isCompleted"] = edit.IsCompleted;
                row["progressPercent"] = edit.ProgressPercent;
                changed = true;
            }
            if (changed)
                files[Progress] = new JavaProperties(files[Progress]).Set(Key(Progress, current.Slot), progress.ToJsonString());
        }
        return new LegacyCopy(original.Slot, files);
    });

    private static T ReadJson<T>(Func<T> read)
    {
        try { return read(); }
        catch (Exception error) when (error is JsonException or FormatException or InvalidOperationException or ArgumentException)
        {
            throw InvalidPayload();
        }
    }

    private static MigrationException InvalidPayload() => new("Invalid or unsupported JSON in a selected preference.");
}
