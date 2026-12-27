using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Nuvio.Application.Library;
using Nuvio.Application.Streams;
using Windows.System;

namespace Nuvio.Desktop.Home;

public sealed partial class ProviderDialog : ContentDialog
{
    private readonly ProfileCatalog catalog;
    private readonly CancellationToken lifetime;
    private CancellationTokenSource? request;
    internal bool Changed { get; private set; }

    internal ProviderDialog(ProfileCatalog catalog, CancellationToken lifetime)
    {
        this.catalog = catalog;
        this.lifetime = lifetime;
        InitializeComponent();
        if (catalog.Current != null)
            Address.PlaceholderText = "Leave blank to refresh the current add-on";
        Remove.Visibility = catalog.Current == null ? Visibility.Collapsed : Visibility.Visible;
        UpdateAction();
    }

    private void UpdateAction()
    {
        var empty = string.IsNullOrWhiteSpace(Address.Text);
        ConnectButton.IsEnabled = !empty || catalog.Current != null;
        ConnectButton.Content = catalog.Current == null ? "Connect" : empty ? "Refresh catalog" : "Replace add-on";
    }

    private void AddressChanged(object sender, TextChangedEventArgs args) => UpdateAction();
    private async void Apply(object sender, RoutedEventArgs args) => await ChangeAsync(false);
    private async void Disconnect(object sender, RoutedEventArgs args) => await ChangeAsync(true);

    private async void OnInput(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Enter || !ConnectButton.IsEnabled) return;
        args.Handled = true;
        await ChangeAsync(false);
    }

    private void DialogClosing(ContentDialog sender, ContentDialogClosingEventArgs args)
    {
        if (request == null) return;
        args.Cancel = true;
        request.Cancel();
    }

    private async Task ChangeAsync(bool remove)
    {
        if (request != null || lifetime.IsCancellationRequested) return;
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        request = operation;
        Address.IsEnabled = ConnectButton.IsEnabled = Remove.IsEnabled = false;
        BusyBar.Visibility = Visibility.Visible;
        Error.Visibility = Visibility.Collapsed;
        try
        {
            if (remove) await catalog.DisconnectAsync(operation.Token);
            else
            {
                var url = string.IsNullOrWhiteSpace(Address.Text) ? catalog.Current!.Manifest : Address.Text.Trim();
                await catalog.ConnectAsync(url, operation.Token);
            }
            Changed = true;
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested) { }
        catch (StreamDiscoveryException error) { Error.Text = error.Message; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Error.Text = "Couldn't update the saved add-on. Check local storage and try again.";
        }
        finally { request = null; }

        if (Changed || operation.IsCancellationRequested)
        {
            Hide();
            return;
        }
        BusyBar.Visibility = Visibility.Collapsed;
        Error.Visibility = Visibility.Visible;
        Address.IsEnabled = Remove.IsEnabled = true;
        UpdateAction();
    }
}
