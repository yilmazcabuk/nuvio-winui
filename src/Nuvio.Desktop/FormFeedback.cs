using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Nuvio.Desktop;

internal static class FormFeedback
{
    // Give bindings and visibility a chance to settle before querying the live-region peer.
    public static void Announce(TextBlock status)
    {
        if (!AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged)) return;
        status.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (status.IsLoaded && status.Visibility == Visibility.Visible && status.Text.Length != 0)
                FrameworkElementAutomationPeer.CreatePeerForElement(status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        });
    }
}
