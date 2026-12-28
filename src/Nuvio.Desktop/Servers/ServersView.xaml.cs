using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Nuvio.Application.Localization;
using Nuvio.Application.Servers;
using Nuvio.Domain.Servers;
using global::Windows.System;
using global::Windows.UI.Core;

namespace Nuvio.Desktop.Servers;

public sealed partial class ServersView : UserControl, IBackTarget, ITitleBarSearch
{
    private readonly ServerService service;
    private ServerItem[] trail = [];
    private readonly System.Collections.ObjectModel.ObservableCollection<ServerRow> rows = [];
    private Func<Task>? retry;
    private CancellationTokenSource? work;
    private ServerIdentity? selected;
    private string? next;
    private bool editing;

    public event EventHandler? BackRequested;
    public event Action<ServerPlayback>? PlayRequested;
    public event Action? SearchContextChanged;
    public string SearchPlaceholder => editing || rows.Count == 0 ? "" : ITitleBarSearch.Placeholder(Header.Title);
    public string SearchText { get; private set; } = "";

    public void Search(string text)
    {
        SearchText = text;
        var term = text.Trim();
        Browser.ItemsSource = term.Length == 0 ? rows : rows.Where(row =>
            row.Label.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            row.Info.Contains(term, StringComparison.OrdinalIgnoreCase)).ToArray();
        SubtitlePanel.Visibility = Show(Browser.Items.Count == 0 || selected != null);
        Subheading.Text = rows.Count == 0
            ? UiStrings.Current[selected == null ? LabelKey.ServersEmpty : LabelKey.WindowsServersEmptyFolder]
            : Browser.Items.Count == 0 ? ITitleBarSearch.NoResults : selected?.ToString() ?? "";
    }

    public void SubmitSearch()
    {
        if (Browser.Items.Count > 0) Browser.Focus(FocusState.Keyboard);
    }

    public ServersView(ServerService service)
    {
        this.service = service;
        InitializeComponent();
        JellyfinHint.Text = UiStrings.Current.Format(LabelKey.ServersAddDescription, "Jellyfin");
        EmbyHint.Text = UiStrings.Current.Format(LabelKey.ServersAddDescription, "Emby");
        Browser.ItemsSource = rows;
        TypePicker.ItemsSource = Enum.GetNames<ServerKind>();
        TypePicker.SelectedIndex = 0;
    }

    private static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    private ServerKind Kind => (ServerKind)TypePicker.SelectedIndex;

    private async void EnterView(object sender, RoutedEventArgs args) => await LoadAsync(null, []);

    private void LeaveView(object sender, RoutedEventArgs args)
    {
        work?.Cancel();
        ClearSecrets();
    }

