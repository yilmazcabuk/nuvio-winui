using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace Nuvio.Desktop;

/// <summary>A button that expands a related group of controls in place.</summary>
public sealed class DisclosureButton : Button
{
    internal bool Expanded { get; private set; }

    internal void SetExpanded(bool value)
    {
        if (Expanded == value) return;
        Expanded = value;
        FrameworkElementAutomationPeer.FromElement(this)?.RaisePropertyChangedEvent(
            ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty,
            value ? ExpandCollapseState.Collapsed : ExpandCollapseState.Expanded,
            value ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new DisclosurePeer(this);

    private sealed class DisclosurePeer(DisclosureButton button) : ButtonAutomationPeer(button), IExpandCollapseProvider
    {
        protected override object GetPatternCore(PatternInterface pattern) =>
            pattern == PatternInterface.ExpandCollapse ? this : base.GetPatternCore(pattern);

        public ExpandCollapseState ExpandCollapseState => button.Expanded ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;
        public void Expand() { if (!button.Expanded) ((IInvokeProvider)this).Invoke(); }
        public void Collapse() { if (button.Expanded) ((IInvokeProvider)this).Invoke(); }
    }
}
