using System.Security.Cryptography;
using Nuvio.Application.Accounts;
using Nuvio.Windows.Accounts;

namespace Nuvio.Tests.Accounts;

public sealed class DpapiSessionStoreTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("nuvio-session-test-");
    private DpapiSessionStore Store => new(directory.FullName);
    private string Envelope => Assert.Single(directory.EnumerateFiles("*.dat")).FullName;

    public void Dispose() => directory.Delete(recursive: true);

    [Fact]
    public async Task OnlyOneClientCanRotateAStoredCredentialAtATime()
    {
        using (var first = Store.Acquire())
        {
            Assert.Null(await first.ReadAsync(default));
            Assert.Throws<AccountException>(() => Store.Acquire());
            await first.SaveAsync("synthetic-credential-1"u8.ToArray(), default);
            await first.SaveAsync("synthetic-credential-2"u8.ToArray(), default);
        }
        Assert.Single(directory.GetFiles());
        var bytes = await File.ReadAllBytesAsync(Envelope);
        Assert.True(bytes.AsSpan().IndexOf("synthetic-credential"u8) < 0);
        using (var second = Store.Acquire())
        {
            Assert.Equal("synthetic-credential-2"u8.ToArray(), await second.ReadAsync(default));
            second.Clear();
            Assert.Null(await second.ReadAsync(default));
        }
        Assert.Empty(directory.GetFiles());
    }

    [Fact]
    public async Task CatalogProtectionCannotReadOrReplaceAccountData()
    {
        var sample = "synthetic-catalog"u8.ToArray();
        var catalog = DpapiProtector.Protect(sample);
        Assert.Equal(sample, DpapiProtector.Unprotect(catalog));
        using var lease = Store.Acquire();
        await lease.SaveAsync(sample, default);
        Assert.Throws<CryptographicException>(() => DpapiProtector.Unprotect(File.ReadAllBytes(Envelope)));
        await File.WriteAllBytesAsync(Envelope, catalog);
        await Assert.ThrowsAsync<AccountException>(() => lease.ReadAsync(default));
    }

    [Fact]
    public async Task CorruptionIsReportedWithoutLeakingPayloadOrPath()
    {
        using var lease = Store.Acquire();
        await lease.SaveAsync("synthetic-payload"u8.ToArray(), default);
        var bytes = await File.ReadAllBytesAsync(Envelope);
        bytes[^1] ^= 1;
        await File.WriteAllBytesAsync(Envelope, bytes);
        var error = await Assert.ThrowsAsync<AccountException>(() => lease.ReadAsync(default));
        Assert.DoesNotContain("synthetic-payload", error.ToString());
        Assert.DoesNotContain(directory.FullName, error.ToString());
        lease.Clear();
        Assert.Null(await lease.ReadAsync(default));
    }

    [Fact]
    public async Task CancelledOrOversizedWritesPreserveLastSavedData()
    {
        using var lease = Store.Acquire();
        var original = "synthetic-original"u8.ToArray();
        await lease.SaveAsync(original, default);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lease.SaveAsync([1], new CancellationToken(true)));
        await Assert.ThrowsAsync<AccountException>(() => lease.SaveAsync(new byte[65536], default));
        Assert.Equal(original, await lease.ReadAsync(default));
        Assert.Empty(directory.GetFiles("*.tmp"));
    }
}
