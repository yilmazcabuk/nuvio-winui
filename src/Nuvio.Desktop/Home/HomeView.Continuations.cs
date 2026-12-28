using System.Numerics;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    private static void ConfigureContinuationRow(GridView row)
    {
        // The item presenter includes the gutter. Give feedback on the rounded card alone.
        var clear = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        row.Resources.ThemeDictionaries["Dark"] = new ResourceDictionary
        {
            ["GridViewItemBackgroundPointerOver"] = clear,
            ["GridViewItemBackgroundPressed"] = clear,
            ["GridViewItemForegroundPointerOver"] = Microsoft.UI.Xaml.Application.Current.Resources["PrimaryText"]
        };
    }

    private void LiftContinuation(object sender, PointerRoutedEventArgs args)
    {
        if (args.Pointer.PointerDeviceType == PointerDeviceType.Touch || !preferences.AnimationsEnabled) return;
        var card = (FrameworkElement)sender;
        card.CenterPoint = new Vector3(card.ActualSize / 2, 0);
        card.ScaleTransition ??= new Vector3Transition { Duration = TimeSpan.FromMilliseconds(160) };
        card.Scale = new Vector3(1.045f, 1.045f, 1);
    }

    private void LowerContinuation(object sender, PointerRoutedEventArgs args)
    {
        var card = (FrameworkElement)sender;
        if (!preferences.AnimationsEnabled) card.ScaleTransition = null;
        card.Scale = Vector3.One;
    }

    private void ResetContinuation(object sender, RoutedEventArgs args)
    {
        var card = (FrameworkElement)sender;
        card.ScaleTransition = null;
        card.Scale = Vector3.One;
    }
}
