using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Nuvio.Desktop.Settings;

namespace Nuvio.Desktop;

internal static class SearchField
{
    // Keep the caret, native Clear button and caption drag regions stationary.
    internal static void TrackFocus(TextBox editor, Border halo, FontIcon icon)
    {
        editor.Loaded += StyleClearButton;
        editor.GotFocus += Update;
        editor.LostFocus += Update;

        void Update(object sender, RoutedEventArgs args)
        {
            var accent = ((TextBox)sender).FocusState != FocusState.Unfocused && !ProfileAppearance.Contrast.HighContrast;
            var animate = DesktopMotion.Enabled && !ProfileAppearance.Contrast.HighContrast;
            var duration = TimeSpan.FromMilliseconds(DesktopMotion.Fast);
            halo.OpacityTransition = animate ? new ScalarTransition { Duration = duration } : null;
            halo.Opacity = accent ? 1 : 0;
            icon.Foreground = (Brush)App.Current.Resources[accent ? "CinematicAccent" : "SecondaryText"];
            icon.ScaleTransition = animate ? new Vector3Transition { Duration = duration } : null;
            icon.CenterPoint = new(icon.ActualSize / 2, 0);
            icon.Scale = animate && accent ? new(1.08f, 1.08f, 1) : Vector3.One;
        }
    }

    private static void StyleClearButton(object sender, RoutedEventArgs args)
    {
        // Replace only the visuals. TextBox owns visibility, focus, IME and clearing the query.
        if (sender is TextBox { Parent: FrameworkElement host } editor &&
            DialogPresentation.Part(editor, "DeleteButton") is Button clear &&
            host.Resources.TryGetValue("SearchClearTemplate", out var template))
            clear.Template = (ControlTemplate)template;
    }
}
