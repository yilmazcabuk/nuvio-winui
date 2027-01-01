using Nuvio.Desktop.Settings;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    internal Func<DeviceSettings>? DeviceSettings { get; set; }
}

internal sealed partial class ProfileBrowser
{
    internal void RegisterWindowsSettings(Func<DeviceSettings> create) => home.DeviceSettings = create;
}
