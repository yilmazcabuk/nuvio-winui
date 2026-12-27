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
                return new Snapshot(this, slot, raw, value) { HiddenNextUp = hidden };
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

            // No conditional PUT exists. Reject an already stale document before sending a replacement.
            var path = SettingsPath(slot);
            var latest = await AuthorizedAsync<SettingsEnvelope>(path, null, ct).ConfigureAwait(false);
            if (!JsonElement.DeepEquals(snapshot.Raw, latest.Settings))
                throw new AccountException("Settings changed on another device. Sync again.");

            // Only this same server/account/slot may receive its unknown fields back. Local extension
            // data, URLs, credentials and pending edit metadata never enter the outgoing preferences.
            var root = snapshot.Raw.Deserialize<JsonObject>(SettingsJson)!;
            root["version"] = 1;
            var preferences = root["preferences"] as JsonObject ?? new JsonObject();
            foreach (var (name, field) in JsonProfileSettingsStore.PortableFields(update.Preferences))
                preferences[name] = field?.DeepClone();
            if (root["preferences"] == null) root["preferences"] = preferences;
            if (!basis.HiddenNextUp.SequenceEqual(update.HiddenNextUp))
                root["hiddenNextUp"] = JsonSerializer.SerializeToNode(update.HiddenNextUp, SettingsJson);
            if (!await AuthorizedAsync<bool>(path, new { Settings = root }, ct, HttpMethod.Put).ConfigureAwait(false))
                throw InvalidResponse();
        }
    }
}
