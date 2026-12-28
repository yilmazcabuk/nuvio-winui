using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Nuvio.Desktop.Home;
using Windows.System;

namespace Nuvio.Desktop;

public sealed partial class TitleBarSearchBox : UserControl
{
    private ITitleBarSearch? target;

    public TitleBarSearchBox() => InitializeComponent();

    private void Resize(object sender, SizeChangedEventArgs args)
    {
        var compact = args.NewSize.Width < 160;
        Magnifier.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        Query.Padding = new Thickness(compact ? 8 : 34, 5, 6, 5);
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
        var placeholder = page?.SearchPlaceholder ?? "";
        if (Query.PlaceholderText != placeholder)
        {
            Query.PlaceholderText = placeholder;
            AutomationProperties.SetName(Query, placeholder);
        }
        if (Query.Text != (page?.SearchText ?? "")) Query.Text = page?.SearchText ?? "";
    }

    private void TextChanged(object sender, TextChangedEventArgs args)
    {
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
            if (Query.Text.Length > 0) Query.Text = "";
            else if (target is IBackTarget { CanGoBack: true } page) page.GoBack();
            else return;
            args.Handled = true;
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
