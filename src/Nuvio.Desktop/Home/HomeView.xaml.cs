using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Library;
using Windows.System;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView : UserControl
{
    private readonly HomeViewModel model;
    private readonly DispatcherTimer rotation = new() { Interval = TimeSpan.FromSeconds(8) };
    private readonly global::Windows.UI.ViewManagement.UISettings preferences = new();
    private bool autoRotate = true;
    private bool reading;
    private bool covered;
    private Button active = null!;
    public event Action<LibraryEntry>? DetailsRequested;
    public event Action? OpenRequested;
    public event Action? ProviderRequested;
    public event Action? SwitchRequested;
    public event Action? ExitRequested;
    public event Action? FullscreenRequested;

    internal HomeView(HomeViewModel model)
    {
        this.model = model;
        InitializeComponent();
        DataContext = model;
        rotation.Tick += (_, _) =>
        {
            if (Dots.Children.Count > 1 && preferences.AnimationsEnabled)
                model.Select((model.SelectedIndex + 1) % Dots.Children.Count);
        };
        Loaded += (_, _) => ScheduleRotation();
        Unloaded += (_, _) => rotation.Stop();
        Feed.ViewChanged += (_, _) => ScheduleRotation();
        HeroInfo.PointerEntered += (_, _) => { reading = true; rotation.Stop(); };
        HeroInfo.PointerExited += (_, _) => { reading = false; ScheduleRotation(); };
        Hero.GotFocus += (_, _) => ScheduleRotation();
        Hero.LostFocus += (_, _) => ScheduleRotation();
        model.PropertyChanged += (_, change) =>
        {
            if (string.IsNullOrEmpty(change.PropertyName) || change.PropertyName == nameof(model.Featured))
                RefreshDots();
            Alert.IsOpen = model.Error.Length > 0;
        };
        ShowPage(HomeTab);
        SetFullscreen(false);
    }

    internal void SetCovered(bool value)
    {
        covered = value;
        ScheduleRotation();
    }

    private void ScheduleRotation()
    {
        rotation.Stop();
        if (IsLoaded && autoRotate && !covered && !reading && preferences.AnimationsEnabled &&
            ReferenceEquals(active, HomeTab) && Dots.Children.Count > 1 &&
            Feed.VerticalOffset < Hero.Height / 2 &&
            FocusManager.GetFocusedElement(XamlRoot) is not Button { FocusState: FocusState.Keyboard })
            rotation.Start();
    }

    public void SetFullscreen(bool enabled)
    {
        var label = enabled ? "Exit fullscreen" : "Enter fullscreen";
        AutomationProperties.SetName(Full, label);
        ToolTipService.SetToolTip(Full, label);
    }

    private void Resize(object sender, SizeChangedEventArgs args)
    {
        var size = args.NewSize;
        var scale = Math.Clamp(Math.Min(size.Width / 1280, size.Height / 820), 1, 1.18);
        var wide = Math.Clamp(size.Width / Math.Max(size.Height, 1) * 9 / 16 - 1, 0, 1);
        var baseline = Math.Clamp(size.Width * .56, 460, 640 * scale);
        Hero.Height = baseline + (Math.Max(baseline, size.Height) - baseline) * wide;
        Artwork.Height = Math.Max(Hero.Height, size.Height);
        HeroInfo.Margin = new Thickness(95 + 25 * wide, 0, 40, 40 + 152 * wide);
        Heading.FontSize = Math.Clamp(size.Width * .055, 30, 51.84 * scale);
        Dots.Visibility = size.Width >= 650 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Navigate(object sender, RoutedEventArgs args) => ShowPage((Button)sender);

    private void ShowPage(Button page)
    {
        if (ReferenceEquals(active, HomeTab) && ReferenceEquals(page, HomeTab)) Feed.ChangeView(null, 0, null);
        active = page;
        foreach (var item in new[] { HomeTab, SearchTab, LibraryTab })
        {
            var selected = ReferenceEquals(page, item);
            item.Background = selected ? Brush("PrimaryText") : null;
            item.Foreground = Brush(selected ? "Surface" : "SecondaryText");
        }
        var home = ReferenceEquals(HomeTab, page);
        var search = ReferenceEquals(SearchTab, page);
        Front.Visibility = home ? Visibility.Visible : Visibility.Collapsed;
        Library.Visibility = home ? Visibility.Collapsed : Visibility.Visible;
        PageTitle.Text = search ? "Search" : "Library";
        Open.Visibility = search ? Visibility.Collapsed : Visibility.Visible;
        Query.Visibility = search ? Visibility.Visible : Visibility.Collapsed;
        if (search) Query.Focus(FocusState.Programmatic);
        else Query.Text = "";
        model.Search(Query.Text, search);
        ScheduleRotation();
    }

    private static Brush Brush(string key) => (Brush)Microsoft.UI.Xaml.Application.Current.Resources[key];

    private void RefreshDots()
    {
        var count = model.Shelf.Count > 1 ? Math.Min(model.Shelf.Count, 8) : 0;
        if (Dots.Children.Count != count)
        {
            Dots.Children.Clear();
            for (var index = 0; index < count; index++)
            {
                var dot = new Button
                {
                    Style = (Style)Microsoft.UI.Xaml.Application.Current.Resources["IconButton"],
                    Height = 24, Tag = index,
                    Content = new Border { Background = Brush("PrimaryText"), Height = 8, CornerRadius = new(4) }
                };
                dot.Click += (_, _) => model.Select((int)dot.Tag);
                Dots.Children.Add(dot);
            }
        }
        for (var index = 0; index < count; index++)
        {
            var dot = (Button)Dots.Children[index];
            var selected = model.SelectedIndex == index;
            dot.Width = selected ? 40 : 16;
            ((Border)dot.Content).Width = selected ? 32 : 8;
            AutomationProperties.SetName(dot, model.Shelf[index].Name);
        }
        ScheduleRotation();
    }

    private void HandleKey(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key == VirtualKey.Escape && !ReferenceEquals(active, HomeTab))
        {
            args.Handled = true;
            ShowPage(HomeTab);
            HomeTab.Focus(FocusState.Keyboard);
        }
    }

    private async void Settings(object sender, RoutedEventArgs args)
    {
        rotation.Stop();
        var rotate = new ToggleSwitch
        {
            Header = "Rotate featured titles", IsOn = autoRotate && preferences.AnimationsEnabled,
            IsEnabled = preferences.AnimationsEnabled
        };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = "Settings", RequestedTheme = ElementTheme.Dark,
            Content = new StackPanel
            {
                Spacing = 18,
                Children =
                {
                    new TextBlock { Text = $"Watching as {model.ProfileName}", TextWrapping = TextWrapping.Wrap },
                    rotate,
                    new TextBlock { Text = "Local video history stays on this PC.", TextWrapping = TextWrapping.Wrap }
                }
            },
            PrimaryButtonText = model.ProviderLabel, SecondaryButtonText = model.SignOutLabel, CloseButtonText = "Close"
        };
        var result = await dialog.ShowAsync();
        if (rotate.IsEnabled) autoRotate = rotate.IsOn;
        ScheduleRotation();
        if (result == ContentDialogResult.Primary) ProviderRequested?.Invoke();
        if (result == ContentDialogResult.Secondary) ExitRequested?.Invoke();
    }

    private void InspectFeatured(object sender, RoutedEventArgs args)
    {
        if (model.Featured is { } card) DetailsRequested?.Invoke(card.Entry);
    }

    private void Inspect(object sender, ItemClickEventArgs args) => DetailsRequested?.Invoke(((TitleCard)args.ClickedItem).Entry);
    private void Search(object sender, TextChangedEventArgs args) => model.Search(Query.Text, ReferenceEquals(active, SearchTab));
    private void ConfigureProvider(object sender, RoutedEventArgs args) => ProviderRequested?.Invoke();
    private void SignOut(object sender, RoutedEventArgs args) => ExitRequested?.Invoke();
    private void Switch(object sender, RoutedEventArgs args) => SwitchRequested?.Invoke();
    private void Pick(object sender, RoutedEventArgs args) => OpenRequested?.Invoke();
    private void Expand(object sender, RoutedEventArgs args) => FullscreenRequested?.Invoke();
    private void DismissError(InfoBar sender, InfoBarClosedEventArgs args) => model.Error = "";
}
