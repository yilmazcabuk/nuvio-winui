using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Nuvio.Desktop;

// WinUI squares the popup when it opens over the selected item. Round the native border
// after placement, keeping the built-in scrolling, text search and keyboard handling.
public sealed partial class ChoicePopup : DependencyObject
{
    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.RegisterAttached(
        "CornerRadius", typeof(CornerRadius), typeof(ChoicePopup), new PropertyMetadata(default(CornerRadius), RadiusChanged));

    public static CornerRadius GetCornerRadius(ComboBox picker) => (CornerRadius)picker.GetValue(CornerRadiusProperty);
    public static void SetCornerRadius(ComboBox picker, CornerRadius value) => picker.SetValue(CornerRadiusProperty, value);

    private static void RadiusChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var picker = (ComboBox)sender;
        picker.DropDownOpened -= ApplyRadius;
        if (!default(CornerRadius).Equals(args.NewValue)) picker.DropDownOpened += ApplyRadius;
    }

    private static void ApplyRadius(object? sender, object args)
    {
        if (sender is ComboBox picker && DialogPresentation.Part(picker, "Popup") is Popup { Child: { } content } &&
            DialogPresentation.Part(content, "PopupBorder") is Border border)
            border.CornerRadius = GetCornerRadius(picker);
    }
}
