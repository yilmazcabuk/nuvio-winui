using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Nuvio.Windows.Accounts;

/// <summary>Current-user protection for local catalog data. Account credentials use a distinct purpose.</summary>
public static class DpapiProtector
{
    private static readonly byte[] Catalog = "Nuvio.WinUI/profile-catalog/v1"u8.ToArray();
    public static byte[] Protect(byte[] data) => Transform(data, Catalog, protect: true);
    public static byte[] Unprotect(byte[] data) => Transform(data, Catalog, protect: false);

    // CRYPTPROTECT_UI_FORBIDDEN. Omitting CRYPTPROTECT_LOCAL_MACHINE binds the data to this Windows user.
    private const uint NoUi = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob
    {
        public int Length;
        public nint Data;
    }

    [DllImport("crypt32.dll", ExactSpelling = true)]
    private static extern bool CryptProtectData(ref Blob input, nint description, ref Blob entropy,
        nint reserved, nint prompt, uint flags, out Blob output);

    [DllImport("crypt32.dll", ExactSpelling = true)]
    private static extern bool CryptUnprotectData(ref Blob input, nint description, ref Blob entropy,
        nint reserved, nint prompt, uint flags, out Blob output);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nint LocalFree(nint memory);

    internal static byte[] Transform(byte[] data, byte[] purposeBytes, bool protect)
    {
        ArgumentNullException.ThrowIfNull(data);
        var pinned = GCHandle.Alloc(data, GCHandleType.Pinned);
        var purpose = default(GCHandle);
        var output = new Blob();
        try
        {
            purpose = GCHandle.Alloc(purposeBytes, GCHandleType.Pinned);
            var input = new Blob { Length = data.Length, Data = pinned.AddrOfPinnedObject() };
            var entropy = new Blob { Length = purposeBytes.Length, Data = purpose.AddrOfPinnedObject() };
            var ok = protect
                ? CryptProtectData(ref input, 0, ref entropy, 0, 0, NoUi, out output)
                : CryptUnprotectData(ref input, 0, ref entropy, 0, 0, NoUi, out output);
            if (!ok || output.Length <= 0 || output.Data == 0)
                throw new CryptographicException("Windows data protection failed.");
            var bytes = new byte[output.Length];
            Marshal.Copy(output.Data, bytes, 0, output.Length);
            return bytes;
        }
        finally
        {
            pinned.Free();
            if (purpose.IsAllocated) purpose.Free();
            if (output.Data != 0)
            {
                if (!protect) Marshal.Copy(new byte[output.Length], 0, output.Data, output.Length);
                LocalFree(output.Data);
            }
        }
    }
}