    private async Task RunAsync(Func<CancellationToken, Task> action, bool repeatable = true)
    {
        if (work != null) return;
        using var owner = new CancellationTokenSource();
        work = owner;
        retry = null;
        var ct = owner.Token;
        // Keep keyboard Back available while all child controls are disabled.
        Focus(FocusState.Programmatic);
        Status.Visibility = Retry.Visibility = Visibility.Collapsed;
        Pending.Visibility = Visibility.Visible;
        Pending.IsIndeterminate = true;
        Form.IsEnabled = Browser.IsEnabled = More.IsEnabled = Forget.IsEnabled = false;
        try { await action(ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            if (repeatable && IsLoaded) OfferRetry();
        }
        catch (Exception e) when (e is ServerException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            if (ct.IsCancellationRequested) return;
            Status.Text = UiStrings.Current[e is ServerException server ? server.Failure switch
            {
                ServerFailure.InvalidAddress => LabelKey.ServersErrorAddress,
                ServerFailure.Rejected when editing && Kind != ServerKind.Plex => LabelKey.ServersErrorAuth,
                ServerFailure.Expired => LabelKey.ServersSignInAgain,
                ServerFailure.Profile => LabelKey.WindowsServersSiloHint,
                ServerFailure.Unsupported => LabelKey.ServersFailureUnsupported,
                ServerFailure.Offline => LabelKey.ServersErrorUnreachable,
                _ => LabelKey.ServersErrorFailed
            } : LabelKey.WindowsServersStorage];
            Status.Visibility = Visibility.Visible;
            if (repeatable) OfferRetry();
        }
        finally
        {
            Pending.IsIndeterminate = false;
            Pending.Visibility = Visibility.Collapsed;
            Form.IsEnabled = Browser.IsEnabled = More.IsEnabled = Forget.IsEnabled = true;
            work = null;
            if (IsLoaded && FocusState != FocusState.Unfocused)
            {
                if (editing) TypePicker.Focus(FocusState.Programmatic);
                else if (Retry.Visibility == Visibility.Visible) Retry.Focus(FocusState.Programmatic);
                else Browser.Focus(FocusState.Programmatic);
            }
        }

        void OfferRetry()
        {
            // Capture the exact page or playback request. Never hold a login or replay a destructive operation.
            retry = () => RunAsync(action);
            Retry.Visibility = Visibility.Visible;
        }
    }

    private Task LoadAsync(ServerIdentity? server, ServerItem[] path, string? cursor = null) =>
        RunAsync(ct => BrowseAsync(server, path, cursor, ct));

    private async Task BrowseAsync(ServerIdentity? server, ServerItem[] path, string? cursor, CancellationToken ct)
    {
        // Commit navigation only after the request succeeds so Back can simply cancel slow requests.
        ServerRow[] page;
        string? following = null;
        if (server == null)
        {
            var servers = await service.ListAsync(ct);
            page = servers.Select(s => new ServerRow(s, null)).ToArray();
        }
        else
        {
            var result = await service.BrowseAsync(server.Id, path.LastOrDefault(), cursor, ct);
            page = result.Items.Select(item => new ServerRow(null, item)).ToArray();
            following = result.Next;
        }
        ct.ThrowIfCancellationRequested();
        selected = server;
        trail = path;
        next = following;
        editing = false;
        Form.Visibility = Visibility.Collapsed;
        DirectoryPanel.Visibility = Visibility.Visible;
        ConnectPanel.Visibility = Show(selected == null);
        Forget.Visibility = Show(selected != null && trail.Length == 0);
        Header.Title = trail.LastOrDefault()?.Name ?? selected?.Name ?? UiStrings.Current[LabelKey.ComposeSettingsPageMediaServers];
        if (cursor == null) rows.Clear();
        foreach (var row in page) rows.Add(row);
        Search(cursor == null ? "" : SearchText);
        SearchContextChanged?.Invoke();
        More.Visibility = Show(next != null);
    }

    private async void Choose(object sender, ItemClickEventArgs args)
    {
        if (work != null || args.ClickedItem is not ServerRow row) return;
        await OpenRowAsync(row);
    }

    private async Task OpenRowAsync(ServerRow row)
    {
        if (row.Connection != null) await LoadAsync(row.Connection, []);
        else if (row.Item is { Playable: false } folder)
            await LoadAsync(selected, [.. trail, folder]);
        else if (row.Item is { } item && selected is { } connection)
        {
            await RunAsync(async ct =>
            {
                var playback = await service.PlayAsync(connection.Id, item, ct);
                if (ct.IsCancellationRequested || PlayRequested == null)
                {
                    await playback.DisposeAsync();
                    return;
                }
                // Restore the row before the browser captures the return target for playback.
                Browser.IsEnabled = true;
                if (Browser.ContainerFromItem(row) is Control origin) origin.Focus(FocusState.Programmatic);
                PlayRequested(playback);
            });
        }
    }

    private void TypeChanged(object sender, SelectionChangedEventArgs args)
    {
        if (TypePicker.SelectedIndex < 0) return;
        ClearSecrets();
        Account.Visibility = Show(Kind != ServerKind.Plex);
        Profile.Visibility = Pin.Visibility = Show(Kind == ServerKind.Silo);
        Secret.Header = UiStrings.Current[Kind == ServerKind.Plex ? LabelKey.WindowsServersToken : LabelKey.ComposeAuthPassword];
        Hint.Text = Kind switch
        {
            ServerKind.Plex => UiStrings.Current[LabelKey.WindowsServersTokenHint],
            ServerKind.Silo => UiStrings.Current[LabelKey.WindowsServersSiloHint],
            _ => UiStrings.Current.Format(LabelKey.ServersSignInSubtitle, Kind)
        };
    }

    private void NewConnection(object sender, RoutedEventArgs args)
    {
        editing = true;
        SearchContextChanged?.Invoke();
        Header.Title = UiStrings.Current[LabelKey.ServersSectionAdd];
        if (sender is Button { Tag: string kind } && Enum.TryParse<ServerKind>(kind, out var selectedKind))
            TypePicker.SelectedIndex = (int)selectedKind;
        DirectoryPanel.Visibility = Status.Visibility = Retry.Visibility = Visibility.Collapsed;
        Form.Visibility = Visibility.Visible;
        TypePicker.Focus(FocusState.Programmatic);
    }

    private async void Connect(object sender, RoutedEventArgs args)
    {
        if (work != null) return;
        var login = new ServerLogin(Kind, Address.Text, Account.Text, Secret.Password, Profile.Text, Pin.Password);
        ClearSecrets();
        ServerIdentity? connection = null;
        await RunAsync(async ct => connection = await service.ConnectAsync(login, ct), repeatable: false);
        if (connection == null || !IsLoaded) return;
        editing = false;
        Form.Visibility = Visibility.Collapsed;
        DirectoryPanel.Visibility = Visibility.Visible;
        SearchContextChanged?.Invoke();
        await LoadAsync(connection, []);
    }

    private void ClearSecrets() => Secret.Password = Pin.Password = "";

    private async void ForgetConnection(object sender, RoutedEventArgs args)
    {
        if (selected == null || work != null) return;
        var title = UiStrings.Current[LabelKey.ServersRemoveConfirmTitle];
        var dialog = new ContentDialog
        {
            Style = DesignMetrics.Style("SystemSettingsDialog"),
            Title = new TextBlock { Style = DesignMetrics.Style("DialogHeading"), Text = title },
            XamlRoot = XamlRoot,
            Content = UiStrings.Current.Format(LabelKey.ServersRemoveConfirmMessage, selected.Name),
            PrimaryButtonText = UiStrings.Current[LabelKey.ServersRemove], CloseButtonText = UiStrings.Current[LabelKey.ActionCancel],
            DefaultButton = ContentDialogButton.Close
        };
        AutomationProperties.SetName(dialog, title);
        if (await dialog.ShowDismissibleAsync() != ContentDialogResult.Primary || !IsLoaded || selected == null) return;
        bool removed = false;
        await RunAsync(async ct =>
        {
            await service.ForgetAsync(selected.Id, ct);
            removed = true;
        }, repeatable: false);
        if (removed && IsLoaded)
        {
            selected = null;
            rows.Clear();
            Search("");
            SearchContextChanged?.Invoke();
            Forget.Visibility = More.Visibility = Visibility.Collapsed;
            await LoadAsync(null, []);
        }
    }

    private async void RetryRequest(object sender, RoutedEventArgs args)
    {
        if (retry != null) await retry();
    }
    private async void LoadMore(object sender, RoutedEventArgs args)
    {
        if (next != null) await LoadAsync(selected, trail, next);
    }

    public async void GoBack()
    {
        if (work != null) { work.Cancel(); return; }
        if (editing) { ClearSecrets(); await LoadAsync(null, []); }
        else if (trail.Length > 0) await LoadAsync(selected, trail[..^1]);
        else if (selected != null) await LoadAsync(null, []);
        else BackRequested?.Invoke(this, EventArgs.Empty);
    }

    private void Navigate(object sender, KeyRoutedEventArgs args)
    {
        if (TypePicker.IsDropDownOpen) return;
        bool altLeft = args.Key == VirtualKey.Left &&
            InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu).HasFlag(CoreVirtualKeyStates.Down);
        if (!altLeft && args.Key is not (VirtualKey.GoBack or VirtualKey.Escape or VirtualKey.GamepadB) &&
            (editing || args.Key != VirtualKey.Back)) return;
        args.Handled = true;
        if (!args.KeyStatus.WasKeyDown) GoBack();
    }

