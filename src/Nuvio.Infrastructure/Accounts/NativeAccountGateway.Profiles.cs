using Nuvio.Application.Accounts;
using Nuvio.Domain.Accounts;

namespace Nuvio.Infrastructure.Accounts;

public sealed partial class NativeAccountGateway
{
    private sealed record ImageRow(string Id, string DisplayName, string StoragePath, int? AssetVersion = null);

    private sealed partial class Connection : IProfileManagement
    {
        public Task<IReadOnlyList<ProfileAvatar>> AvatarsAsync(CancellationToken ct) =>
            ImagesAsync("avatars", "avatars", (row, url) => new ProfileAvatar(row.Id, row.DisplayName, url), ct);

        // The native API publishes these built-in images anonymously under its original bucket name.
        public Task<IReadOnlyList<ProfileBackground>> BackgroundsAsync(CancellationToken ct) =>
            ImagesAsync("backgrounds", "membership-profile-backgrounds",
                (row, url) => new ProfileBackground(row.Id, row.DisplayName, url), ct);

        private async Task<IReadOnlyList<T>> ImagesAsync<T>(
            string resource, string bucket, Func<ImageRow, string, T> project, CancellationToken ct)
        {
            var rows = await endpoint.SendAsync<ImageRow[]>($"{resource}/catalog", null, ct).ConfigureAwait(false);
            var result = new List<T>();
            var ids = new HashSet<string>();
            foreach (var row in rows)
            {
                if (row == null || string.IsNullOrWhiteSpace(row.Id) || string.IsNullOrWhiteSpace(row.DisplayName)) continue;
                var parts = row.StoragePath.Split('/');
                if (parts.Any(p => p is "" or "." or ".." || p.Any(c => char.IsControl(c) || c == '\\')) || !ids.Add(row.Id))
                    continue;
                var path = string.Join('/', parts.Select(Uri.EscapeDataString));
                var version = row.AssetVersion is int number ? FormattableString.Invariant($"?v={number}") : "";
                result.Add(project(row, $"{Server}/v1/storage/{bucket}/{path}{version}"));
            }
            return result;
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
            if (identity.ResetBackground || identity.Background != null)
            {
                item["profile_background_url"] = null;
                item["profile_background_id"] = identity.ResetBackground ? null : identity.Background?.Id;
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
