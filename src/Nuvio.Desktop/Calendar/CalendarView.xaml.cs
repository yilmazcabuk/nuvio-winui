using System.Globalization;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Details;
using Nuvio.Application.Library;
using Nuvio.Application.Localization;
using Nuvio.Desktop.Artwork;
using Nuvio.Domain.Calendar;
using Nuvio.Domain.Settings;
using Nuvio.Domain.Streams;
using global::Windows.System;
using global::Windows.UI.Core;

namespace Nuvio.Desktop.Calendar;

public sealed partial class CalendarView : UserControl, IBackTarget, ITitleBarSearch
{
    private readonly IReadOnlyList<LibraryEntry> entries;
    private readonly DetailService service;
    private readonly ProfileSettings preferences;
    private readonly TimeZoneInfo zone = TimeZoneInfo.Local;
    private CancellationTokenSource? load;
    private CalendarRelease[] schedule = [];
    private CalendarRelease[] releases = [];
    private DateOnly selected;
    private DateOnly? beforeSearch;
    private bool interacted;
    public event EventHandler? BackRequested;
    public event Action<LibraryEntry, Episode?>? OpenRequested;
    public string SearchPlaceholder => ITitleBarSearch.Placeholder(UiStrings.Current[LabelKey.CalendarTitle]);
    public string SearchText { get; private set; } = "";

    public void Search(string text)
    {
        SearchText = text;
        Filter();
    }

    public void SubmitSearch()
    {
        if (FocusManager.FindFirstFocusableElement(Rows) is Control first) first.Focus(FocusState.Keyboard);
    }

    private void Filter(bool refresh = false)
    {
        var term = SearchText.Trim();
        if (term.Length == 0)
        {
            selected = beforeSearch ?? selected;
            beforeSearch = null;
            releases = schedule;
        }
        else
        {
            beforeSearch ??= selected;
            var matches = schedule.Where(row =>
                row.Entry.Title.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                row.Episode.Title.Contains(term, StringComparison.OrdinalIgnoreCase) &&
                (!preferences.BlurNextUp || DetailService.Watched(row.Entry, row.Episode))).ToArray();
            // Don't rebuild a month of artwork when another keystroke leaves its results unchanged.
            if (!refresh && matches.SequenceEqual(releases) && matches.Any(row => row.Day == selected)) return;
            releases = matches;
        }
        if ((!interacted || term.Length > 0) && releases.All(row => row.Day != selected))
            selected = releases.FirstOrDefault(row => row.Day >= CurrentDay)?.Day ?? releases.LastOrDefault()?.Day ?? selected;
        Render();
    }

    public CalendarView(IReadOnlyList<LibraryEntry> entries, DetailService service, ProfileSettings preferences)
    {
        this.entries = entries;
        this.service = service;
        this.preferences = preferences;
        selected = CurrentDay;
        InitializeComponent();
    }

    private DateOnly CurrentDay => CalendarPolicy.Day(service.Now, zone);

    private async void OpenCalendar(object sender, RoutedEventArgs args)
    {
        TodayButton.Focus(FocusState.Programmatic);
        Render();
        await LoadAsync(false);
    }

    private void LeaveCalendar(object sender, RoutedEventArgs args) => Cancel();
    private void Cancel()
    {
        load?.Cancel();
        load?.Dispose();
        load = null;
    }

    private async void RefreshSchedule(object sender, RoutedEventArgs args) => await LoadAsync(true);

    private async Task LoadAsync(bool refresh)
    {
        Cancel();
        load = new();
        var ct = load.Token;
        Pending.Visibility = Visibility.Visible;
        Pending.IsIndeterminate = true;
        Refresh.IsEnabled = false;
        try
        {
            var result = await service.CalendarAsync(entries, zone, refresh, ct);
            if (ct.IsCancellationRequested) return;
            schedule = result.Items;
            Status.Text = result.Failed > 0 ? $"Could not update {result.Failed} series. Saved dates are shown where available."
                : result.Unsaved > 0 ? "Some dates could not be saved for offline use." : "";
            Status.Visibility = Status.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            Filter(refresh: true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                Pending.IsIndeterminate = false;
                Pending.Visibility = Visibility.Collapsed;
                Refresh.IsEnabled = true;
            }
        }
    }

