using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Nuvio.Desktop;

internal static class DialogPresentation
{
    private static readonly DependencyProperty OutsideProperty = DependencyProperty.RegisterAttached(
        "DismissedOutside", typeof(bool), typeof(ContentDialog), new PropertyMetadata(false));

    internal static bool DismissedOutside(this ContentDialog dialog) => (bool)dialog.GetValue(OutsideProperty);

    internal static async Task<ContentDialogResult> ShowDismissibleAsync(this ContentDialog dialog)
    {
        var caption = (TitleBarLayout)Microsoft.UI.Xaml.Application.Current.Resources["TitleBarLayout"];
        Button? backdrop = null;
        FrameworkElement? card = null;
        dialog.ClearValue(OutsideProperty);
        dialog.Opened += Opened;
        try { return await dialog.ShowAsync(); }
        finally
        {
            dialog.Opened -= Opened;
            caption.PropertyChanged -= CaptionChanged;
            if (caption.DialogSearch is { } search && ReferenceEquals(search.Page, dialog))
            {
                caption.SetDialogSearch(null);
                (search.Field.Parent as Panel)?.Children.Remove(search.Field);
            }
            if (backdrop != null)
            {
                backdrop.Click -= Dismiss;
                (backdrop.Parent as Panel)?.Children.Remove(backdrop);
            }
        }

        void Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
        {
            // Keep the dimmer edge to edge. Inset only the card, including when fullscreen changes.
            card = Part(dialog, "BackgroundElement");
            // WinUI can host its dimming rectangle in a separate popup. Capture taps on the
            // transparent space around this card, without reacting to events bubbled by its controls.
            if (card != null && VisualTreeHelper.GetParent(card) is Grid layout)
            {
                backdrop = new Button
                {
                    Name = "DialogBackdrop",
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Stretch,
                    IsTabStop = false,
                    AllowFocusOnInteraction = false,
                    // A fully transparent element is skipped by WinUI hit testing.
                    Opacity = 0.001
                };
                AutomationProperties.SetAccessibilityView(backdrop, AccessibilityView.Raw);
                backdrop.Click += Dismiss;
                layout.Children.Insert(0, backdrop);
                if (dialog is ITitleBarSearch page)
                {
                    var field = new TitleBarSearchBox();
                    layout.Children.Add(field);
                    caption.SetDialogSearch((field, page));
                }
            }
            caption.PropertyChanged += CaptionChanged;
            if (card != null) card.Margin = caption.Inset;
        }

        void CaptionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (card != null) card.Margin = caption.Inset;
        }

        void Dismiss(object sender, RoutedEventArgs args)
        {
            dialog.SetValue(OutsideProperty, true);
            dialog.Hide();
        }
    }

    internal static FrameworkElement? Part(DependencyObject root, string name)
    {
        if (root is FrameworkElement element && element.Name == name) return element;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (Part(VisualTreeHelper.GetChild(root, i), name) is { } match) return match;
        return null;
    }
}
