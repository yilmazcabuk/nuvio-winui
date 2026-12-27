using Nuvio.Application.Playback;
using global::Windows.Storage;
using global::Windows.System;

namespace Nuvio.Desktop.Player;

internal sealed class VideoFileLauncher : IVideoFileLauncher
{
    public async Task<bool> ChoosePlayerAsync(string path)
    {
        var file = await StorageFile.GetFileFromPathAsync(path);
        return await Launcher.LaunchFileAsync(file, new LauncherOptions { DisplayApplicationPicker = true });
    }
}
