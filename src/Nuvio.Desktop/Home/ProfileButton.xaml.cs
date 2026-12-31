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
        SwitchProfile.Click += home.Switch;
        CalendarLink.Click += home.OpenCalendar;
        DownloadsLink.Click += home.OpenDownloads;
        CloudLink.Click += home.OpenCloud;
        PartyLink.Click += home.OpenParty;
        UpdatesLink.Click += home.OpenUpdates;
        Flyout.Opening += (_, _) => SettingsLink.Visibility = home.HasSettingsButton ? Visibility.Collapsed : Visibility.Visible;
        SettingsLink.Click += home.Settings;
        SignOut.Click += home.SignOut;
    }

    internal void EnableParty() => PartyLink.Visibility = Visibility.Visible;

    internal void SetPage(object? page)
    {
        CalendarLink.IsEnabled = page is not Calendar.CalendarView;
        DownloadsLink.IsEnabled = page is not Downloads.DownloadsView;
        CloudLink.IsEnabled = page is not Cloud.CloudView;
    }

    internal void ShowUpdateNotice(DesktopUpdate? update)
    {
        UpdatesLink.Text = update == null ? "" : $"{UiStrings.Current[LabelKey.UpdatesTitleAvailable]} · {update.Version}";
        UpdatesLink.Visibility = UpdateDot.Visibility = update == null ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetItemStatus(this, UpdatesLink.Text);
    }
}
