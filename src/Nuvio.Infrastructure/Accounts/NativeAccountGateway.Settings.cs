using System.Text.Json;
using System.Text.Json.Nodes;
using Nuvio.Application.Accounts;
using Nuvio.Application.Settings;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Settings;
using Nuvio.Infrastructure.Settings;

namespace Nuvio.Infrastructure.Accounts;

public sealed partial class NativeAccountGateway
{
    private sealed record SettingsEnvelope(JsonElement Settings);

    private sealed partial class Connection : IProfileSettingsRemote
    {
        // Native settings are replaced in full. Never read or replace Kotlin's separate desktop v4 document.
        private static string SettingsPath(int slot) => FormattableString.Invariant($"sync/profiles/{slot}/settings/winui");
        private static readonly JsonSerializerOptions SettingsJson = new()
        {
            AllowDuplicateProperties = false, RespectRequiredConstructorParameters = true
        };

        private sealed class Snapshot(Connection owner, int slot, JsonElement raw, ProfileSettings? value)
            : RemoteProfileSettings(value)
        {
            public bool BelongsTo(Connection connection, int index) => ReferenceEquals(owner, connection) && slot == index;
            public JsonElement Raw { get; } = raw;
        }

        public async Task<RemoteProfileSettings> ReadSettingsAsync(int slot, CancellationToken ct)
        {
            var envelope = await AuthorizedAsync<SettingsEnvelope>(SettingsPath(slot), null, ct).ConfigureAwait(false);
            var raw = envelope.Settings;
            if (raw.ValueKind != JsonValueKind.Object) throw InvalidResponse();
            if (!raw.EnumerateObject().Any()) return new Snapshot(this, slot, raw, null);
            try
            {
                var root = raw.Deserialize<JsonObject>(SettingsJson);
                if (root?["version"] is not JsonValue version || !version.TryGetValue<int>(out var number) || number != 1 ||
                    root["preferences"] is not JsonObject preferences)
                    throw InvalidResponse();
                var value = JsonProfileSettingsStore.DecodePortable(preferences, new());
                var hidden = root.TryGetPropertyValue("hiddenNextUp", out var node)
                    ? node?.Deserialize<NextUpKey[]>(SettingsJson) ?? throw InvalidResponse() : [];
                if (!value.IsValid() || !NextUpVisibility.Valid(hidden)) throw InvalidResponse();
                return new Snapshot(this, slot, raw, value) { HiddenNextUp = Array.AsReadOnly(hidden) };
            }
            catch (Exception e) when (e is JsonException or ArgumentException or InvalidDataException)
            {
                throw InvalidResponse();
            }
        }

        public async Task PushSettingsAsync(int slot, RemoteProfileSettings basis, ProfileSettingsUpdate update, CancellationToken ct)
        {
            if (basis is not Snapshot snapshot || !snapshot.BelongsTo(this, slot) ||
                !update.Preferences.IsValid() || !NextUpVisibility.Valid(update.HiddenNextUp))
                throw InvalidResponse();

            // Only this same server/account/slot may receive its unknown fields back. Local extension
            // data, URLs, credentials and pending edit metadata never enter the outgoing preferences.
            var root = snapshot.Raw.Deserialize<JsonObject>(SettingsJson)!;
            root["version"] = 1;
            var preferences = root["preferences"] as JsonObject ?? new JsonObject();
            foreach (var (name, field) in JsonProfileSettingsStore.PortableFields(update.Preferences))
                preferences[name] = field?.DeepClone();
            if (root["preferences"] == null) root["preferences"] = preferences;
            if (!basis.HiddenNextUp.SequenceEqual(update.HiddenNextUp))
                root["hiddenNextUp"] = MergeHiddenRows(root, snapshot.HiddenNextUp, update.HiddenNextUp);
            var proposed = JsonSerializer.SerializeToElement(root, SettingsJson);

            // No conditional PUT exists. Check the complete document immediately before writing.
            var path = SettingsPath(slot);
            if (!await SettingsMatchAsync(path, snapshot.Raw, ct).ConfigureAwait(false))
                throw new SettingsChangedBeforeWriteException();
            if (JsonElement.DeepEquals(snapshot.Raw, proposed)) return;
            if (!await AuthorizedAsync<bool>(path, new SettingsEnvelope(proposed), ct, HttpMethod.Put).ConfigureAwait(false))
                throw InvalidResponse();
            // A 204 only confirms receipt. Keep local edits pending if a competing replacement is visible.
            if (!await SettingsMatchAsync(path, proposed, ct).ConfigureAwait(false))
                throw new AccountException("Settings changed on another device. Sync again.");
        }

        private async Task<bool> SettingsMatchAsync(string path, JsonElement expected, CancellationToken ct)
        {
            var observed = await AuthorizedAsync<SettingsEnvelope>(path, null, ct).ConfigureAwait(false);
            return JsonElement.DeepEquals(expected, observed.Settings);
        }

        private static JsonArray MergeHiddenRows(JsonObject root, IReadOnlyList<NextUpKey> previous,
            IReadOnlyList<NextUpKey> current)
        {
            // Preserve newer clients' metadata on each retained episode, even when rows move.
            var rows = new Dictionary<NextUpKey, JsonNode>();
            if (root["hiddenNextUp"] is JsonArray original)
                for (int i = 0; i < original.Count; i++) rows.Add(previous[i], original[i]!);

            var result = new JsonArray();
            foreach (var key in current)
                result.Add(rows.TryGetValue(key, out var row) ? row.DeepClone() : JsonSerializer.SerializeToNode(key, SettingsJson));
            return result;
        }
    }
}
