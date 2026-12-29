using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace Nuvio.Desktop;

public sealed partial class DesignGallery
{
    private async Task CheckSelectionAsync(Action<bool, string> check)
    {
        var checkedBox = DialogPresentation.Part(Black, "CheckedBox")!;
        var mixed = DialogPresentation.Part(Black, "MixedBox")!;
        var knob = DialogPresentation.Part(Track, "SwitchKnob")!;
        var track = DialogPresentation.Part(Track, "SwitchKnobBounds")!;
        var position = (TranslateTransform)knob.RenderTransform;
        var checkPeer = new CheckBoxAutomationPeer(Black);
        var switchPeer = new ToggleSwitchAutomationPeer(Track);
        check(checkPeer.GetName() == "Pure black" && switchPeer.GetName() == "Show progress" &&
            DialogPresentation.Part(Track, "SwitchThumb") is Thumb thumb && thumb.ActualWidth >= track.ActualWidth &&
            thumb.ActualHeight >= 40 && position.X == track.ActualWidth - knob.ActualWidth &&
            track.Opacity == 1 && checkedBox.Opacity == 0, "Native names, switch drag range and initial states");
        var reduced = DesktopMotion.Reduced;
        try
        {
            DesktopMotion.Reduced = true;
            ((IToggleProvider)checkPeer.GetPattern(PatternInterface.Toggle)).Toggle();
            ((IToggleProvider)switchPeer.GetPattern(PatternInterface.Toggle)).Toggle();
            await Task.Yield();
            check(Black.IsChecked == true && checkedBox.Opacity == 1 && !Track.IsOn && position.X == 0 &&
                track.Opacity == 0, "Automation toggles both controls immediately with reduced motion");
            CheckHover(Black, "Checked box", check);
            CheckHover(Track, "Off switch", check);
            Black.IsThreeState = true;
            Black.IsChecked = null;
            CheckHover(Black, "Mixed box", check);
            Black.IsEnabled = Track.IsEnabled = false;
            // IsEnabled propagates to the template on the next layout pass.
            await Task.Delay(150);
            check(mixed.Opacity == 1 && checkedBox.Opacity == 0,
                "Disabled checkbox preserves its indeterminate state");
            check(DialogPresentation.Part(Black, "CheckSurface")!.Opacity < 1 &&
                DialogPresentation.Part(Track, "SwitchSurface")!.Opacity < 1,
                "Disabled controls show reduced emphasis");
            Black.IsEnabled = Track.IsEnabled = true;
            DesktopMotion.Reduced = reduced;
            Black.IsChecked = true;
            Track.IsOn = true;
            await Task.Delay(300);
            check(track.Opacity == 1 && position.X == track.ActualWidth - knob.ActualWidth &&
                checkedBox.Opacity == 1 && mixed.Opacity == 0,
                "Switch and checkbox reach their final state after transitions");
        }
        finally
        {
            DesktopMotion.Reduced = true;
            Black.IsEnabled = Track.IsEnabled = true;
            Black.IsChecked = false;
            Black.IsThreeState = false;
            Track.IsOn = true;
            ChangeTheme(this, new());
            DesktopMotion.Reduced = reduced;
        }
    }
}
