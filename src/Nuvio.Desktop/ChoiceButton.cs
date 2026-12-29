using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Localization;

namespace Nuvio.Desktop;

/// <summary>An invokable navigation choice whose selection belongs to its page.</summary>
public sealed class ChoiceButton : Button
{
    internal string Label { get; private set; } = "";
    internal bool Selected { get; private set; }

    internal void SetFilterPill(bool selected, string label)
    {
        Content = label;
        SetSelection(selected, label);
        Background = (Brush)App.Current.Resources[selected ? "CinematicAccent" : "FieldSurface"];
        Foreground = (Brush)App.Current.Resources[selected ? "CinematicInk" : "PrimaryText"];
    }

    internal void SetSelection(bool selected, string label)
    {
        if (Label == label && Selected == selected) return;
        Label = label;
        AutomationProperties.SetName(this, selected ? UiStrings.Current.Format(LabelKey.WindowsSelected, label) : label);
        if (Selected == selected) return;
        Selected = selected;
        if (FrameworkElementAutomationPeer.FromElement(this) is not ChoicePeer peer) return;
        peer.RaisePropertyChangedEvent(SelectionItemPatternIdentifiers.IsSelectedProperty, !selected, selected);
        if (selected) peer.RaiseAutomationEvent(AutomationEvents.SelectionItemPatternOnElementSelected);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new ChoicePeer(this);

    private sealed class ChoicePeer(ChoiceButton button) : ButtonAutomationPeer(button), ISelectionItemProvider
    {
        protected override object GetPatternCore(PatternInterface pattern) =>
            pattern == PatternInterface.SelectionItem ? this : base.GetPatternCore(pattern);

        public bool IsSelected => button.Selected;
        public IRawElementProviderSimple? SelectionContainer => null;
        public void Select()
        {
            if (!IsSelected) ((IInvokeProvider)this).Invoke();
        }
        public void AddToSelection() => Select();
        public void RemoveFromSelection()
        {
            if (IsSelected) throw new InvalidOperationException("A selection is required.");
        }
    }
}
