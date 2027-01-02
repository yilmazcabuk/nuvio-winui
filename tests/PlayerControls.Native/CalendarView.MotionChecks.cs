using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Nuvio.Desktop.Calendar;

public sealed partial class CalendarView
{
    internal static async Task CheckMotionAsync(Window window, List<string> results, ProfileServices profile)
    {
        var view = new CalendarView([], profile.Details, profile.Settings.Current) { Width = 1024, Height = 680 };
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        view.Loaded += (_, _) => loaded.TrySetResult();
        var reduced = DesktopMotion.Reduced;
        try
        {
            window.Content = view;
            window.Activate();
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10));
            for (var i = 0; i < 100 && !view.Refresh.IsEnabled; i++) await Task.Delay(20);
            if (!view.Refresh.IsEnabled) throw new TimeoutException("Calendar did not finish loading.");

            // February and March 2021 start on the same weekday, as in CalendarMonthMotionTest.kt.
            DesktopMotion.Reduced = true;
            var february = new DateOnly(2021, 2, 18);
            view.Select(february);
            view.UpdateLayout();
            var header = view.Weekdays.ActualOffset;
            DesktopMotion.Reduced = false;
            view.NextMonth(view.Next, new());
            await Task.Delay(45);
            var march31 = DayButton(31);
            view.SelectDay(march31, new());
            Check(view.selected == new DateOnly(2021, 3, 31) && march31 == DayButton(31),
                "Selecting a day mid-transition preserves the incoming calendar grid");

            view.PreviousMonth(view.Previous, new());
            await Task.Delay(45);
            view.SelectDay(march31, new());
            var february18 = DayButton(18);
            view.SelectDay(february18, new());
            view.UpdateLayout();
            Check(view.selected == february && view.Days.Children.Count == 28 &&
                AutomationProperties.GetAutomationId(february18) == $"CalendarDay-{february:yyyy-MM-dd}" &&
                view.Weekdays.ActualOffset == header, "Rapid month reversal keeps weekdays fixed and ignores outgoing dates");

            DesktopMotion.Reduced = true;
            view.NextMonth(view.Next, new());
            view.UpdateLayout();
            Check(view.Days.Children.Count == 31 && view.selected == february.AddMonths(1) &&
                view.SelectedDate.Text == view.selected.ToString("dddd, d MMMM"),
                "Reduced motion updates dates and agenda synchronously");
            view.schedule =
            [
                new(new(new("one", "series", "Example"), null, null), new("ep1", 1, 1, "One"), february, false),
                new(new(new("two", "series", "Another"), null, null), new("ep2", 1, 2, "Two"), february, false)
            ];
            view.Search("example");
            DesignGallery.CheckHovers(view, "Calendar and agenda", Check);
            Check(view.selected == february && view.Rows.Items.Single() is CalendarRow { Series: "Example" },
                "Calendar search jumps to matching dates and filters the agenda");
            var agenda = view.Rows.ItemsSource;
            view.SelectDay(DayButton(18), new());
            view.MoveDay(14);
            Check(view.cursor.Month == 3 && view.selected == february && ReferenceEquals(agenda, view.Rows.ItemsSource),
                "Reselecting a date and moving focus across months leave the displayed agenda intact");
            view.Search("");
            Check(view.selected == february.AddMonths(1) && view.releases.Length == 2,
                "Clearing calendar search restores the original date and schedule");
            view.Select(new DateOnly(2024, 2, 28));
            view.SelectDay(DayButton(28), new());
            view.MoveDay(1);
            Check(view.cursor == new DateOnly(2024, 2, 29) && view.selected.Day == 28 &&
                DayButton(29).IsTabStop && DayButton(29).FocusState != FocusState.Unfocused &&
                view.Days.Children.OfType<Button>().Count(b => b.IsTabStop) == 1,
                "One tab stop follows keyboard focus to leap day without committing it");
            view.SelectDay(DayButton(29), new());
            var leapAgenda = view.Rows.ItemsSource;
            view.MoveDay(7);
            Check(view.cursor == new DateOnly(2024, 3, 7) && view.selected.Month == 2 &&
                ReferenceEquals(leapAgenda, view.Rows.ItemsSource) &&
                DayButton(7).FocusState != FocusState.Unfocused, "Week navigation crosses months without losing focus");
            view.MoveDay(-7);
            view.Filter(refresh: true);
            Check(view.cursor == view.selected && DayButton(29) is ChoiceButton { Selected: true, IsTabStop: true } &&
                view.Empty.Visibility == Visibility.Visible, "Refreshing retains the selected empty day");
        }
        finally
        {
            DesktopMotion.Reduced = reduced;
            window.Content = null;
        }

        Button DayButton(int day) => view.Days.Children.OfType<Button>().Single(button => Equals(button.Tag, day));
        void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException(label);
            results.Add(label);
        }
    }
}
