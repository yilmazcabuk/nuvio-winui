using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Nuvio.Application.Servers;
using Nuvio.Domain.Servers;
using global::Windows.System;
using global::Windows.UI.Core;

namespace Nuvio.Desktop.Servers;

public sealed partial class ServersView : UserControl, IBackTarget
{
    private readonly ServerService service;
    private readonly List<ServerItem> trail = [];
    private readonly List<ServerRow> rows = [];
    private CancellationTokenSource? work;
    private ServerIdentity? selected;
    private string? next;
    private bool editing;

    public event EventHandler? BackRequested;
    public event Action<ServerPlayback>? PlayRequested;

    public ServersView(ServerService service)
    {
        this.service = service;
        InitializeComponent();
        TypePicker.ItemsSource = Enum.GetNames<ServerKind>();
        TypePicker.SelectedIndex = 0;
    }

    private static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    private ServerKind Kind => (ServerKind)TypePicker.SelectedIndex;

    private async void EnterView(object sender, RoutedEventArgs args) => await LoadAsync();

    private void LeaveView(object sender, RoutedEventArgs args)
    {
        work?.Cancel();
        ClearSecrets();
    }

    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (work != null) return;
        using var owner = new CancellationTokenSource();
        work = owner;
        var ct = owner.Token;
        // Keep keyboard Back available while all child controls are disabled.
        Focus(FocusState.Programmatic);
        Status.Visibility = Retry.Visibility = Visibility.Collapsed;
        Pending.Visibility = Visibility.Visible;
        Pending.IsIndeterminate = true;
        Form.IsEnabled = Browser.IsEnabled = More.IsEnabled = Forget.IsEnabled = false;
        try { await action(ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception e) when (e is ServerException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            if (ct.IsCancellationRequested) return;
            Status.Text = e is ServerException ? e.Message : "Could not read or save this profile’s media servers.";
            Status.Visibility = Visibility.Visible;
            Retry.Visibility = Show(!editing);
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
    }

    private Task LoadAsync(bool append = false) => RunAsync(ct => BrowseAsync(append, ct));

    private async Task BrowseAsync(bool append, CancellationToken ct)
    {
        editing = false;
        Form.Visibility = Visibility.Collapsed;
        DirectoryPanel.Visibility = Visibility.Visible;
        ConnectPanel.Visibility = Show(selected == null);
        SubtitlePanel.Visibility = Visibility.Visible;
        Forget.Visibility = Show(selected != null && trail.Count == 0);
        Heading.Text = trail.LastOrDefault()?.Name ?? selected?.Name ?? "SERVERS";
        Heading.FontSize = selected == null ? 12.5 : 23;
        Heading.CharacterSpacing = selected == null ? 92 : 0;
        Heading.Foreground = (Microsoft.UI.Xaml.Media.Brush)global::Microsoft.UI.Xaml.Application.Current.Resources[
            selected == null ? "SecondaryText" : "PrimaryText"];
        Subheading.Text = selected?.ToString() ?? "Choose a saved server or connect a new one.";
        if (!append)
        {
            rows.Clear();
            Browser.ItemsSource = null;
            More.Visibility = Visibility.Collapsed;
        }
        if (selected == null)
        {
            var servers = await service.ListAsync(ct);
            ct.ThrowIfCancellationRequested();
            rows.AddRange(servers.Select(s => new ServerRow(s, null)));
            next = null;
        }
        else
        {
            var result = await service.BrowseAsync(selected.Id, trail.LastOrDefault(), append ? next : null, ct);
            ct.ThrowIfCancellationRequested();
            rows.AddRange(result.Items.Select(item => new ServerRow(null, item)));
            next = result.Next;
        }
        Browser.ItemsSource = rows.ToArray();
        SubtitlePanel.Visibility = Show(rows.Count == 0 || selected != null);
        More.Visibility = Show(next != null);
        if (rows.Count == 0) Subheading.Text = selected == null
            ? "No servers connected yet."
            : "No playable items in this library.";
    }

    private async void Choose(object sender, ItemClickEventArgs args)
    {
        if (work != null || args.ClickedItem is not ServerRow row) return;
        if (row.Connection != null)
        {
            selected = row.Connection;
            await LoadAsync();
        }
        else if (row.Item is { Playable: false } folder)
        {
            trail.Add(folder);
            await LoadAsync();
        }
        else if (row.Item is { } item && selected is { } connection)
        {
            await RunAsync(async ct =>
            {
                var playback = await service.PlayAsync(connection.Id, item, ct);
                if (ct.IsCancellationRequested || PlayRequested == null) await playback.DisposeAsync();
                else PlayRequested(playback);
            });
        }
    }

    private void TypeChanged(object sender, SelectionChangedEventArgs args)
    {
        if (TypePicker.SelectedIndex < 0) return;
        ClearSecrets();
        Account.Visibility = Show(Kind != ServerKind.Plex);
        Profile.Visibility = Pin.Visibility = Show(Kind == ServerKind.Silo);
        Secret.Header = Kind == ServerKind.Plex ? "Plex server token" : "Password";
        Hint.Text = Kind switch
        {
            ServerKind.Plex => "Use a Plex Media Server address and an authorized Plex token. This profile stores the token on this PC.",
            ServerKind.Silo => "If your Silo account has multiple profiles, enter the exact profile name. Only session tokens are saved on this PC.",
            _ => "Only the session token is saved on this PC. Sign in again if your server expires the session."
        };
    }

    private void NewConnection(object sender, RoutedEventArgs args)
    {
        editing = true;
        Heading.Text = "Connect a server";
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
        await RunAsync(async ct =>
        {
            var connection = await service.ConnectAsync(login, ct);
            ct.ThrowIfCancellationRequested();
            selected = connection;
            await BrowseAsync(false, ct);
        });
    }

    private void ClearSecrets() => Secret.Password = Pin.Password = "";

    private async void ForgetConnection(object sender, RoutedEventArgs args)
    {
        if (selected == null || work != null) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = "Forget this server?", Content = "This removes its saved session from this profile on this PC.",
            PrimaryButtonText = "Forget", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || !IsLoaded || selected == null) return;
        await RunAsync(async ct =>
        {
            await service.ForgetAsync(selected.Id, ct);
            ct.ThrowIfCancellationRequested();
            selected = null;
            await BrowseAsync(false, ct);
        });
    }

    private async void RetryRequest(object sender, RoutedEventArgs args) => await LoadAsync();
    private async void LoadMore(object sender, RoutedEventArgs args) => await LoadAsync(true);

    public async void GoBack()
    {
        if (work != null) { work.Cancel(); BackRequested?.Invoke(this, EventArgs.Empty); return; }
        if (editing) { editing = false; ClearSecrets(); }
        else if (trail.Count > 0) trail.RemoveAt(trail.Count - 1);
        else if (selected != null) selected = null;
        else { BackRequested?.Invoke(this, EventArgs.Empty); return; }
        await LoadAsync();
    }

    private void Navigate(object sender, KeyRoutedEventArgs args)
    {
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
        : Item is { Kind: ServerItemKind.Episode } episode ? $"S{episode.Season} E{episode.Number}"
        : $"{Item?.Kind}   {Item?.Year}".Trim();
    public string Icon => Connection != null ? "\uE968" : Item?.Playable == true ? "\uE768" : "\uE8B7";
    public override string ToString() => Label;
}
