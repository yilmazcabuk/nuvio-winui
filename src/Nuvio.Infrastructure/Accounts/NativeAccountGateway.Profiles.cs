using Nuvio.Application.Accounts;
using Nuvio.Domain.Accounts;

namespace Nuvio.Infrastructure.Accounts;

public sealed partial class NativeAccountGateway
{
    private sealed record AvatarRow(string Id, string DisplayName, string StoragePath);

    private sealed partial class Connection : IProfileManagement
    {
        public async Task<IReadOnlyList<ProfileAvatar>> AvatarsAsync(CancellationToken ct)
        {
            var rows = await endpoint.SendAsync<AvatarRow[]>("avatars/catalog", null, ct).ConfigureAwait(false);
            var result = new List<ProfileAvatar>();
            foreach (var row in rows)
            {
                if (row == null || string.IsNullOrWhiteSpace(row.Id) || string.IsNullOrWhiteSpace(row.DisplayName)) continue;
                var parts = row.StoragePath.Split('/');
                if (parts.Any(p => p is "" or "." or ".." || p.Any(c => char.IsControl(c) || c == '\\'))) continue;
                var path = string.Join('/', parts.Select(Uri.EscapeDataString));
                result.Add(new ProfileAvatar(row.Id, row.DisplayName, $"{Server}/v1/storage/avatars/{path}"));
            }
            return result.DistinctBy(a => a.Id).ToArray();
        }

        public Task UpsertAsync(int slot, ProfileIdentity identity, bool primaryAddons, bool primaryPlugins, CancellationToken ct)
        {
            var item = new Dictionary<string, object?>
            {
                ["profile_index"] = slot, ["name"] = identity.Name, ["avatar_color_hex"] = identity.ColorHex,
                ["uses_primary_addons"] = primaryAddons, ["uses_primary_plugins"] = primaryPlugins
            };
            // Explicit null clears a custom avatar. Omitted avatar and background fields preserve server state.
            if (identity.UseInitials || identity.Avatar != null)
            {
                item["avatar_url"] = null;
                item["avatar_id"] = identity.UseInitials ? null : identity.Avatar?.Id;
            }
            return AuthorizedAsync<AccountProfile[]>("profiles", new { Profiles = new[] { item } }, ct, HttpMethod.Put);
        }

        public Task ChangePinAsync(int slot, string? currentPin, string? newPin, CancellationToken ct) =>
            newPin == null
                ? AuthorizedAsync<bool>($"profiles/{slot}/pin/clear", new { currentPin }, ct)
                : AuthorizedAsync<bool>($"profiles/{slot}/pin", new { currentPin, newPin }, ct, HttpMethod.Put);

        public Task DeleteAsync(int slot, CancellationToken ct) =>
            AuthorizedAsync<bool>($"profiles/{slot}", null, ct, HttpMethod.Delete);
    }
}
