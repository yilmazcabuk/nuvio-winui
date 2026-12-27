using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Localization;
using Nuvio.Application.Updates;
using Nuvio.Desktop.Integration;
using Nuvio.Domain.Updates;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    internal event Action? UpdatesRequested;
    private void OpenUpdates(object sender, RoutedEventArgs args) => UpdatesRequested?.Invoke();

    internal void ShowUpdateNotice(DesktopUpdate? update)
    {
        var text = UiStrings.Current[update == null ? LabelKey.ComposeSettingsRootCheckUpdatesTitle : LabelKey.UpdatesTitleAvailable];
        UpdatesLink.Text = update == null ? text : $"{text} · {update.Version}";
        UpdateDot.Visibility = update == null ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetItemStatus(Avatar, update == null ? "" : UpdatesLink.Text);
    }
}

internal sealed partial class ProfileBrowser
{
    internal void RegisterUpdates(UpdateCenter center, bool allowInstall,
        Func<DesktopUpdate, IVerifiedUpdate, Task> install)
    {
        void Refresh() => home.ShowUpdateNotice(center.Notice);
        Refresh();
        center.Changed += Refresh;
        model.Lifetime.Register(() => center.Changed -= Refresh);
        home.UpdatesRequested += () => RunAsync(async () =>
        {
            using var dialog = new UpdatesDialog(center, allowInstall) { XamlRoot = screen.XamlRoot };
            home.SetCovered(true);
            try
            {
                if (await home.ShowProfileDialogAsync(dialog) == ContentDialogResult.Primary &&
                    !cancelled && allowInstall && dialog.Release is { } release && dialog.Package is { } package)
                    await install(release, package);
            }
            finally { if (!cancelled) home.SetCovered(false); }
        });
    }
}
