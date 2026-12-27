namespace Nuvio.Application.Accounts;

public enum ProviderList { Addons, Plugins }

/// <summary>Keep profile configuration out of labels. Resolving a repository requires an explicit choice.</summary>
public sealed record RemoteProvider
{
    public string Origin { get; }
    internal string? AddonAddress { get; }

    internal string? RepositoryAddress { get; }

    public RemoteProvider(string origin, string? addonAddress = null, string? repositoryAddress = null)
    {
        Origin = origin;
        AddonAddress = addonAddress;
        RepositoryAddress = repositoryAddress;
    }

    public override string ToString() => Origin;
}

public interface IProviderDirectoryRemote
{
    Task<IReadOnlyList<RemoteProvider>> ReadProvidersAsync(int slot, ProviderList list, CancellationToken ct);
}

public sealed partial class UnlockedProfile
{
    private volatile bool providerOwnerUnverified;
    internal bool ProvidersAvailable => !retired && !providerOwnerUnverified && current() && connection is IProviderDirectoryRemote;

    internal async Task<IReadOnlyList<RemoteProvider>> ReadProvidersAsync(ProviderList list, CancellationToken ct)
    {
        if (connection is not IProviderDirectoryRemote remote)
            throw new AccountException("This server does not support provider lists.");
        int slot = Profile.ProfileIndex;
        var result = await ReadAsync(slot, ct, () => remote.ReadProvidersAsync(slot, list, ct)).ConfigureAwait(false);
        try { await VerifyOwnerAsync(slot, ct).ConfigureAwait(false); }
        catch (AccountException)
        {
            providerOwnerUnverified = true;
            throw;
        }
        providerOwnerUnverified = false;
        return result;
    }
}
