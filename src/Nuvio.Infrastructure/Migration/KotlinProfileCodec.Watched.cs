using System.Text.Json.Nodes;
using Nuvio.Application.Migration;
using Nuvio.Domain.Migration;
using Nuvio.Domain.Playback;

namespace Nuvio.Infrastructure.Migration;

public sealed partial class KotlinProfileCodec
{
    private static IEnumerable<string> Keys(JsonObject? payload, string key) =>
        payload == null || !payload.TryGetPropertyValue(key, out var node)
            ? []
            : node?.AsArray().Select(value => value?.GetValue<string>() ?? throw InvalidPayload()) ?? throw InvalidPayload();

    private void PatchWatched(Dictionary<string, byte[]> files, LegacyCopy original,
        Dictionary<string, PlaybackProgress> baseline, Dictionary<string, PlaybackProgress> edits,
        HashSet<string> dirtyProgress)
    {
        var changes = edits.Values.Where(row => row.ManualCompletion || row.ClearedWatch != null)
            .OrderBy(row => row.ProgressKey, StringComparer.Ordinal).ToArray();
        if (changes.Length == 0) return;
        // A new plaintext mark would expose identity and title from the encrypted source.
        if (changes.Any(row => row.ManualCompletion) && !IsProtected(original, Watched) &&
            (IsProtected(original, Progress) || IsProtected(original, Library))) throw UnsafeMark();

        var payload = Payload(original, Watched) ?? new JsonObject { ["items"] = new JsonArray() };
        var items = payload["items"]?.AsArray() ?? throw InvalidPayload();
        var blocks = Keys(payload, "dirtyWatchedKeys").Concat(Keys(payload, "fullyWatchedSeriesKeys"))
            .Concat(Keys(payload, "expandedSiblingKeys")).Select(NormalizeWatchKey).ToHashSet(StringComparer.Ordinal);
        var existing = new Dictionary<HistoryIdentity, JsonObject>();
        foreach (var row in Rows(payload, "items"))
        {
            var item = ReadMark(row).Item;
            var id = item.ContentId.Trim();
            if (HistoryIdentity.ForCatalog(item.ContentType, id, item.Season, item.Episode) is { } key)
            {
                if (!existing.TryAdd(key, row)) throw UnsafeMark();
            }
            else if (item.Season == null && item.Episode == null)
                blocks.Add(NormalizeWatchKey($"{item.ContentType}:{id}:-1:-1"));
        }

        foreach (var edit in changes)
        {
            var id = HistoryIdentity.Of(edit.Session);
            baseline.TryGetValue(edit.ProgressKey, out var prior);
            if (dirtyProgress.Contains(edit.ProgressKey) || edit.HistoryOnly || prior?.HistoryOnly == true ||
                !HistoryIdentity.SafeToken(id.ContentId) || !HistoryIdentity.SafeToken(edit.Session.VideoId) ||
                Blocked(blocks, id)) throw UnsafeMark();

            if (edit.ManualCompletion)
            {
                // A mark changes membership only. Never synthesize a seek, play, timestamp or dirty key.
                if (existing.ContainsKey(id)) throw UnsafeMark();
                var added = NewMark(prior, edit, id);
                items.Add(added);
                existing.Add(id, added);
            }
            else
            {
                if (prior?.Watched == null || prior.IsCompleted && !prior.ManualCompletion ||
                    prior.MarkWatched(false, 0) != edit || !existing.Remove(id, out var mark) ||
                    !CanRemove(mark, edit.Session)) throw UnsafeMark();
                items.Remove(mark);
            }
            edits.Remove(edit.ProgressKey);
        }
        files[Watched] = Patch(files.GetValueOrDefault(Watched) ?? [], Key(Watched, original.Slot), payload);
    }

    private static bool IsProtected(LegacyCopy copy, string name) =>
        copy.Files.TryGetValue(name, out var bytes) &&
        new JavaProperties(bytes).Read(Key(name, copy.Slot))?.StartsWith(ProtectedPrefix, StringComparison.Ordinal) == true;

    private static JsonObject NewMark(PlaybackProgress? prior, PlaybackProgress edit, HistoryIdentity id)
    {
        if (edit.Watched is not { PlayCount: 1, LastWatchedEpochMs: > 0 } mark ||
            mark.LastWatchedEpochMs > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds() ||
            HistoryIdentity.WatchedMilliseconds(mark.LastWatchedEpochMs) != mark.LastWatchedEpochMs ||
            mark.LastWatchedEpochMs < edit.LastUpdatedEpochMs || prior?.Watched != null) throw UnsafeMark();
        var session = edit.Session;
        prior ??= new PlaybackProgress(session, session.DefaultProgressKey(), 0, 0, mark.LastWatchedEpochMs, false);
        if (prior.MarkWatched(true, mark.LastWatchedEpochMs) != edit) throw UnsafeMark();
        return new JsonObject
        {
            ["id"] = id.ContentId, ["type"] = id.DefaultType(), ["name"] = session.Title,
            ["season"] = id.Season, ["episode"] = id.Episode, ["videoId"] = session.VideoId,
            ["markedAtEpochMs"] = mark.LastWatchedEpochMs
        };
    }

    // An explicit null for a Kotlin optional field is its default. Never discard opaque metadata.
    private static bool CanRemove(JsonObject row, PlaybackSession session) =>
        (row["videoId"] is not { } video || video.GetValue<string>() == session.VideoId) &&
        row.All(pair => pair.Key switch
        {
            "id" or "type" or "name" or "season" or "episode" or "videoId" or "markedAtEpochMs" => true,
            "poster" or "releaseInfo" or "trackingProviderId" or "trackingProviderItemId" or "trackingSourceUrl" =>
                pair.Value == null,
            _ => false
        });

    // Kotlin trims type and ID and keeps case-sensitive IDs, which may themselves contain colons.
    private static string NormalizeWatchKey(string key)
    {
        var split = key.IndexOf(':');
        if (split < 0) return key;
        var type = key[..split].Trim().ToLowerInvariant() switch
        {
            "movie" or "film" => "movie",
            "series" or "show" or "tv" or "tvshow" or "anime" => "series",
            _ => null
        };
        return type == null ? key : type + key[split..];
    }

    private static bool Blocked(HashSet<string> blocks, HistoryIdentity id)
    {
        var root = $"{id.DefaultType()}:{id.ContentId}";
        return blocks.Contains(root) || blocks.Contains($"{root}:-1:-1") ||
            blocks.Contains(FormattableString.Invariant($"{root}:{id.Season ?? -1}:{id.Episode ?? -1}"));
    }

    private static MigrationException UnsafeMark() =>
        new("A watched edit conflicts with stored history, metadata or pending changes. Keep the original copy.");
}
