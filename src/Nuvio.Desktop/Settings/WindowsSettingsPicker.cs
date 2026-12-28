using Microsoft.UI;
using Microsoft.Windows.Storage.Pickers;
using Nuvio.Application.Localization;

namespace Nuvio.Desktop.Settings;

internal sealed class WindowsSettingsPicker(WindowId owner)
{
    public async Task<string?> OpenAsync(CancellationToken ct)
    {
        var picker = new FileOpenPicker(owner) { Title = UiStrings.Current[LabelKey.SettingsImport] };
        picker.FileTypeFilter.Add(".json");
        return (await picker.PickSingleFileAsync().AsTask(ct))?.Path;
    }

    public async Task<string?> SaveAsync(CancellationToken ct)
    {
        var picker = new FileSavePicker(owner)
        {
            Title = UiStrings.Current[LabelKey.SettingsExport],
            SuggestedFileName = "Nuvio settings",
            DefaultFileExtension = ".json"
        };
        picker.FileTypeChoices.Add("JSON", [".json"]);
        return (await picker.PickSaveFileAsync().AsTask(ct))?.Path;
    }
}
