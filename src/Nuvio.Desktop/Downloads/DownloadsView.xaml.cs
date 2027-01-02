using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Nuvio.Application.Downloads;
using Nuvio.Application.Localization;
using Nuvio.Application.Playback;
using Nuvio.Domain.Downloads;
using Nuvio.Domain.Settings;
using Nuvio.Windows.Downloads;
using Windows.System;

namespace Nuvio.Desktop.Downloads;

internal sealed class DownloadRow(Download item) : ObservableObject
{
    public Download Item { get; private set; } = item;
    public string Name => Item.Session.Title;
    public string Icon => Item.Session.SeasonNumber.HasValue ? "\uE7F4" : "\uE714";
    public bool Available => Item.Status != DownloadStatus.Removing;
    public bool UnknownSize => Item.Status == DownloadStatus.Downloading && Item.Total == null;
    public double Percent => Item.Percent;
    public Visibility Progress => Item.CanPause || Item.CanResume ? Visibility.Visible : Visibility.Collapsed;
    public string ActionIcon => Item.CanPause ? "\uE769" : Item.Status == DownloadStatus.Failed ? "\uE72C" : "\uE768";
    private static UiStrings Strings => UiStrings.Current;
    public string More => Strings.Format(LabelKey.WindowsActionTarget, Strings[LabelKey.DetailsActionsMenuLabel], Name);
    public string Action => Strings.Format(LabelKey.WindowsActionTarget, Strings[Item.CanPause ? LabelKey.ComposeActionPause :
        Item.Status == DownloadStatus.Failed ? LabelKey.ActionRetry : Item.CanResume ? LabelKey.ActionResume : LabelKey.ActionPlay], Name);
    public string Status => Item.Status switch
    {
        DownloadStatus.Completed => $"{Source} · {FormatBytes(Item.Bytes)}" + (Item.CaptionLanguage is { } lang
            ? $" · {Strings[LabelKey.ComposePlayerSubtitles]} ({UiStrings.LanguageName(lang)})" : ""),
        DownloadStatus.Failed => Strings[LabelKey.UpdatesDownloadFailed] + (Item.Error is { } error ? $" · {error}" : ""),
        _ => $"{State} · {FormatBytes(Item.Bytes)}" + (Item.Total is long size ? $" / {FormatBytes(size)}" : "")
    };
    private string Source => Item.Kind switch
    {
        DownloadKind.Torrent => Strings[LabelKey.WindowsTorrent],
        DownloadKind.Usenet => "Usenet",
        _ => Strings[LabelKey.WindowsDirectVideo]
    };
    private string State => Strings[Item.Status switch
    {
        DownloadStatus.Downloading => LabelKey.WindowsDownloading,
        DownloadStatus.Paused => LabelKey.PartyPaused,
        DownloadStatus.Removing => LabelKey.WindowsRemoving,
        _ => LabelKey.WindowsQueued
    }];

    private static string FormatBytes(long value) => value switch
    {
        >= 1073741824 => $"{value / 1073741824d:F2} GB",
        >= 1048576 => $"{value / 1048576d:F1} MB",
        _ => $"{value / 1024d:F0} KB"
    };

    public void Update(Download next)
    {
        if (Item == next) return;
        Item = next;
        OnPropertyChanged(string.Empty);
    }
}

public sealed partial class DownloadsView : UserControl, IBackTarget, ITitleBarSearch
{
    private readonly DownloadQueue queue;
    private readonly ObservableCollection<DownloadRow> pending = [];
    private readonly ObservableCollection<DownloadRow> finished = [];
    private IReadOnlyList<Download> downloads = [];
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private bool refreshing;
    private CancellationTokenSource? lifetime;
    private ContentDialog? dialog;
    private bool fullscreen;
    public event Action? ToggleFullscreen;
    public event EventHandler? BackRequested;
    public event Action<PlaybackRequest>? PlayRequested;
    public event Action? SearchContextChanged;
    public string SearchPlaceholder => ITitleBarSearch.Placeholder(UiStrings.Current[LabelKey.ComposeSettingsRootDownloadsTitle]);
    public string SearchText { get; private set; } = "";

    public void Search(string text)
    {
        SearchText = text;
        Filter();
        ContentList.ChangeView(null, 0, null, disableAnimation: true);
    }

    public void SubmitSearch()
    {
        var matches = pending.Count > 0 ? Active : Finished;
        if (FocusManager.FindFirstFocusableElement(matches) is Control first) first.Focus(FocusState.Keyboard);
    }

    public DownloadsView(DownloadQueue queue)
    {
        this.queue = queue;
        InitializeComponent();
        Active.ItemsSource = pending;
        Finished.ItemsSource = finished;
        timer.Tick += async (_, _) => await RefreshAsync();
    }

