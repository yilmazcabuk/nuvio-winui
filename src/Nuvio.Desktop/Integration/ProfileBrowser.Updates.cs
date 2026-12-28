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
    internal event Action<bool>? UpdatesRequested;
    internal event Action? NoticeDismissed;
    private void OpenUpdates(object sender, RoutedEventArgs args) => UpdatesRequested?.Invoke(false);
    private void StartUpdate(object sender, RoutedEventArgs args) => UpdatesRequested?.Invoke(true);
    private void CloseNotice(object sender, RoutedEventArgs args) => NoticeDismissed?.Invoke();

    private DesktopUpdate? bannerRelease;

    private void FitReleaseLabel(object sender, SizeChangedEventArgs args) => SetReleaseLabel(args.NewSize.Width);

    private void SetReleaseLabel(double width)
    {
        // Keep the version readable in compact windows. The dialog always includes the size.
        ReleaseLabel.Text = bannerRelease == null ? "" : width < 220 ? bannerRelease.Tag :
            $"{bannerRelease.Tag} • {bannerRelease.SizeBytes / 1048576d:N1} MiB";
    }

    internal void ShowUpdateNotice(DesktopUpdate? update)
    {
        var text = UiStrings.Current[update == null ? LabelKey.ComposeSettingsRootCheckUpdatesTitle : LabelKey.UpdatesTitleAvailable];
        UpdatesLink.Text = update == null ? text : $"{text} · {update.Version}";
        UpdateDot.Visibility = update == null ? Visibility.Collapsed : Visibility.Visible;
        var reveal = update != null && ReleaseBanner.Visibility == Visibility.Collapsed;
        ReleaseBanner.Visibility = UpdateDot.Visibility;
        ReleaseInfo.IsEnabled = !string.IsNullOrWhiteSpace(update?.Notes);
        bannerRelease = update;
        SetReleaseLabel(ReleaseLabel.ActualWidth);
        if (reveal) DesktopMotion.Reveal(ReleaseBanner, offsetY: -4);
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
        home.NoticeDismissed += () =>
        {
            if (cancelled || center.Notice is not { } notice) return;
            try { center.Save(center.Preferences with { IgnoredTag = notice.Tag }); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                model.Error = UiStrings.Current[LabelKey.WindowsUpdatePreferencesFailed];
            }
        };
        home.UpdatesRequested += download => RunAsync(async () =>
        {
            using var dialog = new UpdatesDialog(center, allowInstall, download) { XamlRoot = screen.XamlRoot };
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
