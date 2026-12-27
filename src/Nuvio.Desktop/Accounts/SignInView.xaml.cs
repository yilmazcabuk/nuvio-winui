using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.System;

namespace Nuvio.Desktop.Accounts;

public sealed partial class SignInView : UserControl
{
    private readonly SignInViewModel model;

    internal SignInView(SignInViewModel model)
    {
        this.model = model;
        InitializeComponent();
        DataContext = model;
    }

    private void Resize(object sender, SizeChangedEventArgs args)
    {
        var (width, height) = (args.NewSize.Width, args.NewSize.Height);
        var wide = width >= 900;
        var scale = Math.Clamp(width / 1194d, 1d, 1.32d);
        var pane = width < 1100 ? 460 : Math.Clamp(width * .30, 460 * scale, 720 * scale);
        PaneWidth.Width = wide ? new GridLength(pane) : new GridLength(1, GridUnitType.Star);
        Grid.SetColumnSpan(Pane, wide ? 1 : 2);
        Grid.SetColumn(Pane, wide ? 1 : 0);
        BrandBox.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
        BrandBox.Margin = new Thickness(Math.Clamp(width * .055, 56 * scale, 128 * scale), 0, 20, 0);
        BrandBox.Width = Math.Min(440 * scale, Math.Max(0, width - pane - BrandBox.Margin.Left - 20));
        CompactLogo.Visibility = wide ? Visibility.Collapsed : Visibility.Visible;
        FormBox.Width = wide ? pane - 2 * Math.Clamp(pane * .14, 48, 96) : Math.Clamp(width - 60, 1, 342);

        var angle = (wide ? 122d : 148d) * Math.PI / 180;
        var dx = Math.Sin(angle);
        var dy = -Math.Cos(angle);
        var half = (width * dx + height * dy) / 2;
        Wash.StartPoint = new Point(width / 2 - dx * half, height / 2 - dy * half);
        Wash.EndPoint = new Point(width / 2 + dx * half, height / 2 + dy * half);
    }

    private void Reveal(object sender, RoutedEventArgs args)
    {
        var hidden = Password.PasswordRevealMode == PasswordRevealMode.Hidden;
        Password.PasswordRevealMode = hidden ? PasswordRevealMode.Visible : PasswordRevealMode.Hidden;
        Eye.Glyph = hidden ? "\uED1A" : "\uE7B3";
    }

    private async void ChangeServer(object sender, RoutedEventArgs args) => await ChooseServerAsync();

    private async Task<bool> ChooseServerAsync()
    {
        var input = new TextBox { Text = model.Server, Header = "Nuvio server URL", PlaceholderText = "https://…" };
        var remember = new CheckBox
        {
            Content = "Stay signed in on this PC", IsChecked = model.Remember
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(remember, "RememberAccount");
        var legacyNote = new TextBlock
        {
            Text = "Legacy servers support email sign-in for this session only. Leave the box unchecked to view your profiles, library and membership in read-only mode.",
            TextWrapping = TextWrapping.Wrap, FontSize = 13, Opacity = .78
        };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = "Server connection",
            Content = new StackPanel { Spacing = 12, Children = { input, remember, legacyNote } },
            SecondaryButtonText = model.CanForget ? "Forget sign-in" : "",
            PrimaryButtonText = "Use server", CloseButtonText = "Cancel", RequestedTheme = ElementTheme.Dark
        };
        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Secondary) await model.ForgetAsync();
        if (result != ContentDialogResult.Primary || string.IsNullOrWhiteSpace(input.Text))
            return false;
        if (model.Server.Length != 0) Password.Password = string.Empty;
        model.Server = input.Text.Trim();
        model.Remember = remember.IsChecked == true;
        return true;
    }

    private async void Submit(object sender, RoutedEventArgs args) => await SubmitAsync();

    private async Task SubmitAsync()
    {
        if (!model.Available) return;
        if (model.Server.Length == 0 && !await ChooseServerAsync()) return;
        await model.SubmitAsync(Email.Text, Password.Password);
    }

    private async void Link(object sender, RoutedEventArgs args)
    {
        if (model.Available && model.Server.Length == 0 && !await ChooseServerAsync()) return;
        if (model.Link.CanExecute(null)) await model.Link.ExecuteAsync(null);
    }

    private async void InputKey(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Enter) return;
        args.Handled = true;
        if (ReferenceEquals(sender, Email)) Password.Focus(FocusState.Keyboard);
        else await SubmitAsync();
    }
}
