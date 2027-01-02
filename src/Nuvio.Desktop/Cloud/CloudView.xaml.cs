using Microsoft.UI.Xaml;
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
    public string Play => UiStrings.Current.Format(LabelKey.WindowsActionTarget, UiStrings.Current[LabelKey.ActionPlay], Name);
    public string Download => UiStrings.Current.Format(LabelKey.WindowsActionTarget, UiStrings.Current[LabelKey.AudioSyncModelDownload], Name);
    public string Detail => file.Collection + (file.Size is { } bytes ? $" · {bytes / 1048576d:N0} MB" : "");
}

public sealed partial class CloudView : UserControl, IBackTarget, ITitleBarSearch
{
    private static UiStrings Strings => UiStrings.Current;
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
        if (!e.KeyStatus.WasKeyDown) EscapeSearch();
    }

    public bool EscapeSearch()
    {
        if (dialog != null) return false;
        if (SearchText.Length > 0)
        {
            Search("");
            SearchContextChanged?.Invoke();
        }
        else if (pending != null) pending.Cancel();
        else GoBack();
        return true;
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
        Status.Text = UiStrings.Current[LabelKey.PartyLoading];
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
        Status.Text = cached != null ? UiStrings.Current[LabelKey.WindowsCachedFiles] :
            Services.Visibility == Visibility.Visible ? "" : UiStrings.Current[LabelKey.WindowsMyFiles];
    }

    private async Task ShowAsync(CloudListing value, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        manage = false;
        Render(value);
        if (value.Connected && value.LibraryEnabled)
        {
            Status.Text = UiStrings.Current[LabelKey.PartyLoading];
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
        Heading.Text = term != "" ? ITitleBarSearch.NoResults : UiStrings.Current[LabelKey.WindowsNoVideos];
        Hint.Text = UiStrings.Current[term != "" ? LabelKey.WindowsCloudSearchHint : LabelKey.WindowsCloudEmptyHint];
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
        dialog = DialogPresentation.Prompt(XamlRoot, title, content, primary, secondary);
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

    private async void ShowHelp() => await PromptAsync(Strings[LabelKey.SettingsDebridSectionTitle],
        $"{Strings[LabelKey.WindowsCloudKey]} / {Strings[LabelKey.WindowsCloudCode]}\n{Strings[LabelKey.WindowsCloudSignIn]}\n\n" +
        $"{Strings[LabelKey.SettingsDebridEnable]} · Debrid\n{Strings[LabelKey.SettingsDebridEnableDescription]} " +
        Strings[LabelKey.WindowsCloudHashHint], Strings[LabelKey.ActionDone]);

    private async void ManageProvider(CloudProvider provider)
    {
        if (listing == null) return;
        var name = provider == CloudProvider.Torbox ? "TorBox" : "Premiumize";
        if (listing.Accounts.Contains(provider))
        {
            if (await PromptAsync(Strings.Format(LabelKey.SettingsTrackingDisconnectTitle, name),
                Strings[LabelKey.WindowsCloudDisconnect], Strings[LabelKey.SettingsDebridDisconnect]) == ContentDialogResult.Primary)
                Run(async ct => await ShowAsync(await cloud.DisconnectAsync(provider, ct), ct));
            return;
        }
        var key = new PasswordBox { Style = DesignMetrics.Style("DialogPasswordBox"), Header = Strings[LabelKey.WindowsCloudKey], MaxLength = 4096 };
        var client = new TextBox
        {
            Style = DesignMetrics.Style("DialogTextBox"), Header = Strings[LabelKey.WindowsTrackerClientId], MaxLength = 256,
            Visibility = provider == CloudProvider.Premiumize ? Visibility.Visible : Visibility.Collapsed
        };
        var hint = new TextBlock
        {
            Style = DesignMetrics.Style("SecondaryBody"),
            Text = Strings[LabelKey.WindowsCloudSignIn]
        };
        var content = new StackPanel { Spacing = DesignMetrics.Size("SpaceM"), Children = { key, client, hint } };
        var choice = await PromptAsync(Strings.Format(LabelKey.WindowsActionTarget, Strings[LabelKey.ServersConnect], name),
            content, Strings[LabelKey.ServersConnect], Strings[LabelKey.WindowsCloudCode]);
        if (choice == ContentDialogResult.Primary)
            Run(async ct => await ShowAsync(await cloud.ConnectAsync(provider, key.Password, ct), ct));
        else if (choice == ContentDialogResult.Secondary)
            Run(async ct =>
            {
                var code = new Progress<DeviceCode>(value =>
                {
                    if (pending?.Token == ct && !ct.IsCancellationRequested)
                        Status.Text = $"{Strings[LabelKey.SettingsDebridDeviceAuthInstructions]}\n{value.VerificationUrl} · {value.UserCode}";
                });
                await ShowAsync(await cloud.AuthorizeAsync(provider, client.Text, code, ct), ct);
            });
        key.Password = "";
    }

    private async void Debrid(object sender, RoutedEventArgs e)
    {
        var source = new TextBox { Style = DesignMetrics.Style("DialogTextBox"), Header = Strings[LabelKey.WindowsCloudHash], MaxLength = 8192 };
        var hint = new TextBlock { Style = DesignMetrics.Style("SecondaryBody"), Text = Strings[LabelKey.WindowsCloudHashHint] };
        var form = new StackPanel { Spacing = DesignMetrics.Size("SpaceM"), Children = { source, hint } };
        if (await PromptAsync("Debrid", form, Strings[LabelKey.WindowsCloudCheck]) != ContentDialogResult.Primary) return;
        Run(async ct =>
        {
            var match = await cloud.IsCachedAsync(source.Text, ct);
            ct.ThrowIfCancellationRequested();
            if (!match) throw new CloudException(Strings[LabelKey.WindowsCloudMiss]);
            if (await PromptAsync(Strings[LabelKey.WindowsCachedFiles], listing?.Provider == CloudProvider.Torbox
                ? Strings[LabelKey.WindowsCloudTorboxHint]
                : Strings.Format(LabelKey.WindowsOpenInPlayer, "Premiumize"), Strings[LabelKey.WindowsCloudOpen]) != ContentDialogResult.Primary) return;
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
