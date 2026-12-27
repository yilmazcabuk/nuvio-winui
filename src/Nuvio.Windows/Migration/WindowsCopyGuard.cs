using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Nuvio.Domain.Migration;

namespace Nuvio.Windows.Migration;

public static class WindowsCopyGuard
{
    // NTFS hard links do not have the ReparsePoint attribute. Check the opened handle before reading.
    public static void VerifyInput(SafeFileHandle file)
    {
        const int fileStandardInfo = 1;
        if (!GetFileInformationByHandleEx(file, fileStandardInfo, out var info, Marshal.SizeOf<StandardInfo>()) ||
            info.NumberOfLinks != 1 || info.DeletePending != 0 || info.Directory != 0)
            throw new MigrationException("Use independent copies of regular files without hard links.");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StandardInfo
    {
        public long AllocationSize, EndOfFile;
        public uint NumberOfLinks;
        public byte DeletePending, Directory;
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool GetFileInformationByHandleEx(
        SafeFileHandle file, int kind, out StandardInfo information, int bufferSize);
}
