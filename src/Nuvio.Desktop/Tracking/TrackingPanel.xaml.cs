using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Tracking;
using Nuvio.Domain.Tracking;

namespace Nuvio.Desktop.Tracking;

public sealed partial class TrackingPanel : UserControl
{
    private readonly TrackingService service;
    private readonly CancellationToken lifetime;
    private Tracker provider;
    private CancellationTokenSource? operation;
    private Func<CancellationToken, Task>? confirmation;
    private TrackingTitle[] titles = [];
    private TrackingList[] lists = [];
    private TrackingTitle? selected;
    private bool populating;
    private string NameOfService => provider == Tracker.MdbList ? "MDBList" : provider.ToString();
    private TrackingConnection? Account => service.Connection(provider);
    private TrackingList? CurrentList => Lists.SelectedIndex >= 0 && Lists.SelectedIndex < lists.Length
        ? lists[Lists.SelectedIndex] : null;

    public TrackingPanel(TrackingService tracking, CancellationToken lifetime)
    {
        service = tracking;
        this.lifetime = lifetime;
        InitializeComponent();
        Loaded += (_, _) => Run(service.InitializeAsync);
        Unloaded += (_, _) => { operation?.Cancel(); Secret.Password = ""; };
    }

    private void ResizeCards(object sender, SizeChangedEventArgs args)
    {
        var narrow = args.NewSize.Width < 320;
        var grid = (Grid)sender;
        grid.RowSpacing = narrow ? 8 : 0;
        for (var i = 0; i < grid.Children.Count; i++)
        {
            var button = (Button)grid.Children[i];
            Grid.SetRow(button, narrow ? i : 0);
            Grid.SetColumn(button, narrow ? 0 : i);
            Grid.SetColumnSpan(button, narrow ? 3 : 1);
            button.Height = narrow ? 50 : 90;
            ((StackPanel)button.Content).Orientation = narrow ? Orientation.Horizontal : Orientation.Vertical;
        }
    }

    private void Choose(object sender, RoutedEventArgs args)
    {
        provider = Enum.Parse<Tracker>((string)((Button)sender).Tag);
        Secret.Password = ClientId.Text = ExternalId.Text = "";
        NoticeText("");
        Render();
    }

