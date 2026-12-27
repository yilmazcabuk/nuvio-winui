using System.Text.Json;
using Nuvio.Application.Accounts;

namespace Nuvio.Infrastructure.Accounts;

public sealed partial class NativeAccountGateway
{
    private sealed partial class Connection : IProviderDirectoryRemote
    {
        // The API resolves uses_primary_addons / uses_primary_plugins. Never substitute a different slot here.
        public async Task<IReadOnlyList<RemoteProvider>> ReadProvidersAsync(int slot, ProviderList list, CancellationToken ct)
        {
            var resource = list switch
            {
                ProviderList.Addons => "addons",
                ProviderList.Plugins => "plugins",
                _ => throw InvalidResponse()
            };
            var path = FormattableString.Invariant($"sync/profiles/{slot}/{resource}");
            var rows = await AuthorizedAsync<JsonElement>(path, null, ct).ConfigureAwait(false);
            if (rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() > 500) throw InvalidResponse();

            var options = new List<(int Order, string Address, RemoteProvider Item)>();
            foreach (var row in rows.EnumerateArray())
            {
                ct.ThrowIfCancellationRequested();
                if (row.ValueKind != JsonValueKind.Object ||
                    !row.TryGetProperty("url", out var url) || url.ValueKind != JsonValueKind.String)
                    throw InvalidResponse();
                var keys = new HashSet<string>(StringComparer.Ordinal);
                foreach (var field in row.EnumerateObject())
                    if (!keys.Add(field.Name)) throw InvalidResponse();

                if (row.TryGetProperty("enabled", out var enabled))
                {
                    if (enabled.ValueKind == JsonValueKind.False) continue;
                    if (enabled.ValueKind != JsonValueKind.True) throw InvalidResponse();
                }
                int order = 0;
                if (row.TryGetProperty("sort_order", out var sort) &&
                    (sort.ValueKind != JsonValueKind.Number || !sort.TryGetInt32(out order))) throw InvalidResponse();

                // Names and repository metadata are untrusted text. Only show the actual destination.
                if (ProviderAddress(url.GetString()) is not { } safe) continue;
                string address = safe.GetLeftPart(UriPartial.Path).TrimEnd('/');
                if (list == ProviderList.Addons && !address.EndsWith("/manifest.json", StringComparison.Ordinal))
                    address += "/manifest.json";
                if (address.Length > 8192) continue;
                var item = new RemoteProvider(safe.GetLeftPart(UriPartial.Authority),
                    list == ProviderList.Addons ? address : null, list == ProviderList.Plugins ? address : null);
                options.Add((order, address, item));
            }
            return options.OrderBy(option => option.Order)
                .DistinctBy(option => option.Address, StringComparer.Ordinal).Select(option => option.Item).ToArray();
        }

        private static Uri? ProviderAddress(string? text)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > 8192 ||
                text.IndexOfAny(['@', '?', '#', '|', '\\']) >= 0 || text.Any(c => !char.IsAscii(c) || c <= ' ' || c == 127) ||
                !Uri.TryCreate(text, UriKind.Absolute, out var uri) || !uri.IsWellFormedOriginalString() ||
                uri.UserInfo.Length != 0 || uri.Port <= 0) return null;

            bool local = uri.IsLoopback && (uri.Host == "localhost" ||
                uri.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6);
            if (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && local)) return null;
            if (!local && (uri.HostNameType != UriHostNameType.Dns || !uri.Host.Contains('.') ||
                uri.Host.EndsWith('.') || uri.Host.EndsWith(".local", StringComparison.Ordinal) ||
                uri.Host.EndsWith(".localhost", StringComparison.Ordinal) || uri.Host.EndsWith(".internal", StringComparison.Ordinal)))
                return null;
            return uri;
        }
    }
}