    private void MouseBack(object sender, PointerRoutedEventArgs args)
    {
        if (!args.GetCurrentPoint(this).Properties.IsXButton1Pressed) return;
        args.Handled = true;
        GoBack();
    }
}

public sealed record ServerRow(ServerIdentity? Connection, ServerItem? Item)
{
    public string Label => Connection?.Name ?? Item?.Name ?? "";
    public string Info => Connection is { } server ? $"{server.Kind}   •   {server.Account}"
        : Item is { Kind: ServerItemKind.Episode, Season: int season, Number: int episode }
            ? UiStrings.Current.Format(LabelKey.ComposePlayerEpisodeCodeFull, season, episode)
            : $"{UiStrings.Current[Item?.Kind switch
            {
                ServerItemKind.Library => LabelKey.ComposeNavLibrary,
                ServerItemKind.Series => LabelKey.MediaSeries,
                ServerItemKind.Movie => LabelKey.MediaMovie,
                ServerItemKind.Season => LabelKey.WindowsSeason,
                _ => LabelKey.StreamsEpisodeFallbackTitle
            }]}   {Item?.Year}".Trim();
    public string Icon => Connection != null ? "\uE968" : Item?.Playable == true ? "\uE768" : "\uE8B7";
    public override string ToString() => Label;
}