    private async void Opened(object sender, RoutedEventArgs e)
    {
        lifetime = new();
        NewDownload.Focus(FocusState.Programmatic);
        await RefreshAsync();
    }

    internal async void RefreshOnReturn() => await RefreshAsync();

    private void Closed(object sender, RoutedEventArgs e)
    {
        timer.Stop();
        dialog?.Hide();
        lifetime?.Cancel();
        lifetime?.Dispose();
        lifetime = null;
    }

    public void GoBack()
    {
        if (dialog == null) BackRequested?.Invoke(this, EventArgs.Empty);
    }

    private void FitHeader(object sender, SizeChangedEventArgs args)
    {
        var compact = args.NewSize.Width < 480;
        ShowFolder.Visibility = Fullscreen.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        MoreCommands.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
    }

    public void SetFullscreen(bool enabled)
    {
        fullscreen = enabled;
        Enlarge.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        Reduce.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        var action = UiStrings.Current[enabled ? LabelKey.ActionExitFullscreen : LabelKey.TrailerEnterFullscreen];
        AutomationProperties.SetName(Fullscreen, action);
        ToolTipService.SetToolTip(Fullscreen, $"{action} (F11)");
        FullscreenItem.Text = action;
        FullscreenItem.Icon = new SymbolIcon(enabled ? Symbol.BackToWindow : Symbol.FullScreen);
    }

    private void Expand(object sender, RoutedEventArgs e) => ChangeFullscreen();

    private void ChangeFullscreen()
    {
        SetFullscreen(!fullscreen);
        ToggleFullscreen?.Invoke();
    }

    private void Reveal(object sender, RoutedEventArgs e) => Execute(ct => queue.OpenFolderAsync(DownloadFolder.Reveal, ct));

    private void HandleKey(object sender, KeyRoutedEventArgs e)
    {
        if (dialog != null || e.Key is not (VirtualKey.F11 or VirtualKey.Escape)) return;
        e.Handled = true;
        if (e.KeyStatus.WasKeyDown) return;
        if (e.Key == VirtualKey.F11) ChangeFullscreen();
        else EscapeSearch();
    }

    public bool EscapeSearch()
    {
        if (dialog != null) return false;
        if (SearchText.Length > 0)
        {
            Search("");
            SearchContextChanged?.Invoke();
        }
        else if (fullscreen) ChangeFullscreen();
        else GoBack();
        return true;
    }

    // Reuse each row so progress changes never take keyboard focus away from its buttons.
    private static void Update(ItemsControl list, ObservableCollection<DownloadRow> target, IEnumerable<Download> items)
    {
        int index = 0;
        foreach (var item in items)
        {
            if (index < target.Count && target[index].Item.Id == item.Id)
            {
                // Byte counts change every poll. Only a status change merits another reveal.
                var changed = target[index].Item.Status != item.Status;
                target[index].Update(item);
                if (changed && list.ContainerFromIndex(index) is UIElement row) DesktopMotion.Reveal(row);
            }
            else target.Insert(index, new(item));
            index++;
        }
        while (target.Count > index) target.RemoveAt(target.Count - 1);
    }

    private async Task RefreshAsync()
    {
        if (refreshing || lifetime == null) return;
        refreshing = true;
        try
        {
            var items = await queue.ListAsync(lifetime.Token);
            if (!IsLoaded) return;
            downloads = items;
            Filter();
            if (items.Any(item => item.CanPause)) timer.Start();
            else timer.Stop();
        }
        catch (DownloadException error) { Report(error); }
        catch (OperationCanceledException) { }
        finally { refreshing = false; }
    }

    private void Filter()
    {
        var term = SearchText.Trim();
        var matches = term.Length == 0 ? downloads :
            downloads.Where(item => item.Session.Title.Contains(term, StringComparison.OrdinalIgnoreCase)).ToArray();
        Update(Active, pending, matches.Where(item => item.Status != DownloadStatus.Completed));
        Update(Finished, finished, matches.Where(item => item.Status == DownloadStatus.Completed).Reverse());
        var empty = pending.Count + finished.Count == 0;
        Empty.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        ContentList.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        EmptyTitle.Text = term.Length == 0 ? UiStrings.Current[LabelKey.DownloadsEmptyTitle] : ITitleBarSearch.NoResults;
        EmptyHint.Visibility = term.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Pending.Visibility = pending.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        Done.Visibility = finished.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (finished.Count > 0)
        {
            var count = UiStrings.Current.Count(CountKey.DownloadsTitles, finished.Count);
            FinishedTitle.Text = $"{UiStrings.Current[LabelKey.DownloadsSectionDownloaded]} · {count}";
        }
    }

