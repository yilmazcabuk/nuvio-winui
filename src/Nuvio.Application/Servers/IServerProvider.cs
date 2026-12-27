using Nuvio.Domain.Servers;

namespace Nuvio.Application.Servers;

public enum ServerFailure { InvalidAddress, Rejected, Unsupported, Malformed, Offline, Profile, Expired }

public sealed class ServerException(ServerFailure failure) : Exception(failure switch
{
    ServerFailure.InvalidAddress => "Enter an HTTPS server address without credentials, a query or a fragment.",
    ServerFailure.Rejected => "Check the account, credentials and server permissions.",
    ServerFailure.Expired => "This connection expired. Sign in again to renew it.",
    ServerFailure.Profile => "Enter the Silo profile name and its PIN if required.",
    ServerFailure.Unsupported => "This server cannot provide a compatible direct stream.",
    ServerFailure.Malformed => "The server returned an unexpected response.",
    _ => "Could not reach the server. Check the address and try again."
})
{
    public ServerFailure Failure { get; } = failure;
}

public sealed class ServerLogin(ServerKind kind, string address, string username, string secret, string profile = "", string pin = "")
{
    public ServerKind Kind { get; } = kind;
    public string Address { get; } = address.Trim();
    public string Username { get; } = username.Trim();
    public string Secret { get; } = secret;
    public string Profile { get; } = profile.Trim();
    public string Pin { get; } = pin;
}

public interface IServerProvider
{
    Task<ServerConnection> ConnectAsync(ServerLogin login, DateTimeOffset now, CancellationToken ct);
    Task<ServerConnection> RefreshAsync(ServerConnection server, DateTimeOffset now, CancellationToken ct);
    Task<ServerPage> BrowseAsync(ServerConnection server, ServerItem? parent, string? cursor, CancellationToken ct);
    Task SetPlayedAsync(ServerConnection server, string episodeId, bool played, CancellationToken ct);
    Task<IServerStream> OpenAsync(ServerConnection server, ServerItem item, CancellationToken ct);
}

public interface IServerStream : IAsyncDisposable
{
    string Source { get; }
    Task ReportAsync(ServerConnection server, ServerReport report, CancellationToken ct);
}
