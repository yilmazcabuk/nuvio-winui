using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Localization;
using Nuvio.Application.Updates;
using Nuvio.Desktop.Integration;
using Nuvio.Domain.Updates;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    internal event Action<bool>? UpdatesRequested;
    internal Func<UpdatesPanel>? CreateUpdates { get; set; }
    internal Func<DesktopUpdate, IVerifiedUpdate, Task>? InstallFromSettings { get; set; }
    internal event Action? NoticeDismissed;
    internal void OpenUpdates(object sender, RoutedEventArgs args) => UpdatesRequested?.Invoke(false);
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
        Avatar.ShowUpdateNotice(update);
        var reveal = update != null && ReleaseBanner.Visibility == Visibility.Collapsed;
        ReleaseBanner.Visibility = update == null ? Visibility.Collapsed : Visibility.Visible;
        LayoutNavigation();
        ReleaseInfo.IsEnabled = !string.IsNullOrWhiteSpace(update?.Notes);
        bannerRelease = update;
        SetReleaseLabel(ReleaseLabel.ActualWidth);
        if (reveal) DesktopMotion.Reveal(ReleaseBanner, offsetY: -4);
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
        home.CreateUpdates = () => new UpdatesPanel(center, allowInstall, inline: true);
        if (allowInstall)
            home.InstallFromSettings = (release, package) => RunCommandAsync(() => install(release, package));
        home.UpdatesRequested += download => RunAsync(() => ShowAsync(download));

        async Task ShowAsync(bool download)
        {
            using var dialog = new UpdatesDialog(center, allowInstall, download) { XamlRoot = screen.XamlRoot };
            home.SetCovered(true);
            try
            {
                if (await home.ShowProfileDialogAsync(dialog) == ContentDialogResult.Primary &&
                    !cancelled && allowInstall && dialog.Release is { } release && dialog.Package is { } package)
                    await install(release, package);
            }
            finally { if (!cancelled && CurrentPage == null) home.SetCovered(false); }
        }
    }
}