    private void Report(DownloadException error)
    {
        Alert.Message = error.Message;
        Alert.IsOpen = true;
    }

    private async void Execute(Func<CancellationToken, Task> action)
    {
        if (lifetime == null) return;
        Alert.IsOpen = false;
        try { await action(lifetime.Token); }
        catch (DownloadException error) { Report(error); }
        catch (OperationCanceledException) { }
        await RefreshAsync();
    }

    private void PauseAll(object sender, RoutedEventArgs e) => Execute(ct => queue.PauseAsync(ct: ct));
    private void ResumeAll(object sender, RoutedEventArgs e) => Execute(ct => queue.ResumeAsync(ct: ct));

    private void Activate(object sender, RoutedEventArgs e)
    {
        var item = ((DownloadRow)((Button)sender).DataContext).Item;
        if (item.CanPause) Execute(ct => queue.PauseAsync(item.Id, ct));
        else if (item.CanResume) Execute(ct => queue.ResumeAsync(item.Id, ct));
        else Execute(async ct =>
        {
            var request = await queue.PlaybackAsync(item.Id, ct);
            if (!ct.IsCancellationRequested) PlayRequested?.Invoke(request);
        });
    }

    private async Task<bool> ConfirmAsync(string title, object content, string action)
    {
        if (!IsLoaded || dialog != null) return false;
        dialog = DialogPresentation.Prompt(XamlRoot, title, content, action);
        try { return await dialog.ShowDismissibleAsync() == ContentDialogResult.Primary; }
        finally { dialog = null; }
    }

    private static (Control, LabelKey)? Required(params TextBox[] fields) =>
        fields.FirstOrDefault(field => string.IsNullOrWhiteSpace(field.Text)) is { } empty
            ? (empty, LabelKey.WindowsRequiredField) : null;

    private async Task<bool> SubmitFormAsync(string title, StackPanel form, string action, TextBox source,
        Func<(Control Field, LabelKey Message)?> validate, Func<CancellationToken, Task> submit, TextBox? server = null)
    {
        if (!IsLoaded || dialog != null || lifetime == null) return false;
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var prompt = dialog = DialogPresentation.Prompt(XamlRoot, title, new ScrollViewer { Content = form }, action);
        var error = new TextBlock { Style = DesignMetrics.Style("ErrorMessage") };
        AutomationProperties.SetLiveSetting(error, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Assertive);
        var fields = form.Children.OfType<Control>().ToArray();
        var accepted = false;
        var submission = Task.CompletedTask;
        Alert.IsOpen = false;
        // Keep Cancel and Escape available during network work, including torrent previews.
        prompt.Closing += (_, _) => operation.Cancel();
        prompt.PrimaryButtonClick += (_, args) =>
        {
            args.Cancel = true;
            if (!submission.IsCompleted || operation.IsCancellationRequested) return;
            if (form.Children.Contains(error)) form.Children.Remove(error);
            if (validate() is { } invalid) ShowError(invalid.Field, UiStrings.Current[invalid.Message]);
            else submission = SubmitAsync();
        };
        try
        {
            await prompt.ShowDismissibleAsync();
            await submission;
        }
        finally { dialog = null; }
        await RefreshAsync();
        return accepted;

        void ShowError(Control field, string message)
        {
            error.Text = message;
            form.Children.Insert(form.Children.IndexOf(field) + 1, error);
            field.Focus(FocusState.Keyboard);
            if (field is TextBox box) box.SelectAll();
            error.StartBringIntoView();
            FormFeedback.Announce(error);
        }

        async Task SubmitAsync()
        {
            prompt.IsPrimaryButtonEnabled = false;
            prompt.PrimaryButtonText = UiStrings.Current[LabelKey.PartyLoading];
            foreach (var field in fields) field.IsEnabled = false;
            // Let the canceled primary click finish even if the queue completes synchronously.
            await Task.Yield();
            try
            {
                operation.Token.ThrowIfCancellationRequested();
                await submit(operation.Token);
            }
            catch (Exception failure) when (failure is not OutOfMemoryException)
            {
                if (operation.IsCancellationRequested) return;
                prompt.PrimaryButtonText = action;
                prompt.IsPrimaryButtonEnabled = true;
                foreach (var field in fields) field.IsEnabled = true;
                // Raw transport and storage exceptions may contain private URLs or local paths.
                var input = (failure as DownloadException)?.Input;
                ShowError(input == DownloadInput.NewsServer ? server ?? source : source, input switch
                {
                    DownloadInput.DirectLink => UiStrings.Current[LabelKey.WindowsInvalidDownloadLink],
                    DownloadInput.TorrentLink => UiStrings.Current[LabelKey.WindowsInvalidTorrent],
                    DownloadInput.NewsServer => UiStrings.Current[LabelKey.ServersErrorAddress],
                    DownloadInput.NzbLinks => UiStrings.Current[LabelKey.WindowsNzbLinks],
                    _ when failure is DownloadException => failure.Message,
                    _ when failure is IOException or UnauthorizedAccessException => UiStrings.Current[LabelKey.SettingsFileFailed],
                    _ => UiStrings.Current[LabelKey.UpdatesDownloadFailed]
                });
                return;
            }
            if (operation.IsCancellationRequested) return;
            accepted = true;
            prompt.Hide();
        }
    }

