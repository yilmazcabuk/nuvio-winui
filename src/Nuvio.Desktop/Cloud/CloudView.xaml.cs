using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Nuvio.Application.Localization;
using Nuvio.Application.Cloud;
using Nuvio.Application.Playback;
using Nuvio.Domain.Cloud;
using Windows.System;

namespace Nuvio.Desktop.Cloud;

internal sealed class CloudRow(CloudFile file)
{
    public CloudFile File => file;
    public string Name => file.Name;
    public string Play => "Play " + Name;
    public string Download => "Download " + Name;
    public string Detail => file.Collection + (file.Size is { } bytes ? $" · {bytes / 1048576d:N0} MB" : "");
}

public sealed partial class CloudView : UserControl, IBackTarget, ITitleBarSearch
{
    private readonly CloudLibrary cloud;
    private CloudListing? listing;
    private CloudFile[]? cached;
    private bool manage;
    private CancellationTokenSource? pending;
    private ContentDialog? dialog;
    public event EventHandler? BackRequested;
    public event Action<PlaybackRequest>? PlayRequested;
    public event Action<PlaybackRequest>? DownloadRequested;
    internal event Action? DownloadsRequested;
    public event Action? SearchContextChanged;
    public string SearchText { get; private set; } = "";
    public string SearchPlaceholder => ShowFiles ? ITitleBarSearch.Placeholder(UiStrings.Current[LabelKey.LibrarySourceCloud]) : "";
    private bool ShowFiles => !manage && listing is { Connected: true } && (listing.LibraryEnabled || cached != null);

    public void Search(string text)
    {
        SearchText = text;
        Filter();
    }

    public void SubmitSearch()
    {
        if (Files.Items.Count > 0) Files.Focus(FocusState.Keyboard);
    }

    public CloudView(CloudLibrary cloud)
    {
        this.cloud = cloud;
        InitializeComponent();
        Services.AccountRequested += ManageProvider;
        Services.PreferencesChanged += PreferencesChanged;
        Services.LearnRequested += ShowHelp;
    }

    private void ViewDownloads(object sender, RoutedEventArgs args) => DownloadsRequested?.Invoke();

    internal void NotifyDownload(string message, bool success)
    {
        Alert.Severity = success ? InfoBarSeverity.Success : InfoBarSeverity.Error;
        OpenDownloads.Visibility = success ? Visibility.Visible : Visibility.Collapsed;
        Alert.Message = message;
        Alert.IsOpen = true;
    }

    private void Opened(object sender, RoutedEventArgs e) => RefreshLibrary();

    private void FitHeader(object sender, SizeChangedEventArgs args)
    {
        var compact = args.NewSize.Width < 480;
        Grid.SetRow(Provider, compact ? 1 : 0);
        Grid.SetColumn(Provider, compact ? 0 : 1);
        Grid.SetColumnSpan(Provider, compact ? 3 : 1);
        Provider.Margin = compact ? new Thickness(0, DesignMetrics.Size("SpaceS"), 0, 0) : new Thickness(0);
    }

    private void Closed(object sender, RoutedEventArgs e)
    {
        dialog?.Hide();
        pending?.Cancel();
        pending = null;
    }

    public void GoBack()
    {
        if (dialog != null) return;
        if (pending == null && cached != null) Restore();
        else if (pending == null && manage) RefreshLibrary();
        else BackRequested?.Invoke(this, EventArgs.Empty);
    }

