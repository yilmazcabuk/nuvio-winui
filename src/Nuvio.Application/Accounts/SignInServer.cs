namespace Nuvio.Application.Accounts;

/// <summary>Only public discovery results are retained by the sign-in form.</summary>
public sealed record SignInServer(string Address, bool IsLegacy, bool SignupEnabled)
{
    internal void Verify(IAccountEndpoint endpoint)
    {
        if (endpoint.Server != Address || endpoint.IsLegacy != IsLegacy)
            throw new AccountException("The server changed. Review the server connection before signing in.");
    }
}

public sealed partial class AccountService
{
    private async Task<IAccountEndpoint> DiscoverForSignInAsync(string server, CancellationToken ct)
    {
        var endpoint = await gateway.DiscoverAsync(server, ct).ConfigureAwait(false);
        if (!endpoint.PasswordEnabled) throw new AccountException("Password sign-in is unavailable on this server.");
        return endpoint;
    }

    // Explicitly selecting another server must not leave the previous account queued for automatic restoration.
    public async Task<SignInServer> SelectServerAsync(string server, bool remember, bool forgetPrevious,
        CancellationToken ct = default)
    {
        var endpoint = await DiscoverForSignInAsync(server, ct).ConfigureAwait(false);
        if (remember && endpoint.IsLegacy)
            throw new AccountException("Turn off “Stay signed in on this PC” to use this legacy server.");
        ct.ThrowIfCancellationRequested();
        if (forgetPrevious) await gateway.ForgetAsync(ct).ConfigureAwait(false);
        return new(endpoint.Server, endpoint.IsLegacy, endpoint.SignupEnabled);
    }
}