    private static MenuFlyoutItem Command(string text, Symbol icon) =>
        new() { Style = DesignMetrics.Style("CompactMenuItem"), Text = text, Icon = new SymbolIcon(icon) };

    private void Actions(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        var item = ((DownloadRow)button.DataContext).Item;
        var menu = new MenuFlyout { MenuFlyoutPresenterStyle = DesignMetrics.Style("CompactMenu") };
        if (item.Status == DownloadStatus.Completed)
        {
            var captions = Command(UiStrings.Current[LabelKey.WindowsAddSubtitles], Symbol.ClosedCaption);
            captions.Click += async (_, _) =>
            {
                var url = new TextBox { Style = DesignMetrics.Style("DialogTextBox"),
                    Header = $"{UiStrings.Current[LabelKey.ComposePlayerSubtitles]} · URL (.srt)", MaxLength = 8192 };
                var tags = PlaybackLanguages.Subtitles.Where(tag => tag is not ("device" or "none" or "forced")).ToArray();
                var languages = new ComboBox
                {
                    Style = DesignMetrics.Style("DialogChoice"),
                    Header = UiStrings.Current[LabelKey.StreamsLanguage],
                    ItemsSource = tags.Select(UiStrings.LanguageName).ToArray(), SelectedIndex = Array.IndexOf(tags, "en")
                };
                var form = new StackPanel { Spacing = DesignMetrics.Size("SpaceM"), Children = { url, languages } };
                await SubmitFormAsync(captions.Text, form, UiStrings.Current[LabelKey.ActionSave], url,
                    () => Required(url) ?? (languages.SelectedIndex < 0 ? (languages, LabelKey.WindowsRequiredField) : null),
                    ct => queue.SaveCaptionAsync(item.Id, url.Text.Trim(), tags[languages.SelectedIndex], ct));
            };
            menu.Items.Add(captions);
        }
        var remove = Command(UiStrings.Current[LabelKey.ActionDelete], Symbol.Delete);
        remove.Click += async (_, _) =>
        {
            if (await ConfirmAsync(UiStrings.Current[LabelKey.ActionDelete],
                UiStrings.Current.Format(LabelKey.WindowsDeleteOffline, item.Session.Title), UiStrings.Current[LabelKey.ActionDelete]))
                Execute(ct => queue.DeleteAsync(item.Id, ct));
        };
        menu.Items.Add(remove);
        menu.ShowAt(button);
    }

    private void Add(object sender, RoutedEventArgs e)
    {
        var menu = new MenuFlyout { MenuFlyoutPresenterStyle = DesignMetrics.Style("CompactMenu") };
        var video = Command(UiStrings.Current[LabelKey.WindowsDirectVideo], Symbol.Video);
        video.Click += async (_, _) => await AddVideoAsync();
        var torrent = Command(UiStrings.Current[LabelKey.WindowsTorrent], Symbol.Share);
        torrent.Click += async (_, _) => await AddTorrentAsync();
        var usenet = Command("Usenet", Symbol.World);
        usenet.Click += async (_, _) => await AddUsenetAsync();
        menu.Items.Add(video);
        menu.Items.Add(torrent);
        menu.Items.Add(usenet);
        menu.ShowAt((Button)sender);
    }

    private async Task AddVideoAsync()
    {
        var field = DesignMetrics.Style("DialogTextBox");
        var title = new TextBox { Style = field, Header = UiStrings.Current[LabelKey.WindowsVideoTitle], MaxLength = 256 };
        var url = new TextBox { Style = field, Header = $"{UiStrings.Current[LabelKey.WindowsDirectVideo]} · URL", MaxLength = 8192 };
        var form = new StackPanel { Spacing = DesignMetrics.Size("SpaceM"), Children = { title, url } };
        await SubmitFormAsync(UiStrings.Current[LabelKey.WindowsAddDownload], form, UiStrings.Current[LabelKey.AudioSyncModelDownload],
            url, () => Required(title, url), ct => queue.AddVideoAsync(title.Text, url.Text.Trim(), ct));
    }
}
