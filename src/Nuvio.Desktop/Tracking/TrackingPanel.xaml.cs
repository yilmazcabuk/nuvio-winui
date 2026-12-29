using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Localization;
using Nuvio.Application.Tracking;
using Nuvio.Domain.Tracking;

namespace Nuvio.Desktop.Tracking;

internal static class TrackerLabels
{
    public static string DisplayName(this Tracker provider) => provider == Tracker.MdbList ? "MDBList" : provider.ToString();
}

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
    private Tracker? renderedProvider;
    private bool populating;
    private string NameOfService => provider.DisplayName();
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

    private bool CardsEnabled
    {
        set => Trakt.IsEnabled = Simkl.IsEnabled = MdbList.IsEnabled = value;
    }

    private void Choose(object sender, RoutedEventArgs args)
    {
        var choice = Enum.Parse<Tracker>((string)((Button)sender).Tag);
        bool open = choice != provider || Editor.Visibility == Visibility.Collapsed;
        provider = choice;
        Secret.Password = ClientId.Text = ExternalId.Text = "";
        NoticeText("");
        Grid.SetRow(Editor, 2 + 2 * (int)provider);
        Editor.Visibility = Show(open);
        Render();
        if (open) DispatcherQueue.TryEnqueue(() => Editor.StartBringIntoView());
    }

    private void Render()
    {
        foreach (var (key, button) in new[] { (Tracker.Trakt, Trakt), (Tracker.Simkl, Simkl), (Tracker.MdbList, MdbList) })
        {
            var name = key.DisplayName();
            bool expanded = key == provider && Editor.Visibility == Visibility.Visible;
            var action = expanded ? LabelKey.WindowsCloseActions :
                service.Connection(key) == null ? LabelKey.ServersConnect : LabelKey.ComposeNavSettings;
            button.Content = $"{UiStrings.Current[action]} · {name}";
        }

        var account = Account;
        Heading.Text = account == null ? $"{UiStrings.Current[LabelKey.ServersConnect]} · {NameOfService}" :
            $"{NameOfService} · {account.Name}";
        ConnectForm.Visibility = Show(account == null);
        Connected.Visibility = Show(account != null);
        Secret.Visibility = Show(provider == Tracker.Trakt);
        Instructions.Text = UiStrings.Current[LabelKey.WindowsTrackerCredentials];
        if (account == null) { renderedProvider = null; return; }
        var view = account.View;
        Summary.Text = $"{UiStrings.Current[LabelKey.WindowsTrackerLists]} · {view.Lists.Length}\n" +
            $"{UiStrings.Current[LabelKey.WindowsTrackerProgress]} · {view.Playback.Length}\n" +
            $"{UiStrings.Current[LabelKey.LibraryWatchedFilterWatched]} · {view.Watched.Length}\n" +
            $"{UiStrings.Current[LabelKey.WindowsTrackerPending]} · {account.Pending}";
        OnHome.IsChecked = service.Source == provider;
        Report.IsChecked = account.Reports;
        var sameAccount = renderedProvider == provider;
        renderedProvider = provider;
        var previousIndex = sameAccount ? Lists.SelectedIndex : -1;
        var previousLists = lists;
        // Simkl's fixed list IDs are watch statuses. Other trackers can have user-named lists.
        string? Status(string id) => provider == Tracker.Simkl ? UiStrings.Current.WatchStatus(id) : null;
        lists = [
            .. view.Lists.Select(list => Status(list.Id) is { } name ? list with { Name = name } : list),
            .. account.HiddenLists.Select(id => new TrackingList(id,
                $"{UiStrings.Current[LabelKey.SettingsHomescreenHidden]} · {Status(id) ?? id}", false, []))
        ];
        populating = true;
        Lists.ItemsSource = lists.Select(l => l.Name).Append(UiStrings.Current[LabelKey.WindowsTrackerProgress])
            .Append(UiStrings.Current[LabelKey.LibraryWatchedFilterWatched]).ToArray();
        Lists.SelectedIndex = ListIndex(previousLists, previousIndex, lists);
        populating = false;
        ShowList(keepSelection: sameAccount);
    }

    // The final two entries are In progress and Watched even as the number of saved lists changes.
    private static int ListIndex(TrackingList[] previous, int index, TrackingList[] next)
    {
        if (index < 0) return 0;
        if (index >= previous.Length) return next.Length + index - previous.Length;
        var found = Array.FindIndex(next, item => item.Id == previous[index].Id);
        return found >= 0 ? found : Math.Clamp(index, 0, Math.Max(0, next.Length - 1));
    }

    private static int TitleIndex(TrackingTitle[] next, TrackingTitle? prior, int previousIndex)
    {
        if (next.Length == 0) return -1;
        var found = prior == null ? -1 : Array.FindIndex(next, prior.Matches);
        return found >= 0 ? found : Math.Clamp(previousIndex, 0, next.Length - 1);
    }

    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private void ListChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!populating) ShowList();
    }

    private void ShowList(bool keepSelection = false)
    {
        if (Account is not { } account) return;
        var list = CurrentList;
        var progress = Lists.SelectedIndex == lists.Length;
        titles = list?.Titles ?? (progress ? account.View.Playback.Select(p => p.Title).ToArray() : account.View.Watched);
        Hidden.Visibility = Show(list != null);
        Hidden.IsChecked = list != null && account.HiddenLists.Contains(list.Id);
        AddTitle.Visibility = Show(list?.Writable == true);
        var index = keepSelection ? TitleIndex(titles, selected, Items.SelectedIndex) : titles.Length > 0 ? 0 : -1;
        populating = true;
        Items.ItemsSource = progress ? account.View.Playback.Select(p => $"{p.Title.Label} · {p.Percent:0}%").ToArray()
            : titles.Select(t => t.Label).ToArray();
        Items.SelectedIndex = index;
        Items.Visibility = Show(titles.Length > 0);
        populating = false;
        ShowTitle();
    }

    private void ItemChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!populating) ShowTitle();
    }

    private void ShowTitle()
    {
        selected = Items.SelectedIndex >= 0 && Items.SelectedIndex < titles.Length ? titles[Items.SelectedIndex] : null;
        SelectedTitle.Text = selected?.Label ?? UiStrings.Current[LabelKey.CatalogEmptyTitle];
        RemoveTitle.Visibility = Show(CurrentList?.Writable == true && selected != null && provider != Tracker.Simkl);
        Watch.Visibility = Show(selected != null && selected.Series == selected.HasEpisode);
        Watch.Content = UiStrings.Current[IsWatched ? LabelKey.HeroMarkUnwatched : LabelKey.HeroMarkWatched];
    }

    private bool IsWatched => selected != null && Account?.View.Watched.Any(selected.Matches) == true;

    private void Begin(object sender, RoutedEventArgs args)
    {
        var id = ClientId.Text;
        var secret = Secret.Password;
        if (string.IsNullOrWhiteSpace(id) || provider == Tracker.Trakt && string.IsNullOrWhiteSpace(secret))
        {
            NoticeText(UiStrings.Current[LabelKey.WindowsTrackerCredentials]);
            return;
        }
        Secret.Password = ClientId.Text = "";
        Run(async ct =>
        {
            await service.ConnectAsync(provider, id, secret, (code, url) => DispatcherQueue.TryEnqueue(() =>
            {
                if (!ct.IsCancellationRequested && operation != null)
                    NoticeText($"{UiStrings.Current[LabelKey.SettingsDebridDeviceAuthInstructions]}\n\u2066{url}\u2069\n\u2066{code}\u2069\n{UiStrings.Current[LabelKey.ComposeAuthLinkWaiting]}");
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
            NoticeText($"{ExternalId.Header} · {ExternalId.PlaceholderText}");
            return;
        }
        var title = new TrackingTitle(id, id, IsSeries.IsChecked == true);
        Run(ct => service.EditAsync(provider, title, TrackingAction.Add, list.Id, ct));
    }

    private void Remove(object sender, RoutedEventArgs args)
    {
        if (selected is { } item && CurrentList is { } list)
            Ask(UiStrings.Current.Format(LabelKey.LibraryRemoveFromListMessage, item.Name, list.Name), UiStrings.Current[LabelKey.ActionRemove], ct =>
                service.EditAsync(provider, item, TrackingAction.Remove, list.Id, ct));
    }

    private void ChangeWatch(object sender, RoutedEventArgs args)
    {
        if (selected is not { } item) return;
        if (IsWatched) Ask($"{UiStrings.Current[LabelKey.HeroMarkUnwatched]} · {NameOfService}\n{item.Label}", UiStrings.Current[LabelKey.HeroMarkUnwatched],
            ct => service.EditAsync(provider, item, TrackingAction.Unwatch, ct: ct));
        else Run(ct => service.EditAsync(provider, item, TrackingAction.Watch, ct: ct));
    }

    private void Disconnect(object sender, RoutedEventArgs args) =>
        Ask(UiStrings.Current.Format(LabelKey.SettingsTrackingDisconnectTitle, NameOfService) + "\n" +
            UiStrings.Current.Format(LabelKey.WindowsPendingRemoval, Account?.Pending ?? 0),
            UiStrings.Current[LabelKey.SettingsDebridDisconnect], ct => service.DisconnectAsync(provider, ct));

    private void Ask(string prompt, string label, Func<CancellationToken, Task> action)
    {
        confirmation = action;
        NoticeText(prompt);
        Proceed.Content = label;
        Confirm.Visibility = Visibility.Visible;
        CardsEnabled = Connected.IsEnabled = false;
        Keep.Focus(FocusState.Keyboard);
        Confirm.StartBringIntoView();
        FormFeedback.Announce(Notice);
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
        CardsEnabled = Connected.IsEnabled = true;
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
        CardsEnabled = Connected.IsEnabled = ConnectForm.IsEnabled = false;
        Cancel.Visibility = Visibility.Visible;
        NoticeText($"{NameOfService}…");
        try
        {
            await action(work.Token);
            NoticeText("");
        }
        catch (OperationCanceledException) { NoticeText(UiStrings.Current[LabelKey.MovieStatusCancelled]); }
        catch (TrackingException error)
        {
            NoticeText(error.Reason switch
            {
                TrackingFailure.Expired => UiStrings.Current[LabelKey.WindowsTrackerReconnect],
                TrackingFailure.RateLimited => $"{UiStrings.Current[LabelKey.WindowsTrackerBusy]} ({TimeSpan.FromSeconds(error.RetrySeconds):c})",
                TrackingFailure.Storage => UiStrings.Current[LabelKey.WindowsTrackerStorage],
                TrackingFailure.Rejected or TrackingFailure.InvalidInput => UiStrings.Current[LabelKey.WindowsTrackerCheck],
                _ => UiStrings.Current[LabelKey.WindowsTrackerRefreshError]
            });
        }
        finally
        {
            operation = null;
            Cancel.Visibility = Visibility.Collapsed;
            CardsEnabled = Connected.IsEnabled = ConnectForm.IsEnabled = true;
            if (IsLoaded && !lifetime.IsCancellationRequested) Render();
        }
    }
}
