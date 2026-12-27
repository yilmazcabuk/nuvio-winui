using Nuvio.Domain.Cloud;

namespace Nuvio.Application.Cloud;

public sealed class CloudException(string message) : Exception(message);

public sealed record DeviceCode(string UserCode, string VerificationUrl);

public interface ICloudStore
{
    Task<CloudData> ReadAsync(CancellationToken ct);
    Task SaveAsync(CloudData state, CancellationToken ct);
}

public interface ICloudRemote : IDisposable
{
    Task<string> AuthorizeAsync(CloudProvider provider, string clientId, IProgress<DeviceCode> display, CancellationToken ct);
    Task ValidateAsync(CloudAccount account, CancellationToken ct);
    Task<CloudFile[]> ListAsync(CloudAccount account, CancellationToken ct);
    Task<string> ResolveAsync(CloudAccount account, CloudFile file, CancellationToken ct);
    Task<bool> IsCachedAsync(CloudAccount account, string hash, CancellationToken ct);
    Task<CloudFile[]> CachedFilesAsync(CloudAccount account, string hash, CancellationToken ct);
}

public sealed record CloudListing(CloudProvider Provider, bool Connected, IReadOnlyList<CloudFile> Files,
    string? Selected, IReadOnlyList<CloudProvider> Accounts, bool LibraryEnabled, bool ResolvingEnabled);
