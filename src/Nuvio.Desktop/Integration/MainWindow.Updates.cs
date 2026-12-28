using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Localization;
using Nuvio.Application.Updates;
using Nuvio.Desktop.Integration;
using Nuvio.Desktop.Home;
using Nuvio.Domain.Updates;
using Nuvio.Windows.Updates;

namespace Nuvio.Desktop;

public sealed partial class MainWindow
{
    private async void CheckAtLaunch()
    {
        if (sandbox) return;
        try { await services.Updates.CheckAsync(false, lifetime.Token); }
        catch (UpdateException) { /* A manual check surfaces feed errors. */ }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
    }

    private async Task InstallUpdateAsync(ProfileBrowser active, DesktopUpdate release, IVerifiedUpdate package)
    {
        if (sandbox || active != browser || lifetime.IsCancellationRequested) return;
        try
        {
            await package.InstallAsync(new WindowsUpdateInstaller(release), async ct =>
            {
                ct.ThrowIfCancellationRequested();
                if (browser != active) throw new UpdateException(UpdateFailure.ProfileChanged, "The active profile changed.");
                // The modal dialog has detached. Stop previews, drain profile stores and release downloads
                // before allowing Windows Installer to acquire the application's files.
                await LeaveProfileAsync();
                if (lifetime.IsCancellationRequested || browser != null)
                    throw new UpdateException(UpdateFailure.ProfileChanged, "The profile changed.");
            }, lifetime.Token);
            Shutdown();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (UpdateException e)
        {
            if (lifetime.IsCancellationRequested) return;
            if (browser == null)
            {
                if (account == null) ShowSignIn();
                else ShowProfiles();
            }
            var styles = Microsoft.UI.Xaml.Application.Current.Resources;
            await new ContentDialog
            {
                Style = (Style)styles["SystemSettingsDialog"],
                XamlRoot = Root.XamlRoot,
                FlowDirection = Root.FlowDirection,
                Title = new TextBlock
                {
                    Text = UiStrings.Current[LabelKey.WindowsInstallFailed],
                    Style = (Style)styles["DialogHeading"]
                },
                Content = UpdateMessages.Failure(e.Reason),
                CloseButtonText = UiStrings.Current[LabelKey.ActionDone]
            }.ShowDismissibleAsync();
        }
    }
}
