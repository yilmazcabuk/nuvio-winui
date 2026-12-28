using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Localization;
using Nuvio.Domain.Updates;

namespace Nuvio.Desktop.Home;

public sealed partial class ProfileButton : Button
{
    internal ProfileButton(HomeView home, HomeViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        TopSettings.Click += home.Settings;
        CalendarLink.Click += home.OpenCalendar;
        DownloadsLink.Click += home.OpenDownloads;
        PluginsLink.Click += home.OpenPlugins;
        ServersLink.Click += home.OpenServers;
        CloudLink.Click += home.OpenCloud;
        PartyLink.Click += home.OpenParty;
        UpdatesLink.Click += home.OpenUpdates;
        WindowsLink.Click += home.OpenWindows;
        SwitchProfile.Click += home.Switch;
        SignOut.Click += home.SignOut;
    }

    internal void EnableParty() => PartyLink.Visibility = Visibility.Visible;

    internal void SetPage(object? page)
    {
        CalendarLink.IsEnabled = page is not Calendar.CalendarView;
        DownloadsLink.IsEnabled = page is not Downloads.DownloadsView;
        ServersLink.IsEnabled = page is not Servers.ServersView;
        CloudLink.IsEnabled = page is not Cloud.CloudView;
    }

    internal void ShowUpdateNotice(DesktopUpdate? update)
    {
        var text = UiStrings.Current[update == null ? LabelKey.ComposeSettingsRootCheckUpdatesTitle : LabelKey.UpdatesTitleAvailable];
        UpdatesLink.Text = update == null ? text : $"{text} · {update.Version}";
        UpdateDot.Visibility = update == null ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetItemStatus(this, update == null ? "" : UpdatesLink.Text);
    }
}
