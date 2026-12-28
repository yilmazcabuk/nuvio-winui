using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    internal event Action? WindowsRequested;
    internal void OpenWindows(object sender, RoutedEventArgs args) => WindowsRequested?.Invoke();
}

internal sealed partial class ProfileBrowser
{
    internal void RegisterWindowsDialog(Func<ContentDialog> create)
    {
        home.WindowsRequested += () => RunAsync(async () =>
        {
            var dialog = create();
            dialog.XamlRoot = screen.XamlRoot;
            home.SetCovered(true);
            try { await home.ShowProfileDialogAsync(dialog); }
            finally { if (!cancelled && CurrentPage == null) home.SetCovered(false); }
        });
    }
}
