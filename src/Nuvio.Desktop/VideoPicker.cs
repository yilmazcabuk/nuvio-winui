using Microsoft.UI.Xaml;
using Nuvio.Domain.Library;
using Windows.Storage.Pickers;

namespace Nuvio.Desktop;

internal sealed class VideoPicker(Window window)
{
    public async Task<string?> ChooseAsync()
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.VideosLibrary };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(window));
        foreach (var extension in LocalVideo.SupportedExtensions) picker.FileTypeFilter.Add(extension);
        return (await picker.PickSingleFileAsync())?.Path;
    }
}
