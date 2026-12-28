using System.Security.Cryptography;
using System.Text;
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
    private SavedCatalog? pendingRemoval;
    private readonly SavedCatalog[] installed;
    internal bool Changed { get; private set; }

    internal ProviderDialog(ProfileCatalog catalog, ProfileProviders? providers, CancellationToken lifetime)
    {
        this.catalog = catalog;
        installed = catalog.Installed.ToArray();
        this.providers = providers;
        this.lifetime = lifetime;
        InitializeComponent();
        ProfileDialogLayout.Apply(this, Editor);
        Count.Text = catalog.Installed.Count.ToString();
        ActiveCount.Text = catalog.Installed.Count(addon => addon.Enabled).ToString();
        CatalogCount.Text = catalog.Installed.Where(addon => addon.Enabled).Sum(addon => addon.Catalogs.Count).ToString();
        if (providers?.Addons is { Count: > 0 } choices)
        {
            Options.Items.Add(UiStrings.Current[LabelKey.AddonsInputPlaceholder]);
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
            foreach (var item in installed)
                Selection.Items.Add(Describe(item) + (item.Enabled ? "" : " · " + UiStrings.Current[LabelKey.AddonsBadgeDisabled]));
            Selection.SelectedIndex = 0;
        }
        else
        {
            Summary.Visibility = SummaryTitle.Visibility = Visibility.Collapsed;
            Guidance.Visibility = Visibility.Visible;
        }
        UpdateAction();
    }

    internal void ExplainPlayback()
    {
        Heading.Text = UiStrings.Current[LabelKey.WindowsConnectToPlay];
        Guidance.Visibility = Visibility.Visible;
        Opened += (_, _) => (Options.Visibility == Visibility.Visible ? (Control)Options : Address).Focus(FocusState.Programmatic);
    }

    internal static string Describe(SavedCatalog item)
    {
        // Manifest paths and queries may include account credentials. Distinguish even two
        // stream-only configurations on the same host without displaying those components.
        var uri = new Uri(item.Manifest);
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(item.Manifest)).AsSpan(0, 5));
        var name = item.Catalogs.Select(row => row.Name).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));
        return $"{uri.Authority} · {id}" + (name == null ? "" : $" · {name}");
    }

    private SavedCatalog? SelectedAddon => Selection.SelectedIndex < 0 ? null : installed[Selection.SelectedIndex];

    private void Selected(object sender, SelectionChangedEventArgs args)
    {
        ToolTipService.SetToolTip(Selection, Selection.SelectedItem);
        Toggle.Content = UiStrings.Current[SelectedAddon?.Enabled == true ? LabelKey.WindowsDisable : LabelKey.WindowsEnable];
        Promote.IsEnabled = Selection.SelectedIndex > 0;
        UpdateAction();
    }

    private async void ToggleEnabled(object sender, RoutedEventArgs args) =>
        await ChangeAsync((item, ct) => catalog.SetEnabledAsync(item, !item.Enabled, ct));

    private async void MakeFirst(object sender, RoutedEventArgs args) => await ChangeAsync((item, ct) => catalog.MoveAsync(item, 0, ct));

    private void UpdateAction()
    {
        var empty = Options.SelectedItem is not ProviderChoice && string.IsNullOrWhiteSpace(Address.Text);
        ConnectButton.IsEnabled = !empty && pendingRemoval == null;
        ConnectButton.Content = SelectedAddon == null ? UiStrings.Current[LabelKey.ServersConnect] : UiStrings.Current[LabelKey.AddonsInstallButton];
    }

    private void OptionChanged(object sender, SelectionChangedEventArgs args)
    {
        Address.Visibility = Options.SelectedItem is ProviderChoice ? Visibility.Collapsed : Visibility.Visible;
        UpdateAction();
    }

    private void AddressChanged(object sender, TextChangedEventArgs args) => UpdateAction();
    private async void Apply(object sender, RoutedEventArgs args) => await ChangeAsync();
    private async void RefreshInstalled(object sender, RoutedEventArgs args) =>
        await ChangeAsync((item, ct) => catalog.InstallAsync(item.Manifest, ct, deferPages: true));

    private void Disconnect(object sender, RoutedEventArgs args)
    {
        if (SelectedAddon is not { } selected || request != null) return;
        pendingRemoval = selected;
        Target.Text = UiStrings.Current[LabelKey.AddonsDeleteConfirmTitle] + "  " + Describe(selected);
        InstalledActions.Visibility = Visibility.Collapsed;
        Confirmation.Visibility = Visibility.Visible;
        Selection.IsEnabled = Address.IsEnabled = Options.IsEnabled = ConnectButton.IsEnabled = false;
        Keep.Focus(FocusState.Programmatic);
    }

    private void CancelRemoval(object sender, RoutedEventArgs args)
    {
        pendingRemoval = null;
        InstalledActions.Visibility = Visibility.Visible;
        Confirmation.Visibility = Visibility.Collapsed;
        Selection.IsEnabled = Address.IsEnabled = Options.IsEnabled = true;
        UpdateAction();
        Remove.Focus(FocusState.Programmatic);
    }

    private async void ConfirmRemoval(object sender, RoutedEventArgs args)
    {
        if (pendingRemoval is not { } target) return;
        CancelRemoval(sender, args);
        await ChangeAsync((_, ct) => catalog.RemoveAsync(target, ct));
    }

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
        Refresh.IsEnabled = Toggle.IsEnabled = Promote.IsEnabled = Selection.IsEnabled = Address.IsEnabled = Options.IsEnabled = ConnectButton.IsEnabled = Remove.IsEnabled = false;
        BusyBar.Visibility = Visibility.Visible;
        Error.Visibility = Visibility.Collapsed;
        try
        {
            if (edit != null)
                await edit(SelectedAddon!, operation.Token);
            else
            {
                var url = Options.SelectedItem is ProviderChoice choice ? providers!.ResolveAddon(choice)
                    : Address.Text.Trim();
                await catalog.InstallAsync(url, operation.Token, deferPages: true);
            }
            Changed = true;
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested) { }
        catch (StreamDiscoveryException error) { Error.Text = error.Message; }
        catch (AccountException error) { Error.Text = error.Message; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Error.Text = UiStrings.Current[LabelKey.WindowsAddonError];
        }
        finally { request = null; }

        if (Changed || operation.IsCancellationRequested)
        {
            Hide();
            return;
        }
        BusyBar.Visibility = Visibility.Collapsed;
        Error.Visibility = Visibility.Visible;
        Refresh.IsEnabled = Toggle.IsEnabled = Promote.IsEnabled = Selection.IsEnabled = Address.IsEnabled = Options.IsEnabled = Remove.IsEnabled = true;
        Promote.IsEnabled = Selection.SelectedIndex > 0;
        UpdateAction();
    }
}
