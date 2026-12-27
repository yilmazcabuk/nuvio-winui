using System.Runtime.InteropServices;
using System.Text;
using Microsoft.UI.Xaml;
using Nuvio.Windows.Integration;

namespace Nuvio.Desktop;

// A private desktop has no Explorer notification area. Substitute only its availability.
// All client UI, WM_CLOSE handling, activation and shutdown use the original implementation.
public partial class App : Microsoft.UI.Xaml.Application
{
    private MainWindow? window;
    private DesktopInstance? owner;

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var id = Environment.GetEnvironmentVariable("NUVIO_TEST_PROFILE");
        var name = new StringBuilder(128);
        if (Environment.GetCommandLineArgs() is not [_, "--guest"] ||
            Environment.GetEnvironmentVariable("NUVIO_PROBE_MODE") != "Tray" ||
            !Guid.TryParseExact(id, "N", out _) ||
            !GetUserObjectInformationW(GetThreadDesktop(GetCurrentThreadId()), 2, name, name.Capacity * 2, out _) ||
            name.ToString() != "NuvioActivation-" + id)
        {
            Environment.ExitCode = 1;
            Exit();
            return;
        }

        var root = DesktopServices.ProfileRoot();
        var dispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        if (DesktopInstance.Start(root, null, [], incoming => dispatcher.TryEnqueue(() => window?.ActivateLinks(incoming)),
            out owner) != LaunchStatus.Primary)
        {
            Environment.ExitCode = 1;
            Exit();
            return;
        }
        window = new MainWindow(root, new LocalDiagnostics(root, TimeProvider.System), sandbox: true);
        window.AttachPrivateTray();
        window.Closed += (_, _) => owner?.Dispose();
        window.Activate();
    }

    [DllImport("user32.dll")] private static extern nint GetThreadDesktop(uint thread);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool GetUserObjectInformationW(nint desktop, int index, StringBuilder data, int size, out int needed);
}

public sealed partial class MainWindow
{
    internal void AttachPrivateTray()
    {
        if (!sandbox || tray != null || !preferences.Load().CloseToTray)
            throw new InvalidOperationException("Expected an isolated profile with close-to-tray enabled.");
        tray = new NotificationArea();
    }

    private sealed class NotificationArea : ITrayIcon
    {
        private int closeRequests;
        public bool Installed => closeRequests < 2;
        public bool CanHide() => ++closeRequests == 1;
        public void Update(PlaybackActivity activity) { }
        public void Dispose()
        {
            if (closeRequests != 2) Environment.ExitCode = 1;
        }
    }
}
