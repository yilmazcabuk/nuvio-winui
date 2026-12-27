using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Cloud;
using Nuvio.Domain.Cloud;

namespace Nuvio.Desktop.Debrid;

public sealed partial class ConnectedServices : UserControl
{
    private bool updating;
    public event Action<CloudProvider>? AccountRequested;
    public event Action<bool, bool>? PreferencesChanged;
    public event Action? LearnRequested;

    public ConnectedServices() => InitializeComponent();

    public void Render(CloudListing listing)
    {
        updating = true;
        var connected = listing.Accounts.Count > 0;
        Guidance.Visibility = !connected ? Visibility.Visible : Visibility.Collapsed;
        LibraryInfo.Opacity = ResolveInfo.Opacity = connected ? 1 : 0.55;
        Library.IsEnabled = Resolver.IsEnabled = connected;
        Library.IsOn = listing.LibraryEnabled;
        Resolver.IsOn = listing.ResolvingEnabled;
        Status(Torbox, TorboxStatus, TorboxHint, CloudProvider.Torbox, listing);
        Status(Premiumize, PremiumizeStatus, PremiumizeHint, CloudProvider.Premiumize, listing);
        updating = false;
    }

    private static void Status(Button button, TextBlock status, TextBlock hint, CloudProvider provider, CloudListing listing)
    {
        var linked = listing.Accounts.Contains(provider);
        status.Text = linked ? "Connected" : "Not set";
        hint.Text = linked ? $"Disconnect your {provider} account." : $"Link your {provider} account in the browser.";
        AutomationProperties.SetName(button, (linked ? "Disconnect " : "Connect ") + provider);
    }

    private void Changed(object sender, RoutedEventArgs e)
    {
        if (!updating) PreferencesChanged?.Invoke(Library.IsOn, Resolver.IsOn);
    }

    private void Manage(object sender, RoutedEventArgs e) =>
        AccountRequested?.Invoke(ReferenceEquals(sender, Torbox) ? CloudProvider.Torbox : CloudProvider.Premiumize);

    private void Learn(object sender, RoutedEventArgs e) => LearnRequested?.Invoke();
}
