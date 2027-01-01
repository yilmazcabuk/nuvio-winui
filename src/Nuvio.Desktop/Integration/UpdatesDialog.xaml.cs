using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Localization;
using Nuvio.Application.Updates;
using Nuvio.Domain.Updates;

namespace Nuvio.Desktop.Integration;

public sealed partial class UpdatesDialog : ContentDialog, IDisposable
{
    private readonly UpdatesPanel panel;
    private static UiStrings Strings => UiStrings.Current;
    internal IVerifiedUpdate? Package => panel.Package;
    internal DesktopUpdate? Release => panel.Release;

    internal UpdatesDialog(UpdateCenter center, bool allowInstall, bool downloadOnOpen = false)
    {
        InitializeComponent();
        Home.ProfileDialogLayout.Apply(this, Editor);
        Editor.Content = panel = new UpdatesPanel(center, allowInstall);
        panel.ActionsChanged += () =>
        {
            CloseButtonText = Strings[panel.IsBusy ? LabelKey.ActionCancel : LabelKey.ActionDone];
            if (panel.Package != null) PrimaryButtonText = Strings[LabelKey.ActionInstall];
        };
        Closing += (_, _) => panel.Cancel();
        if (downloadOnOpen) Opened += (_, _) => panel.BeginDownload();
    }

    public void Dispose() => panel.Dispose();
}
