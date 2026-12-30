using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Nuvio.Desktop.Home;

/// <summary>The profile editors use the same logical sizing as Settings, including on high-DPI displays.</summary>
internal static class ProfileDialogLayout
{
    public static void Apply(ContentDialog dialog, FrameworkElement body, double maxWidth = 1040)
    {
        if (Nuvio.Application.Localization.UiStrings.Current.IsRightToLeft)
            dialog.FlowDirection = FlowDirection.RightToLeft;
        dialog.Resources["ContentDialogMinWidth"] = 280d;
        dialog.Resources["ContentDialogMaxWidth"] = 4096d;
        dialog.Resources["ContentDialogMaxHeight"] = 4096d;
        dialog.Resources["ContentDialogPadding"] = new Thickness(20, 16, 20, 8);
        dialog.Opened += (_, _) =>
        {
            dialog.XamlRoot.Changed += Resize;
            Resize(dialog.XamlRoot, null);
        };
        dialog.Closed += (_, _) => dialog.XamlRoot.Changed -= Resize;

        void Resize(XamlRoot root, XamlRootChangedEventArgs? args)
        {
            body.Width = Math.Clamp(root.Size.Width - 96, 248, maxWidth);
            var caption = (TitleBarLayout)App.Current.Resources["TitleBarLayout"];
            body.MaxHeight = Math.Max(root.Size.Height - caption.Inset.Top - 210, 64);
        }
    }
}