    private void Render()
    {
        foreach (var (key, button, label) in new[] { (Tracker.Trakt, Trakt, TraktStatus), (Tracker.Simkl, Simkl, SimklStatus),
                     (Tracker.MdbList, MdbList, MdbListStatus) })
        {
            label.Text = service.Connection(key) == null ? "Connect" : "Connected";
            button.BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Microsoft.UI.Xaml.Application.Current.Resources[
                provider == key ? "Accent" : "FineBorder"];
        }

        var account = Account;
        Heading.Text = account == null ? $"Connect {NameOfService}" : $"{NameOfService} · {account.Name}";
        ConnectForm.Visibility = Show(account == null);
        Connected.Visibility = Show(account != null);
        Secret.Visibility = Show(provider == Tracker.Trakt);
        Instructions.Text = provider == Tracker.Trakt
            ? "Use the client ID and secret of your Trakt application. Approve this device on Trakt. Your Trakt password stays on its website."
            : $"Enter your {NameOfService} application client ID. Approve this device on {NameOfService} to link this profile.";
        if (account == null) return;
        var view = account.View;
        Summary.Text = $"{view.Lists.Length} lists · {view.Playback.Length} in progress · {view.Watched.Length} watched · {account.Pending} pending";
        OnHome.IsChecked = service.Source == provider;
        Report.IsChecked = account.Reports;
        var chosen = CurrentList?.Id;
        lists = [.. view.Lists, .. account.HiddenLists.Select(id => new TrackingList(id, "Hidden · " + id, false, []))];
        populating = true;
        Lists.ItemsSource = lists.Select(l => l.Name).Append("In progress").Append("Watched").ToArray();
        Lists.SelectedIndex = Math.Max(0, Array.FindIndex(lists, l => l.Id == chosen));
        populating = false;
        ShowList();
    }

    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private void ListChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!populating) ShowList();
    }

    private void ShowList()
    {
        if (Account is not { } account) return;
        var list = CurrentList;
        var progress = Lists.SelectedIndex == lists.Length;
        titles = list?.Titles ?? (progress ? account.View.Playback.Select(p => p.Title).ToArray() : account.View.Watched);
        Hidden.Visibility = Show(list != null);
        Hidden.IsChecked = list != null && account.HiddenLists.Contains(list.Id);
        AddTitle.Visibility = Show(list?.Writable == true);
        Items.ItemsSource = progress ? account.View.Playback.Select(p => $"{p.Title.Label} · {p.Percent:0}%").ToArray()
            : titles.Select(t => t.Label).ToArray();
        Items.SelectedIndex = titles.Length > 0 ? 0 : -1;
        Items.Visibility = Show(titles.Length > 0);
        ShowTitle();
    }

    private void ItemChanged(object sender, SelectionChangedEventArgs e) => ShowTitle();

    private void ShowTitle()
    {
        selected = Items.SelectedIndex >= 0 && Items.SelectedIndex < titles.Length ? titles[Items.SelectedIndex] : null;
        SelectedTitle.Text = selected?.Label ?? "No titles in this selection.";
        RemoveTitle.Visibility = Show(CurrentList?.Writable == true && selected != null && provider != Tracker.Simkl);
        Watch.Visibility = Show(selected != null && selected.Series == selected.HasEpisode);
        Watch.Content = IsWatched ? "Mark unwatched" : "Mark watched";
    }

    private bool IsWatched => selected != null && Account?.View.Watched.Any(selected.Matches) == true;

    private void Begin(object sender, RoutedEventArgs args)
    {
        var id = ClientId.Text;
        var secret = Secret.Password;
        if (string.IsNullOrWhiteSpace(id) || provider == Tracker.Trakt && string.IsNullOrWhiteSpace(secret))
        {
            NoticeText("Enter the application credentials first.");
            return;
        }
        Secret.Password = ClientId.Text = "";
        Run(async ct =>
        {
            await service.ConnectAsync(provider, id, secret, (code, url) => DispatcherQueue.TryEnqueue(() =>
            {
                if (!ct.IsCancellationRequested && operation != null)
                    NoticeText($"Open {url} and enter {code}. Waiting for approval…");
            }), ct);
            await service.RefreshAsync(provider, ct);
        });
    }

    private void Refresh(object sender, RoutedEventArgs args) => Run(ct => service.RefreshAsync(provider, ct));

    private void SourceChanged(object sender, RoutedEventArgs args) =>
        Run(ct => service.SetSourceAsync(OnHome.IsChecked == true ? provider : null, ct));

    private void ReportingChanged(object sender, RoutedEventArgs args) =>
        Run(ct => service.SetReportingAsync(provider, Report.IsChecked == true, ct));

    private void HideList(object sender, RoutedEventArgs args)
    {
        if (CurrentList is not { } list) return;
        var hide = Hidden.IsChecked == true;
        Run(async ct =>
        {
            await service.SetListHiddenAsync(provider, list.Id, hide, ct);
            if (!hide) await service.RefreshAsync(provider, ct);
        });
    }

    private void Add(object sender, RoutedEventArgs args)
    {
        if (CurrentList is not { } list) return;
        if (TrackingTitle.ExternalId(ExternalId.Text.Trim()) is not { } id)
        {
            NoticeText("Enter an IMDb ID such as tt1234567 or a TMDB ID such as tmdb:123.");
            return;
        }
        var title = new TrackingTitle(id, id, IsSeries.IsChecked == true);
        Run(ct => service.EditAsync(provider, title, TrackingAction.Add, list.Id, ct));
    }

    private void Remove(object sender, RoutedEventArgs args)
    {
        if (selected is { } item && CurrentList is { } list)
            Ask($"Remove {item.Name} from {list.Name}?", "Remove", ct =>
                service.EditAsync(provider, item, TrackingAction.Remove, list.Id, ct));
    }

    private void ChangeWatch(object sender, RoutedEventArgs args)
    {
        if (selected is not { } item) return;
        if (IsWatched) Ask($"Clear the watched mark for {item.Label} on {NameOfService}?", "Mark unwatched",
            ct => service.EditAsync(provider, item, TrackingAction.Unwatch, ct: ct));
        else Run(ct => service.EditAsync(provider, item, TrackingAction.Watch, ct: ct));
    }

    private void Disconnect(object sender, RoutedEventArgs args) =>
        Ask($"Disconnect {NameOfService}? This removes the saved connection, cached lists and {Account?.Pending} pending changes from this profile.",
            "Disconnect", ct => service.DisconnectAsync(provider, ct));

    private void Ask(string prompt, string label, Func<CancellationToken, Task> action)
    {
        confirmation = action;
        NoticeText(prompt);
        Proceed.Content = label;
        Confirm.Visibility = Visibility.Visible;
        Cards.IsEnabled = Connected.IsEnabled = false;
    }

    private void Confirmed(object sender, RoutedEventArgs args)
    {
        var action = confirmation;
        Declined(sender, args);
        if (action != null) Run(action);
    }

    private void Declined(object sender, RoutedEventArgs args)
    {
        confirmation = null;
        Confirm.Visibility = Visibility.Collapsed;
        Cards.IsEnabled = Connected.IsEnabled = true;
        NoticeText("");
    }

    private void Stop(object sender, RoutedEventArgs args) => operation?.Cancel();

    private void NoticeText(string text)
    {
        Notice.Text = text;
        Notice.Visibility = Show(text.Length > 0);
    }

    private async void Run(Func<CancellationToken, Task> action)
    {
        if (operation != null || lifetime.IsCancellationRequested) return;
        using var work = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        operation = work;
        Cards.IsEnabled = Connected.IsEnabled = ConnectForm.IsEnabled = false;
        Cancel.Visibility = Visibility.Visible;
        NoticeText("Working…");
        try
        {
            await action(work.Token);
            NoticeText("");
        }
        catch (OperationCanceledException) { NoticeText("Cancelled."); }
        catch (TrackingException error)
        {
            NoticeText(error.Reason switch
            {
                TrackingFailure.Expired => "Authorization expired. Connect this device again.",
                TrackingFailure.RateLimited => $"The service is busy. Try again in {error.RetrySeconds} seconds.",
                TrackingFailure.Storage => "Couldn’t open this profile’s protected tracking data.",
                TrackingFailure.Rejected => "The service could not confirm the change. Check your account before retrying.",
                TrackingFailure.InvalidInput => "Check the selected list and title ID.",
                _ => "Couldn’t refresh tracking. Saved lists and pending changes remain on this PC."
            });
        }
        finally
        {
            operation = null;
            Cancel.Visibility = Visibility.Collapsed;
            Cards.IsEnabled = Connected.IsEnabled = ConnectForm.IsEnabled = true;
            if (IsLoaded && !lifetime.IsCancellationRequested) Render();
        }
    }
}
