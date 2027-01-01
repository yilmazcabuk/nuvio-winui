using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Localization;
using Nuvio.Desktop.Artwork;

namespace Nuvio.Desktop;

internal static class DialogPresentation
{
    private static readonly DependencyProperty OutsideProperty = DependencyProperty.RegisterAttached(
        "DismissedOutside", typeof(bool), typeof(ContentDialog), new PropertyMetadata(false));

    internal static bool DismissedOutside(this ContentDialog dialog) => (bool)dialog.GetValue(OutsideProperty);

    internal static ContentDialog Prompt(XamlRoot root, string title, object content,
        string primary = "", string secondary = "", string? close = null)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            FlowDirection = UiStrings.Current.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            Style = DesignMetrics.Style("SystemSettingsDialog"),
            Title = new TextBlock { Style = DesignMetrics.Style("DialogHeading"), Text = title },
            Content = content,
            PrimaryButtonText = primary,
            SecondaryButtonText = secondary,
            CloseButtonText = close ?? UiStrings.Current[LabelKey.ActionCancel],
            DefaultButton = primary.Length == 0 ? ContentDialogButton.None : ContentDialogButton.Close
        };
        dialog.Resources["ContentDialogMaxWidth"] = secondary.Length == 0 ? 424d : 520d;
        dialog.Resources["ContentDialogMinWidth"] = 288d;
        AutomationProperties.SetName(dialog, title);
        return dialog;
    }

    internal static async Task<ContentDialogResult> ShowDismissibleAsync(this ContentDialog dialog)
    {
        var caption = (TitleBarLayout)Microsoft.UI.Xaml.Application.Current.Resources["TitleBarLayout"];
        Button? backdrop = null;
        FrameworkElement? card = null;
        ArtworkGlow? light = null;
        dialog.ClearValue(OutsideProperty);
        dialog.Opened += Opened;
        try { return await dialog.ShowAsync(); }
        finally
        {
            dialog.Opened -= Opened;
            dialog.LayoutUpdated -= AttachTemplate;
            caption.PropertyChanged -= CaptionChanged;
            DetachTemplate();
        }

        void DetachTemplate()
        {
            if (light?.Parent is Panel panel) panel.Children.Remove(light);
            light = null;
            if (caption.DialogSearch is { } search && ReferenceEquals(search.Page, dialog))
            {
                caption.SetDialogSearch(null);
                (search.Field.Parent as Panel)?.Children.Remove(search.Field);
            }
            if (backdrop != null)
            {
                backdrop.Click -= Dismiss;
                (backdrop.Parent as Panel)?.Children.Remove(backdrop);
                backdrop = null;
            }
        }

        void Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
        {
            caption.PropertyChanged += CaptionChanged;
            // Native prompts can finish applying their template after Opened.
            dialog.LayoutUpdated += AttachTemplate;
            AttachTemplate(null, null);
        }

        void AttachTemplate(object? sender, object? args)
        {
            if (card?.IsLoaded == true) return;
            var current = Part(dialog, "BackgroundElement");
            if (current == null || ReferenceEquals(current, card)) return;
            DetachTemplate();
            // Keep the dimmer edge to edge. Inset only the card, including when fullscreen changes.
            card = current;
            // Keep the light inside the rounded dialog and behind the form and footer.
            var surface = card as Grid ?? (card as Border)?.Child as Grid;
            if (surface != null)
            {
                var padding = surface.Padding;
                var inset = (card as Border)?.Padding ?? default;
                light = new ArtworkGlow
                {
                    Name = "DialogGlow",
                    Margin = new Thickness(-padding.Left - inset.Left, -padding.Top - inset.Top,
                        -padding.Right - inset.Right, -padding.Bottom - inset.Bottom),
                    CornerRadius = dialog.CornerRadius,
                    Area = dialog is Home.CollectionDialog ? AmbientArea.Browse : AmbientArea.Other
                };
                Grid.SetRowSpan(light, Math.Max(1, surface.RowDefinitions.Count));
                Grid.SetColumnSpan(light, Math.Max(1, surface.ColumnDefinitions.Count));
                surface.Children.Insert(0, light);
            }
            // WinUI keeps the second column for Close even if it is the only action.
            if (dialog is not Settings.SettingsDialog && string.IsNullOrEmpty(dialog.SecondaryButtonText)
                && Part(dialog, "CommandSpace") is { } footer)
                footer.MaxWidth = 368;
            // WinUI can host its dimming rectangle in a separate popup. Capture taps on the
            // transparent space around this card, without reacting to events bubbled by its controls.
            if (VisualTreeHelper.GetParent(card) is Grid layout)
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
            ApplyInset();
        }

        void ApplyInset()
        {
            if (card == null) return;
            card.Margin = dialog is Settings.SettingsDialog ? caption.Inset : new Thickness(16, caption.Inset.Top, 16, 0);
        }

        void CaptionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            ApplyInset();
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
