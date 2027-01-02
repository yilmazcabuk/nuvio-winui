using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Localization;
using Nuvio.Domain.Settings;
using global::Windows.System;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    private readonly Dictionary<string, Button> destinations = [];
    private Button[] configuredTabs = [], visibleTabs = [];
    private Button overflow = null!;
    private bool partyAvailable, hoveringSidebar;
    private string? configuredOrder;
    private string configuredShortcuts = "";
    private double railInset = SidebarWidth;
    private double SidebarHeight => 224 + Math.Max(0, configuredTabs.Length - 3) * 44;

    private void InitializeNavigation()
    {
        destinations.Add("Home", HomeTab);
        destinations.Add("Discover", SearchTab);
        destinations.Add("Library", LibraryTab);
        Add("Downloads", LabelKey.ComposeSettingsRootDownloadsTitle, "\uE896", OpenDownloads);
        Add("Calendar", LabelKey.CalendarTitle, "\uE787", OpenCalendar);
        Add("Collections", LabelKey.CollectionsHeader, "\uE8B7", ManageCollections);
        Add("Party", LabelKey.PartyTitle, "\uE716", OpenParty);
        overflow = Command("More", UiStrings.Current[LabelKey.DetailsActionsMenuLabel], "\uE712");
        Navigation.PointerEntered += (_, _) => ExpandRail(true);
        Navigation.PointerExited += (_, _) => ExpandRail(false);
        ConfigureTabs();

        void Add(string key, LabelKey label, string glyph, RoutedEventHandler action)
        {
            var button = Command(key, UiStrings.Current[label], glyph);
            button.Click += action;
            destinations.Add(key, button);
        }
        Button Command(string key, string title, string glyph)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = DesignMetrics.Size("SpaceS") };
            content.Children.Add(new FontIcon { Glyph = glyph, FontSize = 18 });
            content.Children.Add(new TextBlock { Text = title, Style = (Style)Resources["NavigationLabel"] });
            var button = new Button { Content = content, Style = (Style)Resources["NavigationButton"] };
            AutomationProperties.SetName(button, title);
            AutomationProperties.SetAutomationId(button, key + "Tab");
            ToolTipService.SetToolTip(button, title);
            return button;
        }
    }

    private void ExpandRail(bool entered)
    {
        hoveringSidebar = entered;
        if (UsesSidebar && model.Settings.Current.Home.ExpandSidebar) LayoutNavigation();
    }

    private void ConfigureTabs()
    {
        ConfigureShortcuts();
        var order = model.Settings.Current.Home.Navigation;
        if (configuredOrder == order) return;
        configuredOrder = order;
        var keys = order.Split(',').Where(key => key != "Party" || partyAvailable).ToArray();
        configuredTabs = keys.Select(key => destinations[key]).ToArray();
        HeaderParty.Visibility = partyAvailable && !keys.Contains("Party") ? Visibility.Visible : Visibility.Collapsed;
        var menu = new MenuFlyout();
        foreach (var key in keys.Where(key => destinations[key] is not ChoiceButton))
        {
            var item = new MenuFlyoutItem { Text = AutomationProperties.GetName(destinations[key]) };
            item.Click += key switch
            {
                "Downloads" => OpenDownloads,
                "Calendar" => OpenCalendar,
                "Collections" => ManageCollections,
                _ => OpenParty
            };
            menu.Items.Add(item);
        }
        overflow.Flyout = menu;
    }

    private void ConfigureShortcuts()
    {
        var home = model.Settings.Current.Home;
        if (configuredShortcuts == home.Shortcuts) return;
        configuredShortcuts = home.Shortcuts;
        KeyboardAccelerators.Clear();
        if (!home.TryGetShortcuts(out var keys)) return;
        foreach (var command in HomeCustomization.ShortcutCommands)
        {
            var assigned = keys.TryGetValue(command, out var letter);
            var hint = assigned ? $"Ctrl+{letter}" : "";
            if (command == "Settings")
            {
                AutomationProperties.SetAcceleratorKey(HeaderSettings, hint);
                AutomationProperties.SetAcceleratorKey(SidebarSettings, hint);
            }
            else AutomationProperties.SetAcceleratorKey(destinations[command], hint);
            if (!assigned) continue;
            var shortcut = new KeyboardAccelerator { Modifiers = VirtualKeyModifiers.Control, Key = (VirtualKey)letter };
            shortcut.Invoked += (_, args) => args.Handled = InvokeNavigationShortcut(command);
            KeyboardAccelerators.Add(shortcut);
        }
    }

    private bool InvokeNavigationShortcut(string command)
    {
        if (!IsLoaded || XamlRoot == null || covered || settingsOpen || openDialog != null ||
            !IsEnabled || model.Lifetime.IsCancellationRequested || Avatar.Flyout.IsOpen) return false;
        for (var focus = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject; focus != null;
            focus = VisualTreeHelper.GetParent(focus))
            if (focus is TextBox or PasswordBox or RichEditBox or AutoSuggestBox or ComboBox or ContentDialog or MenuFlyoutPresenter)
                return false;
        if (VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).Any(popup => popup.IsOpen && popup.Child is not ToolTip))
            return false;
        switch (command)
        {
            case "Home":
            case "Discover":
            case "Library":
                var tab = destinations[command];
                ShowPage(tab);
                if (tab != SearchTab) tab.Focus(FocusState.Keyboard);
                break;
            case "Settings": Settings(UsesSidebar ? SidebarSettings : HeaderSettings, new()); break;
            case "Downloads": DownloadsRequested?.Invoke(); break;
            case "Calendar": CalendarRequested?.Invoke(); break;
            case "Collections": ManageCollections(this, new()); break;
            default: return false;
        }
        return true;
    }

    private void ArrangeTabs(bool useOverflow)
    {
        Button[] buttons = useOverflow ? [.. configuredTabs.OfType<ChoiceButton>(), overflow] : configuredTabs;
        if (visibleTabs.SequenceEqual(buttons)) return;
        visibleTabs = buttons;
        for (var index = Tabs.Children.Count - 2; index >= 0; index--)
            if (!buttons.Contains(Tabs.Children[index])) Tabs.Children.RemoveAt(index);
        for (var index = 0; index < buttons.Length; index++)
        {
            var button = buttons[index];
            if (index < Tabs.Children.Count && Tabs.Children[index] == button) continue;
            if (Tabs.Children.Contains(button)) Tabs.Children.Remove(button);
            Tabs.Children.Insert(index, button);
        }
    }

    internal void OpenStartupPage()
    {
        var setting = model.Settings.Current.Home.StartupPage;
        var page = setting == StartupPage.LastTab ? model.Settings.LastTab : setting.ToString();
        if (page is "Library" or "Discover") ShowPage(destinations[page]);
    }

    private async void RememberTab()
    {
        if (model.Settings.Current.Home.StartupPage != StartupPage.LastTab || model.Lifetime.IsCancellationRequested) return;
        var tab = active == SearchTab ? "Discover" : active == LibraryTab ? "Library" : "Home";
        try { await model.Settings.SetLastTabAsync(tab, model.Lifetime); }
        catch (OperationCanceledException) when (model.Lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            if (!model.Lifetime.IsCancellationRequested) model.Error = "Couldn’t remember the last tab on this PC.";
        }
    }
}
