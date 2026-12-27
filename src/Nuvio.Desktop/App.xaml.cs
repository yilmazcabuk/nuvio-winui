using Microsoft.UI.Xaml;
using Nuvio.Windows.Integration;

namespace Nuvio.Desktop;

public partial class App : Microsoft.UI.Xaml.Application
{
    private MainWindow? window;
    private DesktopInstance? owner;

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var root = DesktopServices.ProfileRoot();
        var dispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        var command = Environment.GetCommandLineArgs().Skip(1).ToArray();
        AppLink[] links = command.Length is > 0 and <= 8 && command.All(arg => arg.Contains("://", StringComparison.Ordinal))
            ? command.Select(AppLink.Parse).OfType<AppLink>().ToArray() : [];
        bool sandbox = Environment.GetEnvironmentVariable("NUVIO_TEST_PROFILE") != null;
        var result = DesktopInstance.Start(root, DesktopInstance.LegacyDirectory(sandbox), links,
            incoming => dispatcher.TryEnqueue(() => window?.ActivateLinks(incoming)), out owner);
        if (result != LaunchStatus.Primary)
        {
            if (result == LaunchStatus.Blocked) Environment.ExitCode = 1;
            Exit();
            return;
        }
        var diagnostics = new LocalDiagnostics(root, TimeProvider.System);
        UnhandledException += (_, failure) => diagnostics.Record(FailureSource.Xaml, failure.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, failure) =>
            diagnostics.Record(FailureSource.Process, failure.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, failure) =>
            diagnostics.Record(FailureSource.BackgroundTask, failure.Exception);
        window = new MainWindow(root, diagnostics, sandbox);
        window.Closed += (_, _) => owner?.Dispose();
        window.Activate();
        window.AcceptLinks(links);
    }
}
