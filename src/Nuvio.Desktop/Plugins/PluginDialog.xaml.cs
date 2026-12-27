using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Accounts;
using Nuvio.Application.Plugins;
using Nuvio.Application.Streams;
using Nuvio.Domain.Streams;

namespace Nuvio.Desktop.Plugins;

public sealed partial class PluginDialog : ContentDialog
{
    private readonly ProfilePlugins plugins;
    private readonly ProfileProviders? providers;
    private readonly CancellationToken lifetime;
    private CancellationTokenSource? active;
    private PluginRepository? Repository => Installed.SelectedIndex is var index && index >= 0 &&
        index < plugins.Repositories.Count ? plugins.Repositories[index] : null;

    internal PluginDialog(ProfilePlugins plugins, ProfileProviders? providers, CancellationToken lifetime)
    {
        this.plugins = plugins;
        this.providers = providers;
        this.lifetime = lifetime;
        InitializeComponent();
        Home.ProfileDialogLayout.Apply(this, Editor);
        if (providers?.Repositories.Count > 0)
        {
            Options.Items.Add("Enter a repository URL");
            foreach (var option in providers.Repositories) Options.Items.Add(option);
            Options.SelectedIndex = 0;
            Options.Visibility = Visibility.Visible;
        }
        Render(0);
    }

    private void Render(int index)
    {
        Summary.Text = $"Repositories  {plugins.Repositories.Count}      Providers  {plugins.Repositories.Sum(r => r.Scripts.Length)}";
        Manage.Visibility = plugins.Repositories.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        Installed.ItemsSource = plugins.Repositories.Select(r => $"{r.Name} · {new Uri(r.Address).Host}").ToArray();
        Installed.SelectedIndex = Math.Clamp(index, -1, Installed.Items.Count - 1);
    }

    private void Choose(object sender, SelectionChangedEventArgs args) =>
        Url.Visibility = Options.SelectedItem is ProviderChoice ? Visibility.Collapsed : Visibility.Visible;

    private void SelectRepository(object sender, SelectionChangedEventArgs args)
    {
        Scripts.ItemsSource = Repository?.Scripts;
        Scripts.SelectedIndex = Scripts.Items.Count == 0 ? -1 : 0;
    }

    private void SelectScript(object sender, SelectionChangedEventArgs args)
    {
        var script = Scripts.SelectedItem as Scraper;
        Active.IsChecked = script?.Enabled == true;
        Config.Password = script?.Settings ?? "";
    }

    private void Install(object sender, RoutedEventArgs args) => Run(ct => plugins.InstallAsync(
        Options.SelectedItem is ProviderChoice choice ? providers!.ResolveRepository(choice)
        : string.IsNullOrWhiteSpace(Url.Text) ? Repository?.Address ?? "" : Url.Text.Trim(), ct));

    private void Remove(object sender, RoutedEventArgs args)
    {
        if (Repository is { } item) Run(ct => plugins.RemoveAsync(item, ct));
    }

    private void Configure(object sender, RoutedEventArgs args)
    {
        if (Scripts.SelectedItem is Scraper script)
            Run(ct => plugins.ConfigureAsync(script, Active.IsChecked == true, Config.Password, ct));
    }

    private async void Run(Func<CancellationToken, Task> change)
    {
        if (active != null || lifetime.IsCancellationRequested) return;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        active = request;
        Status.Text = "";
        Progress.Visibility = Visibility.Visible;
        int index = Installed.SelectedIndex;
        try
        {
            await change(request.Token);
            if (lifetime.IsCancellationRequested) return;
            Render(Math.Max(0, index));
            Url.Text = "";
            Status.Text = "Plugins updated on this profile.";
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) when (ex is AccountException or StreamDiscoveryException) { Status.Text = ex.Message; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        { Status.Text = "Couldn't update plugins. Check local storage."; }
        finally { active = null; Progress.Visibility = Visibility.Collapsed; }
    }

    private void ClosingDialog(ContentDialog sender, ContentDialogClosingEventArgs args)
    {
        active?.Cancel();
        Config.Password = "";
    }
}
