using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Nuvio.Desktop;

/// <summary>Preserve native state changes while respecting both motion preferences.</summary>
public sealed partial class MotionStateManager : VisualStateManager
{
    protected override bool GoToStateCore(Control control, FrameworkElement templateRoot,
        string stateName, VisualStateGroup group, VisualState state, bool useTransitions) =>
        base.GoToStateCore(control, templateRoot, stateName, group, state, useTransitions && DesktopMotion.Enabled);
}
