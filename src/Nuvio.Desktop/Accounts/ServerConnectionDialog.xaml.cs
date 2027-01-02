using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Accounts;
using Nuvio.Application.Localization;

namespace Nuvio.Desktop.Accounts;

public sealed partial class ServerConnectionDialog : ContentDialog
{
    private readonly SignInViewModel model;

    internal ServerConnectionDialog(SignInViewModel model)
    {
        this.model = model;
        InitializeComponent();
        Home.ProfileDialogLayout.Apply(this, Editor, maxWidth: 440);
        FormFeedback.TrackFieldFocus(Address, AddressField);
        Address.Text = model.Server;
        Remember.IsChecked = model.Remember;
        if (model.CanForget) SavedSession.Visibility = Visibility.Visible;
    }

    internal bool ForgetRequested { get; private set; }

    private void Forget(object sender, RoutedEventArgs args)
    {
        ForgetRequested = true;
        Hide();
    }

    private async void SelectServer(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var deferral = args.GetDeferral();
        try
        {
            Address.IsEnabled = Remember.IsEnabled = ForgetButton.IsEnabled = false;
            Status.Visibility = Visibility.Visible;
            Status.Text = UiStrings.Current[LabelKey.ServerConnectChecking];
            await model.SelectServerAsync(Address.Text.Trim(), Remember.IsChecked == true);
        }
        catch (AccountException error)
        {
            Status.Text = error.Message;
            args.Cancel = true;
        }
        catch (OperationCanceledException)
        {
            Status.Text = UiStrings.Current[LabelKey.WindowsServerCancelled];
            args.Cancel = true;
        }
        finally
        {
            Address.IsEnabled = Remember.IsEnabled = ForgetButton.IsEnabled = true;
            deferral.Complete();
            if (args.Cancel)
            {
                DesktopMotion.Reveal(Status);
                Status.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = DesktopMotion.EffectsEnabled });
            }
        }
    }
}
