using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Nuvio.Desktop;

/// <summary>Preserve native state changes while respecting both motion preferences.</summary>
public sealed partial class MotionStateManager : VisualStateManager
{
    private static readonly DependencyProperty ReducedProperty = DependencyProperty.RegisterAttached(
        "Reduced", typeof(bool), typeof(MotionStateManager), new PropertyMetadata(false));

    internal static void SetReduced(Control owner, bool reduced) => owner.SetValue(ReducedProperty, reduced);

    private static bool IsReduced(Control control)
    {
        if (!DesktopMotion.EffectsEnabled) return true;
        for (DependencyObject? item = control; item != null; item = VisualTreeHelper.GetParent(item))
            if (item is Control && (bool)item.GetValue(ReducedProperty)) return true;
        return false;
    }

    protected override bool GoToStateCore(Control control, FrameworkElement templateRoot,
        string stateName, VisualStateGroup group, VisualState state, bool useTransitions)
    {
        var fixedState = stateName switch
        {
            "Pressed" => "StaticPressed",
            "PointerOver" when control is ToggleSwitch => "StaticPointerOver",
            _ => null
        };
        if ((useTransitions || fixedState != null) && IsReduced(control))
        {
            useTransitions = false;
            if (fixedState != null && group.States.FirstOrDefault(s => s.Name == fixedState) is { } flat)
                return base.GoToStateCore(control, templateRoot, flat.Name, group, flat, false);
        }
        return base.GoToStateCore(control, templateRoot, stateName, group, state, useTransitions);
    }
}