    private void ResizePanel(object sender, SizeChangedEventArgs args)
    {
        bool narrow = args.NewSize.Width < 850;
        Grid.SetColumn(Agenda, narrow ? 0 : 1);
        Grid.SetRow(Agenda, narrow ? 1 : 0);
        Grid.SetColumnSpan(Agenda, narrow ? 2 : 1);
        Grid.SetColumnSpan(MonthPanel, narrow ? 2 : 1);
        Agenda.Margin = narrow ? new(0, 16, 0, 0) : new(24, 0, 0, 0);
        Shell.Padding = new(narrow ? 12 : 28, 18, narrow ? 12 : 28, 20);
        MonthGrid.Height = Math.Clamp(narrow ? args.NewSize.Width * 0.68 : args.NewSize.Height - 192, 264, 780);
    }

    private static Brush Color(string key) => (Brush)global::Microsoft.UI.Xaml.Application.Current.Resources[key];
    private static int Offset(DayOfWeek day, DayOfWeek first) => ((int)day - (int)first + 7) % 7;

    private void Render()
    {
        var format = CultureInfo.CurrentCulture.DateTimeFormat;
        var first = new DateOnly(selected.Year, selected.Month, 1);
        MonthLabel.Text = first.ToString("MMMM yyyy");
        Previous.IsEnabled = first != DateOnly.MinValue;
        Next.IsEnabled = first != new DateOnly(9999, 12, 1);
        Weekdays.Children.Clear();
        for (int i = 0; i < 7; i++)
        {
            var label = new TextBlock
            {
                Text = format.AbbreviatedDayNames[(i + (int)format.FirstDayOfWeek) % 7],
                Foreground = Color("SecondaryText"), FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center
            };
            Grid.SetColumn(label, i);
            Weekdays.Children.Add(label);
        }
        Days.Children.Clear();
        var lookup = releases.ToLookup(e => e.Day);
        int index = Offset(first.DayOfWeek, format.FirstDayOfWeek);
        for (int i = 0; i < DateTime.DaysInMonth(first.Year, first.Month); i++, index++)
        {
            var date = first.AddDays(i);
            var button = Day(date, lookup[date].ToArray());
            Grid.SetColumn(button, index % 7);
            Grid.SetRow(button, index / 7);
            Days.Children.Add(button);
        }
        RenderAgenda(lookup[selected]);
    }

    private void RenderAgenda(IEnumerable<CalendarRelease> items)
    {
        SelectedDate.Text = selected.ToString("dddd, d MMMM");
        var chosen = items.Select(row => new CalendarRow(row,
            EpisodeCard.Create(row.Entry, new(row.Episode), preferences, service.Now))).ToArray();
        Empty.Text = beforeSearch != null && releases.Length == 0 ? ITitleBarSearch.NoResults
            : releases.Length == 0 ? "No scheduled releases. Save a series with dated episodes to see it here."
            : "No episodes scheduled for this day.";
        Empty.Visibility = chosen.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Rows.ItemsSource = chosen;
    }

