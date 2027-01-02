using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Settings;

// Bind the template and its frame to the same radii. Existing cards and recycled
// items then update together without rebuilding the feed or touching focus.
public sealed class ProfileChrome : DependencyObject, INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    private CornerStyle corners;
    public CornerRadius SplitPillCorner => Radius(20);
    public CornerRadius HeroCorner => Radius(24);
    public CornerRadius SplitGroupCorner => Radius(26);
    public CornerRadius ActionCorner => Radius(20);
    public CornerRadius IconCorner => Radius(20);
    public CornerRadius PanelCorner => Radius(20, true);
    public CornerRadius MediaCorner => Radius(16, true);
    public CornerRadius UtilityCorner => Radius(10, true);
    public CornerRadius UtilityOverlayCorner => Radius(12, true);

    private CornerRadius Radius(double standard, bool card = false) =>
        new(RadiusFor(corners, standard, card));

    internal static double RadiusFor(CornerStyle style, double standard, bool card) => style switch
    {
        CornerStyle.Sharp => 0,
        CornerStyle.Slight => Math.Min(standard, 5),
        CornerStyle.Rounded => Math.Min(standard, 12),
        CornerStyle.Pill when card => standard * 1.6,
        _ => standard
    };

    internal void Update(CornerStyle value)
    {
        if (corners == value) return;
        corners = value;
        PropertyChanged?.Invoke(this, new(string.Empty));
    }

    public static readonly DependencyProperty RoleProperty = DependencyProperty.RegisterAttached(
        "Role", typeof(string), typeof(ProfileChrome), new PropertyMetadata(null, RoleChanged));

    public static string GetRole(DependencyObject target) => (string)target.GetValue(RoleProperty);
    public static void SetRole(DependencyObject target, string value) => target.SetValue(RoleProperty, value);

    // WinUI style setters cannot contain a Binding. Install it on the element
    // itself, while respecting local radii (e.g. circular play buttons).
    private static void RoleChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is not FrameworkElement element || args.NewValue is not string role) return;
        var property = sender switch
        {
            Control => Control.CornerRadiusProperty,
            Grid => Grid.CornerRadiusProperty,
            Border => Border.CornerRadiusProperty,
            StackPanel => StackPanel.CornerRadiusProperty,
            _ => null
        };
        if (property == null || (args.OldValue == null && element.ReadLocalValue(property) != DependencyProperty.UnsetValue)) return;
        element.SetBinding(property, new Binding
        {
            Source = App.Current.Resources["ProfileChrome"], Path = new PropertyPath(role), Mode = BindingMode.OneWay
        });
    }
}
