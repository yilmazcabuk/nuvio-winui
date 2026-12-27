using Nuvio.Domain.Streams;

namespace Nuvio.Application.Accounts;

/// <summary>In-memory options for one unlocked profile. Pulling these lists never connects to a provider.</summary>
public sealed class ProfileProviders(UnlockedProfile profile)
{
    private sealed class Snapshot(IReadOnlyList<RemoteProvider> entries)
    {
        public IReadOnlyList<RemoteProvider> Entries { get; } = entries;
        public IReadOnlyList<ProviderChoice> Choices { get; } = Array.AsReadOnly(Labels(entries).ToArray());

        private static IEnumerable<ProviderChoice> Labels(IReadOnlyList<RemoteProvider> items)
        {
            var seen = new Dictionary<string, int>();
            foreach (var item in items)
            {
                var index = seen[item.Origin] = seen.GetValueOrDefault(item.Origin) + 1;
                yield return new ProviderChoice(index == 1 ? item.Origin : $"{item.Origin} ({index})");
            }
        }
    }

    private readonly SemaphoreSlim gate = new(1, 1);
    private static readonly Snapshot Empty = new([]);
    private volatile Snapshot addons = Empty;
    private volatile Snapshot plugins = Empty;

    public IReadOnlyList<ProviderChoice> Addons => profile.ProvidersAvailable ? addons.Choices : [];
    public IReadOnlyList<ProviderChoice> Repositories => profile.ProvidersAvailable ? plugins.Choices : [];

    /// <summary>Resolve only immediately after the user confirms a current option from this profile.</summary>
    public string ResolveAddon(ProviderChoice choice)
    {
        var selected = addons;
        for (int i = 0; i < selected.Choices.Count; i++)
            if (ReferenceEquals(selected.Choices[i], choice) && selected.Entries[i].AddonAddress is { } address &&
                ReferenceEquals(selected, addons) && profile.ProvidersAvailable)
                return address;
        throw new AccountException("The selected add-on is unavailable. Sync the profile and select it again.");
    }

    public string ResolveRepository(ProviderChoice choice)
    {
        var selected = plugins;
        for (int i = 0; i < selected.Choices.Count; i++)
            if (ReferenceEquals(selected.Choices[i], choice) && selected.Entries[i].RepositoryAddress is { } address &&
                ReferenceEquals(selected, plugins) && profile.ProvidersAvailable)
                return address;
        throw new AccountException("The selected plugin repository is unavailable. Sync the profile and select it again.");
    }

    public async Task<bool> SyncAsync(ProviderList list, CancellationToken ct = default)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var next = await profile.ReadProvidersAsync(list, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            var previous = list == ProviderList.Addons ? addons : plugins;
            if (previous.Entries.SequenceEqual(next)) return false;
            Replace(list, new Snapshot(next));
            return true;
        }
        catch (AccountException)
        {
            // Never offer an unverified endpoint after a failed refresh or a slot reassignment.
            if (profile.ProvidersAvailable) Replace(list, Empty);
            else addons = plugins = Empty;
            throw;
        }
        finally { gate.Release(); }
    }

    private void Replace(ProviderList list, Snapshot next)
    {
        if (list == ProviderList.Addons) addons = next;
        else plugins = next;
    }
}