    private Button Day(DateOnly date, CalendarRelease[] items)
    {
        var tile = new Grid { CornerRadius = new(9), Background = Color("PosterSurface") };
        if (items.FirstOrDefault()?.Entry.Title is { } title)
        {
            tile.Children.Add(new CoverImage { SourcePath = title.Background ?? title.Poster, DecodeWidth = 220 });
            tile.Children.Add(new Border { Background = new SolidColorBrush(global::Windows.UI.Color.FromArgb(72, 0, 0, 0)) });
            tile.Children.Add(new TextBlock
            {
                Text = items.Length > 1 ? $"+{items.Length - 1}" : "•", FontSize = 14, Margin = new(4),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom
            });
        }
        var today = date == CurrentDay;
        tile.Children.Add(new Border
        {
            Margin = new(3), CornerRadius = new(12), Width = 24, Height = 24,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Background = today ? Color("Accent") : new SolidColorBrush(global::Windows.UI.Color.FromArgb(130, 0, 0, 0)),
            Child = new TextBlock { Text = date.Day.ToString(), FontSize = 13, Foreground = Color(today ? "AccentForeground" : "PrimaryText"),
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center }
        });
        var button = new Button
        {
            Tag = date.Day, Content = tile, Padding = new(0), CornerRadius = new(11), BorderThickness = new(2),
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch
        };
        if (date == selected) button.BorderBrush = Color("Accent");
        AutomationProperties.SetName(button, $"{date:D}, {items.Length} episodes");
        AutomationProperties.SetAutomationId(button, $"CalendarDay-{date:yyyy-MM-dd}");
        button.Click += SelectDay;
        return button;
    }

    private void SelectDay(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: int day } button || button.Parent != Days) return;
        Select(new DateOnly(selected.Year, selected.Month, day));
        button.Focus(FocusState.Programmatic);
    }

    private void Select(DateOnly day)
    {
        interacted = true;
        var previous = selected;
        if (day == previous) return;
        selected = day;
        // Only the new dates move. Keep the header, weekdays and navigation targets fixed.
        if (day.Year != previous.Year || day.Month != previous.Month)
        {
            Render();
            DesktopMotion.Reveal(Days, DesktopMotion.Normal, offsetX: day < previous ? -12 : 12);
        }
        else
        {
            // Preserve artwork, focus and any in-flight month animation when only the day changes.
            foreach (var button in Days.Children.OfType<Button>())
            {
                if (Equals(button.Tag, previous.Day)) button.ClearValue(Button.BorderBrushProperty);
                if (Equals(button.Tag, day.Day)) button.BorderBrush = Color("Accent");
            }
            RenderAgenda(releases.Where(row => row.Day == selected));
        }
        DesktopMotion.Reveal(Agenda);
    }

    private void PreviousMonth(object sender, RoutedEventArgs args) => Select(selected.AddMonths(-1));
    private void NextMonth(object sender, RoutedEventArgs args) => Select(selected.AddMonths(1));
    private void Today(object sender, RoutedEventArgs args) => Select(CurrentDay);
    private void Details(object sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: CalendarRow row }) OpenRequested?.Invoke(row.Release.Entry, null);
    }

    private void Streams(object sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: CalendarRow row } && row.Release.Episode.Released <= service.Now)
            OpenRequested?.Invoke(row.Release.Entry, row.Release.Episode);
    }

    public void GoBack() => BackRequested?.Invoke(this, EventArgs.Empty);

    private void Navigate(object sender, KeyRoutedEventArgs args)
    {
        bool altLeft = args.Key == VirtualKey.Left &&
            InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu).HasFlag(CoreVirtualKeyStates.Down);
        if (!altLeft && args.Key is not (VirtualKey.Back or VirtualKey.GoBack or VirtualKey.Escape or VirtualKey.GamepadB))
            return;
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

public sealed record CalendarRow(CalendarRelease Release, EpisodeCard Card)
{
    public override string ToString() => $"{Series}    {Name}";
    public string? Poster => Release.Entry.Title.Poster ?? Release.Entry.Title.Background;
    public string Series => Release.Entry.Title.Name;
    public string Name => $"S{Card.Video.Season} E{Card.Video.Number}" + (Card.Obscured ? "" : $"    {Card.Video.Title}");
    public string Time => $"{Card.Video.Released?.ToLocalTime():t}    " +
        (Card.Upcoming ? "Upcoming" : Card.Watched ? "Watched" : "Released") + (Release.Stale ? "   •   Saved date" : "");
    public Visibility Playable => Card.Upcoming ? Visibility.Collapsed : Visibility.Visible;
}
