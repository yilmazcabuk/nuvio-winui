using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Nuvio.Desktop.Home;

/// <summary>Keep single-column editors readable and let short forms size to their content.</summary>
internal static class ProfileDialogLayout
{
    public static void Apply(ContentDialog dialog, FrameworkElement body, double maxWidth = 520)
    {
        if (Nuvio.Application.Localization.UiStrings.Current.IsRightToLeft)
            dialog.FlowDirection = FlowDirection.RightToLeft;
        // Body widths exclude the dialog padding and its one-pixel border on each side.
        const double chrome = 42;
        var caption = (TitleBarLayout)App.Current.Resources["TitleBarLayout"];
        dialog.Resources["ContentDialogMinWidth"] = 0d;
        dialog.Resources["ContentDialogMinHeight"] = 0d;
        dialog.Resources["ContentDialogMaxWidth"] = maxWidth + chrome;
        dialog.Resources["ContentDialogMaxHeight"] = 760d;
        dialog.Resources["ContentDialogPadding"] = new Thickness(20, 16, 20, 8);
        dialog.Opened += (_, _) =>
        {
            dialog.XamlRoot.Changed += Resize;
            caption.PropertyChanged += CaptionChanged;
            Resize(dialog.XamlRoot, null);
        };
        dialog.Closed += (_, _) =>
        {
            dialog.XamlRoot.Changed -= Resize;
            caption.PropertyChanged -= CaptionChanged;
        };

        void CaptionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(TitleBarLayout.Inset)) Resize(dialog.XamlRoot, null);
        }

        void Resize(XamlRoot root, XamlRootChangedEventArgs? args)
        {
            body.Width = Math.Clamp(root.Size.Width - chrome - 32, 0, maxWidth);
            body.MaxHeight = Math.Clamp(root.Size.Height - caption.Inset.Top - 186, 64, 560);
        }
    }
}
