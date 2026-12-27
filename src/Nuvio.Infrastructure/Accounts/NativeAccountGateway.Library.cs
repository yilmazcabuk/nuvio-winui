using Nuvio.Application.Library;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Library;

namespace Nuvio.Infrastructure.Accounts;

public sealed partial class NativeAccountGateway
{
    private sealed record ProfileCursor(int ProfileIndex, long LibraryEventId);
    private sealed record Overview(ProfileCursor[] Profiles);
    private sealed record PushResponse(int Applied, long LatestEventId);

    private sealed partial class Connection : ILibraryRemote
    {
        public ILibraryRemote Library => this;
        private static string LibraryPath(int slot) => FormattableString.Invariant($"sync/profiles/{slot}/library");

        public async Task<long> GetCursorAsync(int slot, CancellationToken ct)
        {
            var overview = await AuthorizedAsync<Overview>("sync/overview", null, ct).ConfigureAwait(false);
            long? cursor = null;
            foreach (var profile in overview.Profiles)
            {
                if (profile is null) throw InvalidResponse();
                if (profile.ProfileIndex != slot) continue;
                if (cursor.HasValue || profile.LibraryEventId < 0) throw InvalidResponse();
                cursor = profile.LibraryEventId;
            }
            return cursor ?? throw InvalidResponse();
        }

        public async Task<LibrarySnapshot> SnapshotAsync(int slot, CancellationToken ct)
        {
            var snapshot = await AuthorizedAsync<LibrarySnapshot>(LibraryPath(slot), null, ct).ConfigureAwait(false);
            if (snapshot.Cursor < 0 || snapshot.Items.Any(InvalidTitle)) throw InvalidResponse();
            return snapshot;
        }

        public async Task<LibraryDeltaPage> DeltasAsync(int slot, long since, int limit, CancellationToken ct)
        {
            if (since < 0 || limit is < 1 or > 1000) throw new ArgumentOutOfRangeException();
            var path = FormattableString.Invariant($"{LibraryPath(slot)}/deltas?since_event_id={since}&limit={limit}");
            var page = await AuthorizedAsync<LibraryDeltaPage>(path, null, ct).ConfigureAwait(false);
            if (page.Events.Count > limit || page.Events.Any(change => change == null || InvalidTitle(change.Item)))
                throw InvalidResponse();
            return page;
        }

        private static bool InvalidTitle(LibraryTitle? title) => title == null ||
            string.IsNullOrWhiteSpace(title.ContentId) || string.IsNullOrWhiteSpace(title.ContentType) ||
            title.Genres.Any(genre => genre == null);

        public async Task PushAsync(int slot, IReadOnlyList<LibraryTitle> items, CancellationToken ct)
        {
            if (items.Count is < 1 or > 500 || items.Any(InvalidTitle))
                throw new LibrarySyncException("Invalid library upload.");
            // Keep the native wire format independent of new local display fields.
            var body = new
            {
                Items = items.Select(t => new
                {
                    t.ContentId, t.ContentType, t.Name, t.Poster, t.PosterShape, t.Background,
                    t.Description, t.ReleaseInfo, t.ImdbRating, t.Genres, t.AddonBaseUrl,
                    t.AddedAt, t.Status, t.StatusUpdatedAt
                }).ToArray()
            };
            var result = await AuthorizedAsync<PushResponse>(LibraryPath(slot), body, ct, HttpMethod.Put)
                .ConfigureAwait(false);
            if (result.Applied != items.Count || result.LatestEventId < 0)
                throw new LibrarySyncException("The server did not confirm every library change.");
        }

        public async Task DeleteAsync(int slot, string contentId, CancellationToken ct)
        {
            // The native API trims DELETE keys. Never remove a different title through normalization.
            if (string.IsNullOrWhiteSpace(contentId) || contentId != contentId.Trim() || contentId is "." or "..")
                throw new LibrarySyncException("This title ID cannot be safely removed on the server.");
            var path = $"{LibraryPath(slot)}/{Uri.EscapeDataString(contentId)}";
            if (!await AuthorizedAsync<bool>(path, null, ct, HttpMethod.Delete).ConfigureAwait(false))
                throw new LibrarySyncException("The server did not confirm library removal.");
        }
    }
}
