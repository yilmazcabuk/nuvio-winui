using Nuvio.Application.Accounts;
using Nuvio.Domain.Accounts;

namespace Nuvio.Infrastructure.Accounts;

public sealed partial class NativeAccountGateway
{
    private sealed partial class LegacyConnection
    {
        private sealed record ProfileRow(string Id, int ProfileIndex, string Name, string? UserId = null,
            bool? PinEnabled = null, string? AvatarUrl = null, string? AvatarColorHex = null);
        private sealed record LockRow(int ProfileIndex, bool PinEnabled);
        private sealed record PinRow(bool Unlocked, long RetryAfterSeconds = 0);
        private sealed record TitleRow(string ContentId, string ContentType, string Name = "",
            string? UserId = null, int? ProfileIndex = null, string? Poster = null, string PosterShape = "POSTER",
            string? Background = null, string? Description = null, string? ReleaseInfo = null, string? Runtime = null,
            float? ImdbRating = null, string[]? Genres = null, string? AddonBaseUrl = null, long AddedAt = 0,
            int? ProfileId = null)
        {
            public LibraryTitle ToTitle() => new(ContentId, ContentType, Name)
            {
                Poster = Poster, PosterShape = PosterShape, Background = Background, Description = Description,
                ReleaseInfo = ReleaseInfo, Runtime = Runtime, ImdbRating = ImdbRating, Genres = Genres ?? [],
                AddonBaseUrl = AddonBaseUrl, AddedAt = AddedAt
            };
        }

        public async Task<IReadOnlyList<AccountProfile>> ProfilesAsync(CancellationToken ct)
        {
            var rows = await RpcAsync<ProfileRow[]>("sync_pull_profiles", new { }, ct).ConfigureAwait(false);
            if (rows.Any(row => row == null || row.UserId != null && row.UserId != UserId) ||
                rows.DistinctBy(row => row.Id).Count() != rows.Length) throw InvalidResponse();
            if (rows.Length == 0)
                throw new AccountException("Create a profile on your legacy server before signing in here.");

            // A missing PIN policy must never be treated as an unlocked profile.
            var locks = new Dictionary<int, bool>();
            if (rows.Any(row => row.PinEnabled == null))
            {
                var policies = await RpcAsync<LockRow[]>("sync_pull_profile_locks", new { }, ct).ConfigureAwait(false);
                foreach (var policy in policies)
                    if (policy == null || !locks.TryAdd(policy.ProfileIndex, policy.PinEnabled)) throw InvalidResponse();
            }
            return rows.Select(row =>
            {
                var known = locks.TryGetValue(row.ProfileIndex, out var locked);
                if (!known && row.PinEnabled == null) throw InvalidResponse();
                return new AccountProfile(row.Id, row.ProfileIndex, row.Name, locked || row.PinEnabled == true,
                    row.AvatarUrl, row.AvatarColorHex ?? "#1E88E5");
            }).ToArray();
        }

        public async Task<PinVerification> VerifyPinAsync(int slot, string pin, CancellationToken ct)
        {
            var rows = await RpcAsync<PinRow[]>("verify_profile_pin", new { p_profile_id = slot, p_pin = pin }, ct)
                .ConfigureAwait(false);
            if (rows is not [{ } row]) throw InvalidResponse();
            return new(row.Unlocked, row.RetryAfterSeconds);
        }

        public async Task<IReadOnlyList<LibraryTitle>> ReadTitlesAsync(int slot, CancellationToken ct)
        {
            const int pageSize = 100;
            const int maxTitles = 50_000;
            var titles = new List<LibraryTitle>();
            var ids = new HashSet<(string, string)>();
            while (true)
            {
                var page = await RpcAsync<TitleRow[]>("sync_pull_library",
                    new { p_profile_id = slot, p_limit = pageSize, p_offset = titles.Count }, ct).ConfigureAwait(false);
                if (page.Length > pageSize || titles.Count + page.Length > maxTitles) throw InvalidResponse();
                foreach (var item in page)
                {
                    if (item == null || item.UserId != null && item.UserId != UserId ||
                        item.ProfileIndex != null && item.ProfileIndex != slot ||
                        item.ProfileId != null && item.ProfileId != slot || string.IsNullOrWhiteSpace(item.ContentId) ||
                        string.IsNullOrWhiteSpace(item.ContentType) || !ids.Add((item.ContentType, item.ContentId)))
                        throw InvalidResponse();
                    titles.Add(item.ToTitle());
                }
                if (page.Length < pageSize) return titles;
            }
        }
    }
}
