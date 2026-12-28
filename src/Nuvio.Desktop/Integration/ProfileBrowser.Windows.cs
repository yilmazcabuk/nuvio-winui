using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    internal event Action? WindowsRequested;
    internal Func<string?, Task>? WindowsFromSettings { get; set; }
    internal void OpenWindows(object sender, RoutedEventArgs args) => WindowsRequested?.Invoke();
}

internal sealed partial class ProfileBrowser
{
    internal void RegisterWindowsDialog(Func<ContentDialog> create)
    {
        home.WindowsRequested += () => RunAsync(() => ShowAsync(null));
        home.WindowsFromSettings = target => RunCommandAsync(() => ShowAsync(target));

        async Task ShowAsync(string? target)
        {
            var dialog = create();
            dialog.XamlRoot = screen.XamlRoot;
            FocusSetting(dialog, target);
            home.SetCovered(true);
            try { await home.ShowProfileDialogAsync(dialog); }
            finally { if (!cancelled && CurrentPage == null) home.SetCovered(false); }
        }
    }

    private static void FocusSetting(ContentDialog dialog, string? target)
    {
        if (target == null) return;
        dialog.Opened += (_, _) =>
        {
            var control = dialog.FindName(target) as Control;
            if (target == "ApplicationId" && control?.Visibility != Visibility.Visible)
                control = dialog.FindName("Discord") as Control;
            if (control?.Visibility != Visibility.Visible) return;
            if (control.IsEnabled) control.Focus(FocusState.Keyboard);
            control.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
        };
    }
}
