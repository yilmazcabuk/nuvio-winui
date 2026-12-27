namespace Nuvio.Application.Profiles;

/// <summary>One atomic, profile-local replacement. Implementations keep private source configuration at rest.</summary>
public interface IProfileSnapshot<T> where T : class
{
    Task<T?> LoadAsync(CancellationToken ct);
    Task SaveAsync(T state, CancellationToken ct);
}
