using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using Nuvio.Domain.Updates;

namespace Nuvio.Windows.Updates;

/// <summary>Read the leaf of the chain actually verified by Windows for this file, including MSI SIP signatures.</summary>
internal static class WindowsPublisher
{
    private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");

    public static bool SameSigner(string client, string package)
    {
        var certificate = VerifiedCertificate(client);
        return certificate != null && ReleasePolicy.SameVerifiedPublisher(certificate, VerifiedCertificate(package));
    }

    private static byte[]? VerifiedCertificate(string path)
    {
        var file = new FileInfoNative { Size = (uint)Marshal.SizeOf<FileInfoNative>() };
        var data = new TrustData
        {
            Size = (uint)Marshal.SizeOf<TrustData>(),
            Ui = 2, // WTD_UI_NONE
            Revocation = 1, // WTD_REVOKE_WHOLECHAIN
            Choice = 1, // WTD_CHOICE_FILE
            Action = 1, // WTD_STATEACTION_VERIFY
            Flags = 0x80 // WTD_REVOCATION_CHECK_CHAIN_EXCLUDE_ROOT
        };
        try
        {
            file.Path = Marshal.StringToCoTaskMemUni(path);
            data.File = Marshal.AllocCoTaskMem(Marshal.SizeOf<FileInfoNative>());
            Marshal.StructureToPtr(file, data.File, false);
            if (WinVerifyTrust(-1, in GenericVerifyV2, ref data) != 0 || data.State == 0) return null;
            var provider = WTHelperProvDataFromStateData(data.State);
            var signer = provider == 0 ? 0 : WTHelperGetProvSignerFromChain(provider, 0, false, 0);
            var leaf = signer == 0 ? 0 : WTHelperGetProvCertFromChain(signer, 0);
            if (leaf == 0) return null;
            // CRYPT_PROVIDER_CERT begins with a DWORD followed by an aligned PCCERT_CONTEXT.
            var context = Marshal.ReadIntPtr(leaf, IntPtr.Size);
            if (context == 0) return null;
            using var certificate = new X509Certificate2(context);
            return certificate.RawData;
        }
        finally
        {
            if (data.State != 0)
            {
                data.Action = 2; // WTD_STATEACTION_CLOSE
                WinVerifyTrust(-1, in GenericVerifyV2, ref data);
            }
            Marshal.FreeCoTaskMem(data.File);
            Marshal.FreeCoTaskMem(file.Path);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInfoNative
    {
        public uint Size;
        public nint Path, Handle, Subject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrustData
    {
        public uint Size;
        public nint Policy, Settings;
        public uint Ui, Revocation, Choice;
        public nint File;
        public uint Action;
        public nint State, Reference;
        public uint Flags, Context;
        public nint Signature;
    }

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern int WinVerifyTrust(nint window, in Guid action, ref TrustData data);
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern nint WTHelperProvDataFromStateData(nint state);
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern nint WTHelperGetProvSignerFromChain(nint provider, uint index, bool counter, uint counterIndex);
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern nint WTHelperGetProvCertFromChain(nint signer, uint index);
}
