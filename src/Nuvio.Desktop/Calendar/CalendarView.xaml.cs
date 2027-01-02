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
    private DateOnly cursor;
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
        Render(refresh && FocusedDay() ? cursor : selected);
    }

    public CalendarView(IReadOnlyList<LibraryEntry> entries, DetailService service, ProfileSettings preferences)
    {
        this.entries = entries;
        this.service = service;
        this.preferences = preferences;
        cursor = selected = CurrentDay;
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
            Status.Text = result.Failed > 0 ? UiStrings.Current[LabelKey.WindowsCalendarRefreshFailed]
                : result.Unsaved > 0 ? UiStrings.Current[LabelKey.WindowsCalendarSaveFailed] : "";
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
        Agenda.Margin = narrow ? new(0, DesignMetrics.Size("SpaceL"), 0, 0) : new(DesignMetrics.Size("SpaceXXL"), 0, 0, 0);
        Shell.Padding = narrow ? new Thickness(DesignMetrics.Size("SpaceM")) : (Thickness)App.Current.Resources["PagePadding"];
        MonthGrid.Height = Math.Clamp(narrow ? args.NewSize.Width * 0.68 : args.NewSize.Height - 192, 352, 780);
    }

    private static Brush Color(string key) => (Brush)global::Microsoft.UI.Xaml.Application.Current.Resources[key];
    private static int Offset(DayOfWeek day, DayOfWeek first) => ((int)day - (int)first + 7) % 7;

    private bool FocusedDay() => XamlRoot != null &&
        FocusManager.GetFocusedElement(XamlRoot) is ChoiceButton button && button.Parent == Days;

    private void Render(DateOnly? focus = null, bool refreshAgenda = true)
    {
        var restore = FocusedDay();
        cursor = focus ?? selected;
        var format = CultureInfo.CurrentCulture.DateTimeFormat;
        var first = new DateOnly(cursor.Year, cursor.Month, 1);
        MonthLabel.Text = first.ToString("Y");
        Previous.IsEnabled = first != DateOnly.MinValue;
        Next.IsEnabled = first != new DateOnly(9999, 12, 1);
        Weekdays.Children.Clear();
        for (int i = 0; i < 7; i++)
        {
            var label = new TextBlock
            {
                Text = format.AbbreviatedDayNames[(i + (int)format.FirstDayOfWeek) % 7],
                Style = DesignMetrics.Style("CaptionText"), HorizontalAlignment = HorizontalAlignment.Center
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
        if (refreshAgenda) RenderAgenda(lookup[selected]);
        if (restore) FocusCursor();
    }

    private void RenderAgenda(IEnumerable<CalendarRelease> items)
    {
        SelectedDate.Text = selected.ToString("dddd, d MMMM");
        var chosen = items.Select(row => new CalendarRow(row,
            EpisodeCard.Create(row.Entry, new(row.Episode), preferences, service.Now))).ToArray();
        Empty.Text = beforeSearch != null && releases.Length == 0 ? ITitleBarSearch.NoResults
            : releases.Length == 0 ? UiStrings.Current[LabelKey.WindowsCalendarEmpty]
            : UiStrings.Current[LabelKey.WindowsDayEmpty];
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
            tile.Children.Add(new Border
            {
                Background = Color("Surface"), CornerRadius = new(4), Padding = new(3, 0, 3, 0), Margin = new(1),
                Child = new TextBlock
                {
                    Text = items.Length > 1 ? $"+{items.Length - 1}" : "•", FontSize = DesignMetrics.Size("UtilityBodySize"),
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Color("PrimaryText")
                },
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom
            });
        }
        var today = date == CurrentDay;
        tile.Children.Add(new Border
        {
            Margin = new(3), CornerRadius = new(12), MinWidth = 24, MinHeight = 24,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Background = Color(today ? "Accent" : "Surface"),
            Child = new TextBlock
            {
                Text = date.Day.ToString(), FontSize = DesignMetrics.Size("CaptionSize"),
                Foreground = Color(today ? "AccentForeground" : "PrimaryText"),
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
            }
        });
        var button = new ChoiceButton
        {
            Style = DesignMetrics.Style("CinematicButton"),
            IsTabStop = date == cursor,
            Tag = date.Day, Content = tile, Padding = new(0), CornerRadius = new(11), BorderThickness = new(2),
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch
        };
        if (date == selected) button.BorderBrush = Color("Accent");
        var label = $"{date:D}, {UiStrings.Current[LabelKey.ComposePlayerEpisodes]} {items.Length:N0}";
        if (today) label = $"{UiStrings.Current[LabelKey.CwAirsTodayShort]}, {label}";
        button.SetSelection(date == selected, label);
        AutomationProperties.SetAutomationId(button, $"CalendarDay-{date:yyyy-MM-dd}");
        button.Click += SelectDay;
        return button;
    }

    private void SelectDay(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: int day } button || button.Parent != Days) return;
        Select(new DateOnly(cursor.Year, cursor.Month, day));
        if (button.FocusState == FocusState.Unfocused) button.Focus(FocusState.Programmatic);
    }

    private void FocusCursor()
    {
        var current = (ChoiceButton)Days.Children[cursor.Day - 1];
        current.Focus(FocusState.Keyboard);
        current.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
    }

    private void MoveDay(int step)
    {
        if (cursor.DayNumber + step < 0 || cursor.DayNumber + step > DateOnly.MaxValue.DayNumber) return;
        var target = cursor.AddDays(step);
        if (target.Month != cursor.Month || target.Year != cursor.Year)
        {
            ChangeMonth(target, refreshAgenda: false);
            return;
        }
        ((ChoiceButton)Days.Children[cursor.Day - 1]).IsTabStop = false;
        cursor = target;
        ((ChoiceButton)Days.Children[cursor.Day - 1]).IsTabStop = true;
        FocusCursor();
    }

    private void ChangeMonth(DateOnly day, bool refreshAgenda)
    {
        // Keyboard focus may cross the month boundary before the user commits a date.
        // In both cases slide only the dates, leaving the weekday headings fixed.
        var forward = FlowDirection == FlowDirection.RightToLeft ? -12 : 12;
        var distance = day < cursor ? -forward : forward;
        Render(day, refreshAgenda);
        DesktopMotion.Reveal(Days, DesktopMotion.Normal, offsetX: distance, fadeMillis: DesktopMotion.Fast);
    }

    private void Select(DateOnly day)
    {
        interacted = true;
        var changed = day != selected;
        if (!changed && day == cursor) return;
        selected = day;
        if (day.Year != cursor.Year || day.Month != cursor.Month)
        {
            ChangeMonth(day, changed);
        }
        else
        {
            // Preserve artwork, focus and any in-flight month animation when only the day changes.
            cursor = day;
            foreach (var button in Days.Children.OfType<ChoiceButton>())
            {
                var chosen = Equals(button.Tag, day.Day);
                button.IsTabStop = chosen;
                if (chosen) button.BorderBrush = Color("Accent");
                else button.ClearValue(Button.BorderBrushProperty);
                button.SetSelection(chosen, button.Label);
            }
            if (changed) RenderAgenda(releases.Where(row => row.Day == selected));
        }
        if (changed) DesktopMotion.Reveal(Agenda);
    }

    private void PreviousMonth(object sender, RoutedEventArgs args) => Select(cursor.AddMonths(-1));
    private void NextMonth(object sender, RoutedEventArgs args) => Select(cursor.AddMonths(1));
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
        var alt = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu).HasFlag(CoreVirtualKeyStates.Down);
        if (!alt && FocusedDay())
        {
            var forward = FlowDirection == FlowDirection.RightToLeft ? -1 : 1;
            var step = args.Key switch
            {
                VirtualKey.Right => forward, VirtualKey.Left => -forward,
                VirtualKey.Down => 7, VirtualKey.Up => -7, _ => 0
            };
            if (step != 0)
            {
                args.Handled = true;
                MoveDay(step);
                return;
            }
        }
        bool altLeft = alt && args.Key == VirtualKey.Left;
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
        UiStrings.Current[Card.Upcoming ? LabelKey.UpcomingSectionTitle : Card.Watched
            ? LabelKey.LibraryWatchedFilterWatched : LabelKey.SeriesStatusReleased] +
        (Release.Stale ? "   •   " + UiStrings.Current[LabelKey.WindowsSavedDate] : "");
    public Visibility Playable => Card.Upcoming ? Visibility.Collapsed : Visibility.Visible;
}
