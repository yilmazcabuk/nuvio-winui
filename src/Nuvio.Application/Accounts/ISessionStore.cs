namespace Nuvio.Application.Accounts;

/// <summary>Exclusive access prevents another running client from reusing a rotating credential.</summary>
public interface ISessionStore
{
    ISessionLease Acquire();
}

public interface ISessionLease : IDisposable
{
    /// <summary>The caller owns the decrypted buffer and must clear it after reading.</summary>
    Task<byte[]?> ReadAsync(CancellationToken ct);
    Task SaveAsync(byte[] data, CancellationToken ct);
    void Clear();
}
