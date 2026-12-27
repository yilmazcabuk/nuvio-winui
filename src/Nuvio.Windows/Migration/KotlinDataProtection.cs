using Nuvio.Application.Migration;
using Nuvio.Windows.Accounts;

namespace Nuvio.Windows.Migration;

/// <summary>Match Crypt32Util's current-user DPAPI format without the preview's optional entropy.</summary>
public sealed class KotlinDataProtection : IKotlinValueProtection
{
    public byte[] Protect(byte[] plain) => DpapiProtector.Transform(plain, [], protect: true);
    public byte[] Unprotect(byte[] encrypted) => DpapiProtector.Transform(encrypted, [], protect: false);
}
