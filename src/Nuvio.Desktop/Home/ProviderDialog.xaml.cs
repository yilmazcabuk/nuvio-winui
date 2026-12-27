using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Nuvio.Application.Accounts;
using Nuvio.Application.Library;
using Nuvio.Application.Localization;
using Nuvio.Application.Streams;
using Nuvio.Domain.Streams;
using Windows.System;

namespace Nuvio.Desktop.Home;

public sealed partial class ProviderDialog : ContentDialog
{
    private readonly ProfileCatalog catalog;
    private readonly ProfileProviders? providers;
    private readonly CancellationToken lifetime;
    private CancellationTokenSource? request;
    internal bool Changed { get; private set; }

    internal ProviderDialog(ProfileCatalog catalog, ProfileProviders? providers, CancellationToken lifetime)
    {
        this.catalog = catalog;
        this.providers = providers;
        this.lifetime = lifetime;
        InitializeComponent();
        ProfileDialogLayout.Apply(this, Editor);
        Count.Text = catalog.Installed.Count.ToString();
        ActiveCount.Text = catalog.Installed.Count(addon => addon.Enabled).ToString();
        CatalogCount.Text = catalog.Installed.Where(addon => addon.Enabled).Sum(addon => addon.Catalogs.Count).ToString();
        if (providers?.Addons is { Count: > 0 } choices)
        {
            Options.Items.Add("Enter a manifest URL");
            foreach (var choice in choices) Options.Items.Add(choice);
            Options.SelectedIndex = 0;
            Options.Visibility = Visibility.Visible;
        }
        if (providers?.Repositories is { Count: > 0 } repositories)
        {
            Repositories.ItemsSource = repositories;
            PluginList.Visibility = Visibility.Visible;
        }
        if (catalog.Installed.Count != 0)
        {
            Installed.Visibility = Visibility.Visible;
            foreach (var item in catalog.Installed)
                Selection.Items.Add($"{Selection.Items.Count + 1}. {new Uri(item.Manifest).Host}" +
                    (item.Enabled ? "" : " · Disabled"));
            Selection.SelectedIndex = 0;
            Address.PlaceholderText = "Leave blank to refresh the selected add-on";
        }
        Remove.Visibility = SelectedAddon == null ? Visibility.Collapsed : Visibility.Visible;
        UpdateAction();
    }

    private SavedCatalog? SelectedAddon => Selection.SelectedIndex < 0 ? null : catalog.Installed[Selection.SelectedIndex];

    private void Selected(object sender, SelectionChangedEventArgs args)
    {
        Toggle.Content = SelectedAddon?.Enabled == true ? "Disable" : "Enable";
        Promote.IsEnabled = Selection.SelectedIndex > 0;
        UpdateAction();
    }

    private async void ToggleEnabled(object sender, RoutedEventArgs args) =>
        await ChangeAsync((item, ct) => catalog.SetEnabledAsync(item, !item.Enabled, ct));

    private async void MakeFirst(object sender, RoutedEventArgs args) => await ChangeAsync((item, ct) => catalog.MoveAsync(item, 0, ct));

    private void UpdateAction()
    {
        var empty = Options.SelectedItem is not ProviderChoice && string.IsNullOrWhiteSpace(Address.Text);
        ConnectButton.IsEnabled = !empty || SelectedAddon != null;
        ConnectButton.Content = SelectedAddon == null ? UiStrings.Current[LabelKey.ServersConnect] : empty ? UiStrings.Current[LabelKey.AddonsRefresh] : UiStrings.Current[LabelKey.AddonsInstallButton];
    }

    private void OptionChanged(object sender, SelectionChangedEventArgs args)
    {
        Address.Visibility = Options.SelectedItem is ProviderChoice ? Visibility.Collapsed : Visibility.Visible;
        UpdateAction();
    }

    private void AddressChanged(object sender, TextChangedEventArgs args) => UpdateAction();
    private async void Apply(object sender, RoutedEventArgs args) => await ChangeAsync();
    private async void Disconnect(object sender, RoutedEventArgs args) => await ChangeAsync(catalog.RemoveAsync);

    private async void OnInput(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Enter || !ConnectButton.IsEnabled) return;
        args.Handled = true;
        await ChangeAsync();
    }

    private void DialogClosing(ContentDialog sender, ContentDialogClosingEventArgs args)
    {
        if (request == null || lifetime.IsCancellationRequested) return;
        args.Cancel = true;
        request.Cancel();
    }

    private async Task ChangeAsync(Func<SavedCatalog, CancellationToken, Task>? edit = null)
    {
        if (request != null || lifetime.IsCancellationRequested) return;
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        request = operation;
        Toggle.IsEnabled = Promote.IsEnabled = Selection.IsEnabled = Address.IsEnabled = Options.IsEnabled = ConnectButton.IsEnabled = Remove.IsEnabled = false;
        BusyBar.Visibility = Visibility.Visible;
        Error.Visibility = Visibility.Collapsed;
        try
        {
            if (edit != null)
                await edit(SelectedAddon!, operation.Token);
            else
            {
                var url = Options.SelectedItem is ProviderChoice choice ? providers!.ResolveAddon(choice)
                    : string.IsNullOrWhiteSpace(Address.Text) ? SelectedAddon!.Manifest : Address.Text.Trim();
                await catalog.InstallAsync(url, operation.Token, deferPages: true);
            }
            Changed = true;
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested) { }
        catch (StreamDiscoveryException error) { Error.Text = error.Message; }
        catch (AccountException error) { Error.Text = error.Message; }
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
        Toggle.IsEnabled = Promote.IsEnabled = Selection.IsEnabled = Address.IsEnabled = Options.IsEnabled = Remove.IsEnabled = true;
        Promote.IsEnabled = Selection.SelectedIndex > 0;
        UpdateAction();
    }
}
