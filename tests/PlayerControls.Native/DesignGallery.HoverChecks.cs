using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace Nuvio.Desktop;

public sealed partial class DesignGallery
{
    internal static void CheckHovers(FrameworkElement root, string scope, List<string> results) =>
        CheckHovers(root, scope, (ok, message) =>
        {
            if (!ok) throw new InvalidOperationException(message);
            results.Add(message);
        });

    // Exercise realized WinUI templates without moving the user's pointer or firing commands.
    internal static void CheckHovers(FrameworkElement root, string scope, Action<bool, string> check)
    {
        root.UpdateLayout();
        var controls = HoverTargets(root).ToArray();
        check(controls.Length > 0, $"{scope} has enabled hover targets");
        foreach (var control in controls)
        {
            var name = string.IsNullOrEmpty(control.Name) ? control.GetType().Name : control.Name;
            CheckHover(control, $"{scope} {name}", check);
        }
    }

    internal static IEnumerable<Control> HoverTargets(DependencyObject root)
    {
        if (root is UIElement { Visibility: Visibility.Collapsed } or Control { IsEnabled: false } or
            ScrollBar or Button { Name: "DialogBackdrop" }) yield break;
        // Stop at the user-facing control. Template parts like a switch's thumb have their own states.
        if (root is Button or HyperlinkButton or CheckBox or ToggleSwitch or ComboBox or TextBox or PasswordBox)
        {
            var target = (Control)root;
            if (target is { XamlRoot: not null, ActualWidth: > 0, ActualHeight: > 0 })
                yield return target;
            yield break;
        }
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var target in HoverTargets(VisualTreeHelper.GetChild(root, i))) yield return target;
    }

    internal static void CheckHover(Control control, string label, Action<bool, string> check)
    {
        var prefix = control switch
        {
            CheckBox { IsChecked: true } => "Checked",
            CheckBox { IsChecked: false } => "Unchecked",
            CheckBox => "Indeterminate",
            _ => ""
        };
        var size = control.ActualSize;
        var origin = control.TransformToVisual(null).TransformPoint(default);
        var response = HoverResponse(control);
        foreach (var over in new[] { true, false })
        {
            var state = prefix + (over ? "PointerOver" : "Normal");
            var entered = VisualStateManager.GoToState(control, state, false);
            control.UpdateLayout();
            check(entered && control.IsEnabled && size.X > 0 && size.Y > 0 && control.ActualSize == size &&
                  control.TransformToVisual(null).TransformPoint(default).Equals(origin) && response(over),
                $"{label} {state} preserves bounds and content");
        }
    }

    private static Func<bool, bool> HoverResponse(Control control)
    {
        FrameworkElement Part(string name) => DialogPresentation.Part(control, name)
            ?? throw new InvalidOperationException($"Missing {name} in {control.Name}");
        switch (control)
        {
            case Button button when DialogPresentation.Part(button, "Wash") is Grid wash:
                var face = (Border)Part("Face");
                var highlight = (Border)Part("Highlight");
                var presenter = (ContentPresenter)Part("ContentPresenter");
                // A command can still be animating out of Disabled when it first accepts input.
                // Both hover and idle must resolve to the enabled button's actual brushes.
                var selected = (button as ChoiceButton)?.Selected;
                return over => wash.Opacity == (over ? 1 : 0) && !wash.IsHitTestVisible &&
                    wash.ActualSize == face.ActualSize && highlight.CornerRadius == face.CornerRadius &&
                    face.Background == button.Background && presenter.Foreground == button.Foreground &&
                    (button as ChoiceButton)?.Selected == selected;
            case Button clear when DialogPresentation.Part(clear, "ClearSurface") is Border circle:
                return over => circle.Opacity == (over ? 1 : 0) && circle.ActualWidth == circle.ActualHeight &&
                    circle.ActualWidth > 0 && circle.ActualWidth < Math.Min(clear.ActualWidth, clear.ActualHeight);
            case ButtonBase action when action is Button or HyperlinkButton:
                var content = action.Content;
                return _ => Equals(action.Content, content);
            case CheckBox box:
                var value = box.IsChecked;
                if (DialogPresentation.Part(box, "Hover") is not { } rim)
                    return _ => box.IsChecked == value;
                var mark = Part("CheckedBox");
                var mixed = Part("MixedBox");
                return over => box.IsChecked == value && rim.Opacity == (over ? .5 : 0) &&
                    mark.Opacity == (value == true ? 1 : 0) && mixed.Opacity == (value == null ? 1 : 0);
            case ToggleSwitch toggle:
                var on = toggle.IsOn;
                if (DialogPresentation.Part(toggle, "SwitchKnobOn")?.Parent is not Grid { RenderTransform: ScaleTransform shape })
                    return _ => toggle.IsOn == on;
                var position = (TranslateTransform)Part("SwitchKnob").RenderTransform;
                var outline = Part("SwitchOutline");
                var x = position.X;
                return over => toggle.IsOn == on && position.X == x && shape.ScaleX == shape.ScaleY &&
                    (over && DesktopMotion.EffectsEnabled ? shape.ScaleX > 1 :
                        shape.ScaleX == 1 && (outline.Opacity > 0) == over);
            case ComboBox choice:
                var selection = choice.SelectedIndex;
                return _ => choice.SelectedIndex == selection && !choice.IsDropDownOpen;
            case TextBox editor:
                var text = editor.Text;
                return _ => editor.Text == text;
            case PasswordBox password:
                var mode = password.PasswordRevealMode;
                return _ => password.PasswordRevealMode == mode;
            default:
                return _ => true;
        }
    }
}
