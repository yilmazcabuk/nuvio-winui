using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Accounts;
using Nuvio.Application.Localization;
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
    private PluginRepository? pendingRemoval;
    private PluginRepository[] displayed = [];
    private PluginRepository? Repository => Installed.SelectedIndex is var index && index >= 0 &&
        index < displayed.Length ? displayed[index] : null;

    internal PluginDialog(ProfilePlugins plugins, ProfileProviders? providers, CancellationToken lifetime)
    {
        this.plugins = plugins;
        this.providers = providers;
        this.lifetime = lifetime;
        InitializeComponent();
        Home.ProfileDialogLayout.Apply(this, Editor);
        Config.Header = $"{UiStrings.Current[LabelKey.ComposeNavSettings]} (JSON)";
        Url.TextChanged += (_, _) => UpdateInstall();
        if (providers?.Repositories.Count > 0)
        {
            Options.Items.Add(UiStrings.Current[LabelKey.PluginsInputManifestPlaceholder]);
            foreach (var option in providers.Repositories) Options.Items.Add(option);
            Options.SelectedIndex = 0;
            Options.Visibility = Visibility.Visible;
        }
        Render(0);
    }

    private void Render(int index)
    {
        displayed = plugins.Repositories.ToArray();
        Summary.Text = $"{UiStrings.Current[LabelKey.PluginsSectionInstalledRepos]} · {displayed.Length}\n" +
            $"{UiStrings.Current[LabelKey.PluginsSectionProviders]} · {displayed.Sum(r => r.Scripts.Length)}";
        Manage.Visibility = displayed.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        var labels = displayed.Select(Describe).ToArray();
        var seen = new Dictionary<string, int>();
        for (int i = 0; i < labels.Length; i++)
        {
            var count = seen[labels[i]] = seen.GetValueOrDefault(labels[i]) + 1;
            if (count > 1) labels[i] += $" ({count})";
        }
        Installed.ItemsSource = labels;
        Installed.SelectedIndex = labels.Length == 0 ? -1 : Math.Clamp(index, 0, labels.Length - 1);
        UpdateInstall();
    }

    private static string Describe(PluginRepository item)
    {
        // A manifest can supply a URL as its name. Never echo paths, credentials or query strings.
        var name = item.Name?.Trim() ?? "";
        if (name.Length is 0 or > 120 || name.Any(c => char.IsControl(c) ||
            char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format || "/\\:@?#=%".Contains(c)))
            name = UiStrings.Current[LabelKey.PluginsRepoFallbackLabel];
        return Uri.TryCreate(item.Address, UriKind.Absolute, out var url) && url.Host.Length > 0
            ? $"{name} · \u2066{url.Host}\u2069" : name;
    }

    private void Choose(object sender, SelectionChangedEventArgs args)
    {
        Url.Visibility = Options.SelectedItem is ProviderChoice ? Visibility.Collapsed : Visibility.Visible;
        UpdateInstall();
    }

    private void UpdateInstall() =>
        InstallButton.Content = UiStrings.Current[Options.SelectedItem is ProviderChoice ||
            !string.IsNullOrWhiteSpace(Url.Text) || Repository == null ? LabelKey.ActionInstall : LabelKey.ActionRefresh];

    private void SelectRepository(object sender, SelectionChangedEventArgs args)
    {
        Scripts.ItemsSource = Repository?.Scripts;
        Scripts.SelectedIndex = Scripts.Items.Count == 0 ? -1 : 0;
        UpdateInstall();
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
        if (active != null || pendingRemoval != null || Repository is not { } item) return;
        pendingRemoval = item;
        Status.Visibility = Visibility.Collapsed;
        Prompt.Text = UiStrings.Current.Format(LabelKey.WindowsPluginRemoval, Installed.SelectedItem) +
            $"\n{UiStrings.Current[LabelKey.WindowsScripts]} · {item.Scripts.Length}";
        Confirmation.Visibility = Visibility.Visible;
        Fields.Visibility = Visibility.Collapsed;
        CloseButtonText = "";
        Keep.Focus(FocusState.Keyboard);
        Prompt.StartBringIntoView();
        FormFeedback.Announce(Prompt);
    }

    private void CancelRemoval(object sender, RoutedEventArgs args)
    {
        pendingRemoval = null;
        Confirmation.Visibility = Visibility.Collapsed;
        Fields.Visibility = Visibility.Visible;
        CloseButtonText = UiStrings.Current[LabelKey.ActionDone];
        RemoveButton.Focus(FocusState.Keyboard);
        RemoveButton.StartBringIntoView();
    }

    private void ConfirmRemoval(object sender, RoutedEventArgs args)
    {
        if (pendingRemoval is not { } target) return;
        CancelRemoval(sender, args);
        Run(ct => plugins.RemoveAsync(target, ct));
    }

    private void Configure(object sender, RoutedEventArgs args)
    {
        if (Scripts.SelectedItem is Scraper script)
            Run(ct => plugins.ConfigureAsync(script, Active.IsChecked == true, Config.Password, ct));
    }

    private async void Run(Func<CancellationToken, Task> change)
    {
        if (active != null || pendingRemoval != null || lifetime.IsCancellationRequested) return;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        active = request;
        Fields.IsEnabled = false;
        Status.Visibility = Visibility.Collapsed;
        Status.Text = "";
        Progress.Visibility = Visibility.Visible;
        int index = Installed.SelectedIndex;
        try
        {
            await change(request.Token);
            if (request.IsCancellationRequested) return;
            Render(Math.Max(0, index));
            Url.Text = "";
            Status.Text = UiStrings.Current[LabelKey.ActionSaved];
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) when (ex is AccountException or StreamDiscoveryException) { Status.Text = ex.Message; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        { Status.Text = UiStrings.Current[LabelKey.WindowsPluginError]; }
        finally
        {
            active = null;
            Progress.Visibility = Visibility.Collapsed;
            Fields.IsEnabled = true;
            if (Status.Text.Length > 0 && !request.IsCancellationRequested)
            {
                Status.Visibility = Visibility.Visible;
                Status.StartBringIntoView();
                FormFeedback.Announce(Status);
            }
        }
    }

    private void ClosingDialog(ContentDialog sender, ContentDialogClosingEventArgs args)
    {
        if (pendingRemoval != null && !lifetime.IsCancellationRequested && !this.DismissedOutside())
        {
            args.Cancel = true;
            CancelRemoval(this, new());
            return;
        }
        active?.Cancel();
        Config.Password = "";
    }
}
