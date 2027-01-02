using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Nuvio.Desktop.Home;
using Nuvio.Application.Localization;
using Windows.System;

namespace Nuvio.Desktop;

public sealed partial class TitleBarSearchBox : UserControl
{
    private ITitleBarSearch? target;
    private readonly TextBlock hint = new();

    public TitleBarSearchBox()
    {
        InitializeComponent();
        SearchField.TrackFocus(Query, FocusHalo, Magnifier);
        hint.FontFamily = Query.FontFamily;
        hint.FontSize = Query.FontSize;
    }

    private void Resize(object sender, SizeChangedEventArgs args)
    {
        UpdateHint(args.NewSize.Width);
        UpdateShortcut();
    }

    private void FocusChanged(object sender, RoutedEventArgs args) => UpdateShortcut();

    private void UpdateShortcut()
    {
        // The shortcut is a hint. Give localized text, the caret and the native Clear button priority.
        var scale = DesktopMotion.SystemSettings.TextScaleFactor;
        var show = Query.FocusState == FocusState.Unfocused && Query.Text.Length == 0 &&
            Query.PlaceholderText.Length > 0 && ActualWidth >= 280 * scale;
        if (show)
        {
            if (hint.Text != Query.PlaceholderText) hint.Text = Query.PlaceholderText;
            hint.Measure(new global::Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
            show = hint.DesiredSize.Width + Query.Padding.Left + 84 * scale <= ActualWidth;
        }
        Shortcut.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateHint(double width)
    {
        // A text scale change does not always resize the field.
        var compact = width < 160;
        Magnifier.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        var scale = DesktopMotion.SystemSettings.TextScaleFactor;
        var padding = Math.Floor((TitleBarLayout.SearchHeight(scale) - 2 - 20 * scale) / 2);
        Query.Padding = new Thickness(compact ? 12 : 40, padding, 12, padding);
        var placeholder = target?.SearchPlaceholder ?? "";
        // Preserve the full, contextual accessible name even if the visible hint is shortened.
        if (hint.Text != placeholder) hint.Text = placeholder;
        hint.Measure(new global::Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        var shortHint = placeholder.Length > 0 && width > 0 &&
            width < hint.DesiredSize.Width + Query.Padding.Left + Query.Padding.Right + 4;
        var text = shortHint ? UiStrings.Current[LabelKey.ComposeNavSearch] : placeholder;
        if (Query.PlaceholderText != text) Query.PlaceholderText = text;
        if (AutomationProperties.GetName(Query) != placeholder) AutomationProperties.SetName(Query, placeholder);
    }

    internal void SetTarget(ITitleBarSearch? page)
    {
        if (!ReferenceEquals(target, page))
        {
            if (target is HomeView previous) previous.SearchFocusRequested -= FocusQuery;
            target = page;
            if (page is HomeView home) home.SearchFocusRequested += FocusQuery;
            DataContext = (page as HomeView)?.DataContext;
        }
        UpdateHint(ActualWidth);
        if (Query.Text != (page?.SearchText ?? "")) Query.Text = page?.SearchText ?? "";
        UpdateShortcut();
    }

    private void TextChanged(object sender, TextChangedEventArgs args)
    {
        UpdateShortcut();
        // Restoring a page's query must not restart a catalog request or change its scroll position.
        if (target != null && target.SearchText != Query.Text) target.Search(Query.Text);
    }

    private void HandleKey(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key == VirtualKey.Enter)
        {
            if (!args.KeyStatus.WasKeyDown) target?.SubmitSearch();
            args.Handled = true;
        }
        else if (args.Key == VirtualKey.Escape)
        {
            args.Handled = true;
            if (args.KeyStatus.WasKeyDown) return;
            if (Query.Text.Length > 0) Query.Text = "";
            else args.Handled = target?.EscapeSearch() == true;
        }
    }

    private void FocusSearch(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (Visibility != Visibility.Visible || !IsEnabled) return;
        FocusQuery();
        Query.SelectAll();
        args.Handled = true;
    }

    private void FocusQuery()
    {
        SetTarget(target);
        Query.Focus(FocusState.Keyboard);
        Query.SelectionStart = Query.Text.Length;
    }
}
