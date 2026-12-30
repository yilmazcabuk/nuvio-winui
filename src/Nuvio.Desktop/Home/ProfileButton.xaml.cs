using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Localization;
using Nuvio.Domain.Updates;

namespace Nuvio.Desktop.Home;

public sealed partial class ProfileButton : Button
{
    private readonly MenuFlyoutItem serversLink;
    private readonly MenuFlyoutItem cloudLink;

    internal ProfileButton(HomeView home, HomeViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        TopSettings.Click += home.Settings;
        WindowsLink.Click += home.OpenWindows;
        UpdatesLink.Click += home.OpenUpdates;
        CalendarLink.Click += home.OpenCalendar;
        DownloadsLink.Click += home.OpenDownloads;
        PartyLink.Click += home.OpenParty;
        (serversLink, cloudLink) = home.AttachSources(Sources);
        SwitchProfile.Click += home.Switch;
        SignOut.Click += home.SignOut;
    }

    internal void EnableParty() => PartyLink.Visibility = Visibility.Visible;

    internal void SetPage(object? page)
    {
        CalendarLink.IsEnabled = page is not Calendar.CalendarView;
        DownloadsLink.IsEnabled = page is not Downloads.DownloadsView;
        serversLink.IsEnabled = page is not Servers.ServersView;
        cloudLink.IsEnabled = page is not Cloud.CloudView;
    }

    internal void ShowUpdateNotice(DesktopUpdate? update)
    {
        var text = UiStrings.Current[update == null ? LabelKey.ComposeSettingsRootCheckUpdatesTitle : LabelKey.UpdatesTitleAvailable];
        UpdatesLink.Text = update == null ? text : $"{text} · {update.Version}";
        UpdateDot.Visibility = update == null ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetItemStatus(this, update == null ? "" : UpdatesLink.Text);
    }
}
