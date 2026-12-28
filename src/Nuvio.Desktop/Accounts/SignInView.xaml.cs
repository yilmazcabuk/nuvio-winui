using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Nuvio.Application.Localization;
using Windows.ApplicationModel.DataTransfer;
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
        Loaded += EnterSignIn;
        var mode = model.SigningUp;
        var error = model.Error;
        model.PropertyChanged += (_, _) =>
        {
            if (IsLoaded && mode != model.SigningUp) DesktopMotion.Reveal(FormBox, offsetY: 5);
            if (IsLoaded && model.Error.Length > 0 && error != model.Error) DesktopMotion.Reveal(SignInError);
            mode = model.SigningUp;
            error = model.Error;
        };
    }

    private async void EnterSignIn(object sender, RoutedEventArgs args)
    {
        Loaded -= EnterSignIn;
        await LaunchMark.Revealing;
        if (IsLoaded) DesktopMotion.Reveal(Backdrop, DesktopMotion.Slow, startScale: .94f, fastOutSlowIn: true);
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

    private void Reveal(object sender, RoutedEventArgs args) =>
        SetPasswordVisible(Password.PasswordRevealMode == PasswordRevealMode.Hidden);

    private void SetPasswordVisible(bool visible)
    {
        Password.PasswordRevealMode = visible ? PasswordRevealMode.Visible : PasswordRevealMode.Hidden;
        ShowPassword.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
        HidePassword.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        var label = UiStrings.Current[visible ? LabelKey.AuthHidePassword : LabelKey.AuthShowPassword];
        AutomationProperties.SetName(RevealButton, label);
        ToolTipService.SetToolTip(RevealButton, label);
    }

    private async void ChangeServer(object sender, RoutedEventArgs args) => await ChooseServerAsync();
    private async void RetryRestore(object sender, RoutedEventArgs args) => await model.RestoreAsync();

    private async Task<bool> ChooseServerAsync()
    {
        var previous = model.Server;
        var dialog = new ServerConnectionDialog(model) { XamlRoot = XamlRoot };
        var result = await dialog.ShowDismissibleAsync();
        if (dialog.ForgetRequested) await model.ForgetAsync();
        if (result != ContentDialogResult.Primary) return false;
        if (previous.Length != 0 || model.ShowPasswordFields == Visibility.Collapsed)
        {
            Password.Password = string.Empty;
            SetPasswordVisible(false);
        }
        return true;
    }

    private async void Submit(object sender, RoutedEventArgs args) => await SubmitAsync();

    private async Task SubmitAsync()
    {
        if (!model.CanSubmit) return;
        var mode = model.SigningUp;
        if (model.Server.Length == 0 && !await ChooseServerAsync()) return;
        // Do not turn a pending registration into a login when the server disables sign-up.
        if (model.SigningUp != mode || !model.CanSubmit) return;
        await model.SubmitAsync(Email.Text, Password.Password);
    }

    private async void Link(object sender, RoutedEventArgs args)
    {
        if (model.Available && model.Server.Length == 0 && !await ChooseServerAsync()) return;
        CopyStatus.Visibility = Visibility.Collapsed;
        SetPasswordVisible(false);
        if (model.Link.CanExecute(null)) await model.Link.ExecuteAsync(null);
    }

    private void CopyCode(object sender, RoutedEventArgs args)
    {
        if (model.LinkCode.Length == 0) return;
        var copied = false;
        try
        {
            var data = new DataPackage();
            data.SetText(model.LinkCode);
            copied = Clipboard.SetContentWithOptions(data, new ClipboardContentOptions
            {
                IsAllowedInHistory = false, IsRoamable = false
            });
        }
        catch (Exception error) when (error is UnauthorizedAccessException or System.Runtime.InteropServices.COMException) { }
        CopyStatus.Text = UiStrings.Current[copied ? LabelKey.ActionCopied : LabelKey.AuthCopyFailed];
        CopyStatus.Visibility = Visibility.Visible;
    }

    private async void InputKey(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Enter) return;
        args.Handled = true;
        if (ReferenceEquals(sender, Email)) Password.Focus(FocusState.Keyboard);
        else await SubmitAsync();
    }
}
