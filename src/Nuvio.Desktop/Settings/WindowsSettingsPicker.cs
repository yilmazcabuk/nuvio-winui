using Microsoft.UI;
using Microsoft.Windows.Storage.Pickers;

namespace Nuvio.Desktop.Settings;

internal sealed class WindowsSettingsPicker(WindowId owner)
{
    public async Task<string?> OpenAsync(CancellationToken ct)
    {
        var picker = new FileOpenPicker(owner) { Title = "Import Nuvio settings" };
        picker.FileTypeFilter.Add(".json");
        return (await picker.PickSingleFileAsync().AsTask(ct))?.Path;
    }

    public async Task<string?> SaveAsync(CancellationToken ct)
    {
        var picker = new FileSavePicker(owner)
        {
            Title = "Export Nuvio settings",
            SuggestedFileName = "Nuvio settings",
            DefaultFileExtension = ".json"
        };
        picker.FileTypeChoices.Add("JSON settings", [".json"]);
        return (await picker.PickSaveFileAsync().AsTask(ct))?.Path;
    }
}
