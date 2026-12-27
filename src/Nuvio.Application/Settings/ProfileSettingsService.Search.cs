using Nuvio.Domain.Settings;

namespace Nuvio.Application.Settings;

public sealed partial class ProfileSettingsService
{
    public IReadOnlyList<string> RecentSearches =>
        state is { Value.RecentSearchesEnabled: true } saved ? saved.LocalSearches : [];

    public Task RecordSearchAsync(string query, bool hasResults, CancellationToken ct = default) =>
        hasResults ? UpdateSearchesAsync(query, ct) : Task.CompletedTask;

    public Task ClearSearchesAsync(CancellationToken ct = default) => UpdateSearchesAsync(null, ct);

    private async Task UpdateSearchesAsync(string? query, CancellationToken ct)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (query != null && !Current.RecentSearchesEnabled) return;
            var searches = query == null ? [] : SearchHistory.Normalize(state.LocalSearches.Prepend(query));
            if (state.LocalSearches.SequenceEqual(searches)) return;
            var updated = state with { LocalSearches = searches };
            await store.WriteAsync(updated, ct).ConfigureAwait(false);
            state = updated;
        }
        finally { gate.Release(); }
    }
}