    private void HandleKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape || dialog != null) return;
        e.Handled = true;
        if (pending != null) pending.Cancel();
        else GoBack();
    }

    private void CancelRequest(object sender, RoutedEventArgs e) => pending?.Cancel();

    private void Toggle(bool busy)
    {
        Provider.IsEnabled = Account.IsEnabled = Services.IsEnabled = Files.IsEnabled = !busy;
        CacheButton.IsEnabled = RefreshButton.IsEnabled = !busy;
        Tools.Visibility = !busy && CanShowTools ? Visibility.Visible : Visibility.Collapsed;
        var restoreFocus = !busy && Cancel.FocusState != FocusState.Unfocused;
        Cancel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (busy) Cancel.Focus(FocusState.Programmatic);
        else if (restoreFocus && FocusManager.FindFirstFocusableElement(this) is Control target)
            target.Focus(FocusState.Programmatic);
    }

    private async void Run(Func<CancellationToken,Task> action)
    {
        if (pending != null || !IsLoaded) return;
        using var operation = new CancellationTokenSource();
        pending = operation;
        Alert.IsOpen = false;
        OpenDownloads.Visibility = Visibility.Collapsed;
        Status.Text = "Working…";
        Toggle(true);
        try { await action(operation.Token); }
        catch (OperationCanceledException) { }
        catch (CloudException error)
        {
            if (pending != operation) return;
            Alert.Severity = InfoBarSeverity.Error;
            Alert.Message = error.Message;
            Alert.IsOpen = true;
        }
        finally
        {
            if (pending == operation)
            {
                if (listing != null)
                {
                    Provider.SelectedIndex = (int)listing.Provider;
                    Services.Render(listing);
                }
                pending = null;
                Toggle(false);
                Label();
            }
        }
    }

    private void Label()
    {
        Status.Text = cached != null ? "Cached files" : Services.Visibility == Visibility.Visible ? "" : "My files";
    }

    private async Task ShowAsync(CloudListing value, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        manage = false;
        Render(value);
        if (value.Connected && value.LibraryEnabled)
        {
            Status.Text = "Updating files…";
            var fresh = await cloud.RefreshAsync(ct);
            ct.ThrowIfCancellationRequested();
            Render(fresh);
        }
    }

    private bool CanShowTools => ShowFiles || !manage && listing is { Connected: true, ResolvingEnabled: true };

    private void Render(CloudListing result, CloudFile[]? cachedFiles = null)
    {
        if (listing?.Provider != result.Provider || listing?.Connected != result.Connected || cached != cachedFiles)
            SearchText = "";
        cached = cachedFiles;
        listing = result;
        Provider.SelectedIndex = (int)result.Provider;
        Services.Render(result);
        var showFiles = ShowFiles;
        Services.Visibility = showFiles ? Visibility.Collapsed : Visibility.Visible;
        Account.Visibility = manage || showFiles ? Visibility.Visible : Visibility.Collapsed;
        Provider.Visibility = listing.Accounts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Tools.Visibility = pending == null && CanShowTools ? Visibility.Visible : Visibility.Collapsed;
        RefreshButton.Visibility = showFiles && listing.LibraryEnabled ? Visibility.Visible : Visibility.Collapsed;
        CacheButton.Visibility = listing.ResolvingEnabled ? Visibility.Visible : Visibility.Collapsed;
        Filter();
        SearchContextChanged?.Invoke();
    }

    private void Filter()
    {
        if (!ShowFiles || listing == null)
        {
            Files.Visibility = Empty.Visibility = Visibility.Collapsed;
            Files.ItemsSource = null;
            return;
        }
        var term = SearchText.Trim();
        var rows = (cached ?? listing.Files).Where(file =>
            file.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            file.Collection.Contains(term, StringComparison.OrdinalIgnoreCase)).Select(file => new CloudRow(file)).ToArray();
        Files.ItemsSource = rows;
        Files.Visibility = rows.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Heading.Text = term != "" ? ITitleBarSearch.NoResults : "No videos yet";
        Hint.Text = term != "" ? "Try another file or folder name." : "Refresh after adding a video to your provider.";
        if (term == "" && rows.FirstOrDefault(row => row.File.StableKey == listing.Selected) is { } last)
            Files.ScrollIntoView(last);
    }

    private void SwitchProvider(object sender, SelectionChangedEventArgs e)
    {
        var provider = (CloudProvider)Provider.SelectedIndex;
        if (listing?.Provider != provider && Enum.IsDefined(provider))
            Run(async ct => await ShowAsync(await cloud.SelectAsync(provider, ct), ct));
    }

    private void Refresh(object sender, RoutedEventArgs e) => RefreshLibrary();

    private void RefreshLibrary() =>
        Run(async ct => await ShowAsync(await cloud.OpenAsync(ct), ct));

    private void Restore()
    {
        if (listing != null) Render(listing);
        Label();
    }

    private async Task<ContentDialogResult> PromptAsync(string title, object content, string primary, string secondary = "")
    {
        if (!IsLoaded || dialog != null) return ContentDialogResult.None;
        dialog = new ContentDialog
        {
            Style = DesignMetrics.Style("SystemSettingsDialog"),
            Title = new TextBlock { Style = DesignMetrics.Style("DialogHeading"), Text = title },
            XamlRoot = XamlRoot, Content = content, PrimaryButtonText = primary,
            SecondaryButtonText = secondary, CloseButtonText = UiStrings.Current[LabelKey.ActionCancel], DefaultButton = ContentDialogButton.Close
        };
        AutomationProperties.SetName(dialog, title);
        try { return await dialog.ShowDismissibleAsync(); }
        finally { dialog = null; }
    }

    private void AccountClick(object sender, RoutedEventArgs e)
    {
        if (manage)
        {
            RefreshLibrary();
            return;
        }
        manage = true;
        Restore();
    }

    private void PreferencesChanged(bool library, bool resolve) => Run(async ct =>
    {
        var value = await cloud.ConfigureAsync(library, resolve, ct);
        if (value.Connected && library && listing?.LibraryEnabled != true) await ShowAsync(value, ct);
        else
        {
            if (!library) manage = false;
            Render(value);
        }
    });

    private async void ShowHelp() => await PromptAsync("Connected services",
        "Use an API key or request a device code. For Premiumize device codes, supply your registered client ID. " +
        "Choose a provider above the file list. Resolve playable links enables the Debrid action for magnets or torrent hashes. " +
        "A cache check sends only the hash to your provider. Opening a result can add it to your cloud.", "OK");

    private async void ManageProvider(CloudProvider provider)
    {
        if (listing == null) return;
        if (listing.Accounts.Contains(provider))
        {
            if (await PromptAsync($"Disconnect {provider}?", "This removes the saved connection and file list from this profile. " +
                "Your cloud files and local downloads stay in place.", "Disconnect") == ContentDialogResult.Primary)
                Run(async ct => await ShowAsync(await cloud.DisconnectAsync(provider, ct), ct));
            return;
        }
        var key = new PasswordBox { Style = DesignMetrics.Style("DialogPasswordBox"), Header = "API key or access token", MaxLength = 4096 };
        var client = new TextBox
        {
            Style = DesignMetrics.Style("DialogTextBox"), Header = "Client ID for device sign-in", MaxLength = 256,
            Visibility = provider == CloudProvider.Premiumize ? Visibility.Visible : Visibility.Collapsed
        };
        var hint = new TextBlock
        {
            Style = DesignMetrics.Style("SecondaryBody"),
            Text = "Enter a key or request a device code. Windows protects this connection for this profile."
        };
        var content = new StackPanel { Spacing = DesignMetrics.Size("SpaceM"), Children = { key, client, hint } };
        var choice = await PromptAsync("Connect " + (provider == CloudProvider.Torbox ? "TorBox" : "Premiumize"),
            content, "Use key", "Device code");
        if (choice == ContentDialogResult.Primary)
            Run(async ct => await ShowAsync(await cloud.ConnectAsync(provider, key.Password, ct), ct));
        else if (choice == ContentDialogResult.Secondary)
            Run(async ct =>
            {
                var code = new Progress<DeviceCode>(value =>
                {
                    if (pending?.Token == ct && !ct.IsCancellationRequested)
                        Status.Text = $"Visit {value.VerificationUrl} and enter {value.UserCode}";
                });
                await ShowAsync(await cloud.AuthorizeAsync(provider, client.Text, code, ct), ct);
            });
        key.Password = "";
    }

    private async void Debrid(object sender, RoutedEventArgs e)
    {
        var source = new TextBox { Style = DesignMetrics.Style("DialogTextBox"), Header = "Magnet or torrent hash", MaxLength = 8192 };
        var hint = new TextBlock { Style = DesignMetrics.Style("SecondaryBody"), Text = "Only the torrent hash is sent to your provider." };
        var form = new StackPanel { Spacing = DesignMetrics.Size("SpaceM"), Children = { source, hint } };
        if (await PromptAsync("Check debrid cache", form, "Check") != ContentDialogResult.Primary) return;
        Run(async ct =>
        {
            var match = await cloud.IsCachedAsync(source.Text, ct);
            ct.ThrowIfCancellationRequested();
            if (!match) throw new CloudException("This video is not cached.");
            if (await PromptAsync("Cached video", listing?.Provider == CloudProvider.Torbox
                ? "Opening these files may add the torrent to your TorBox cloud."
                : "Open the cached files with Premiumize?", "Open files") != ContentDialogResult.Primary) return;
            var files = await cloud.OpenCachedAsync(source.Text, ct);
            ct.ThrowIfCancellationRequested();
            if (listing != null) Render(listing, files);
        });
    }

    private void Play(object sender, RoutedEventArgs e) => Resolve(sender, false);
    private void Download(object sender, RoutedEventArgs e) => Resolve(sender, true);
    private void Resolve(object sender, bool download)
    {
        var origin = (Button)sender;
        var file = ((CloudRow)origin.DataContext).File;
        Run(async ct =>
        {
            var request = await cloud.PlaybackAsync(file, ct);
            ct.ThrowIfCancellationRequested();
            // The profile browser remembers this control for Back and after enqueueing.
            Files.IsEnabled = true;
            if (origin.DataContext is CloudRow row && row.File == file) origin.Focus(FocusState.Programmatic);
            if (download) DownloadRequested?.Invoke(request);
            else PlayRequested?.Invoke(request);
        });
    }
}
