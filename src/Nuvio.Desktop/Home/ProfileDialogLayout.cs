using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Nuvio.Desktop.Home;

/// <summary>The profile editors use the same logical sizing as Settings, including on high-DPI displays.</summary>
internal static class ProfileDialogLayout
{
    public static void Apply(ContentDialog dialog, FrameworkElement body)
    {
        if (Nuvio.Application.Localization.UiStrings.Current.IsRightToLeft)
            dialog.FlowDirection = FlowDirection.RightToLeft;
        // Follow the profile's live brushes. High contrast keeps the Windows control palette.
        var palette = Microsoft.UI.Xaml.Application.Current.Resources;
        var dark = new ResourceDictionary { ["ComboBoxItemPillFillBrush"] = palette["Accent"] };
        foreach (var state in new[] { "", "PointerOver", "Pressed" })
        {
            dark["CheckBoxCheckBackgroundFillChecked" + state] = palette["Accent"];
            dark["CheckBoxCheckBackgroundStrokeChecked" + state] = palette["Accent"];
            dark["CheckBoxCheckGlyphForegroundChecked" + state] = palette["AccentForeground"];
        }
        dialog.Resources.ThemeDictionaries["Dark"] = dark;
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
            body.Width = Math.Clamp(root.Size.Width - 96, 248, 1040);
            var caption = (TitleBarLayout)palette["TitleBarLayout"];
            body.MaxHeight = Math.Max(root.Size.Height - caption.Inset.Top - 210, 64);
        }
    }
}
