using System.Runtime.InteropServices;
using Nuvio.Application.Playback;

namespace Nuvio.Windows.Integration;

/// <summary>Let the shell resolve the video association on the owner's STA thread.</summary>
public sealed class VideoFileLauncher(nint owner) : IVideoFileLauncher
{
    // Open With confirms dispatch only. Never synthesize a position from time spent in the chooser.
    public Task<bool> ChoosePlayerAsync(string path, Func<ExternalPosition, Task> onFinished)
    {
        const uint execute = 4;
        if (!File.Exists(path)) throw new FileNotFoundException();
        var info = new OpenAsInfo { File = path, Flags = execute };
        var result = SHOpenWithDialog(owner, ref info);
        if (result == unchecked((int)0x800704C7)) return Task.FromResult(false); // ERROR_CANCELLED
        Marshal.ThrowExceptionForHR(result);
        return Task.FromResult(result == 0);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OpenAsInfo
    {
        public string File;
        public nint Class;
        public uint Flags;
    }

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHOpenWithDialog(nint owner, ref OpenAsInfo info);
}
