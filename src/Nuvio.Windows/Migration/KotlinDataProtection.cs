using System.Security.Cryptography;
using System.Text;
using Nuvio.Application.Migration;
using Nuvio.Windows.Accounts;

namespace Nuvio.Windows.Migration;

/// <summary>Match Crypt32Util's current-user DPAPI format without the preview's optional entropy.</summary>
public sealed class KotlinDataProtection : IKotlinValueProtection, ISessionCopyProtection
{
    public byte[] Protect(byte[] plain) => DpapiProtector.Transform(plain, [], protect: true);
    public byte[] Unprotect(byte[] encrypted) => DpapiProtector.Transform(encrypted, [], protect: false);

    public byte[] SealSession(string name, byte[] ciphertext) =>
        DpapiProtector.Transform(ciphertext, ArchivePurpose(name), protect: true);

    public byte[] RecoverSession(string name, byte[] archive)
    {
        var ciphertext = DpapiProtector.Transform(archive, ArchivePurpose(name), protect: false);
        // Refuse plaintext or another user's data. No decoding, logging or token handling.
        CryptographicOperations.ZeroMemory(Unprotect(ciphertext));
        return ciphertext;
    }

    private static byte[] ArchivePurpose(string name) =>
        Encoding.UTF8.GetBytes("Nuvio.WinUI/kotlin-session-copy/v1/" + name);
}
