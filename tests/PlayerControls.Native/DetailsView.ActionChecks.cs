using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Details;
using Nuvio.Application.Library;
using Nuvio.Application.Localization;
using Nuvio.Infrastructure.Metadata;
using Nuvio.Infrastructure.Streams;

namespace Nuvio.Desktop.Details;

public sealed partial class DetailsView
{
    private sealed class RecoveringProvider : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(++Requests <= 2 ? new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable)
                : new HttpResponseMessage { Content = new StringContent("""{"meta":{"name":"Recovered","cast":["Actor"]}}""") });
    }

    private static async Task CheckDetailsRetryAsync(Window window, string root, HttpClient client, Action<bool, string> check)
    {
        var title = new Nuvio.Domain.Accounts.LibraryTitle("tt1122334", "movie", "Catalog");
        var source = new RecoveringProvider();
        using var addons = new AddonStreamProvider(source);
        var catalog = new ProfileCatalog(new(addons), new PreviewCatalog(title));
        await catalog.RestoreAsync();
        var service = new DetailService(catalog, new MetadataProvider(addons, client, "", ""),
            new ProtectedMetadataStore(root, b => b, b => b), TimeProvider.System, Random.Shared);
        var view = new DetailsView(new(title, null, null), true, service);
        window.Content = view;
        for (var i = 0; i < 100 && view.RetryDetails.Visibility != Visibility.Visible; i++) await Task.Delay(25);
        check(source.Requests == 2 && view.RetryDetails.Visibility == Visibility.Visible && view.RetryDetails.IsEnabled &&
            view.Status.Visibility == Visibility.Visible, "Try again appears only after automatic recovery fails");
        view.UpdateLayout();
        DesignGallery.CheckHover(view.RetryDetails, "Retry details", check);
        ((IInvokeProvider)new ButtonAutomationPeer(view.RetryDetails).GetPattern(PatternInterface.Invoke)).Invoke();
        for (var i = 0; i < 100 && view.RetryDetails.Visibility == Visibility.Visible; i++) await Task.Delay(25);
        check(source.Requests == 3 && view.Heading.Text == "Recovered" && view.People.Children.Count == 1 &&
            view.RetryDetails.Visibility == Visibility.Collapsed && view.Status.Visibility == Visibility.Collapsed,
            "Trying again restores the credits and clears the error action");
    }

    private bool HasDirectAction(Button button, LabelKey label) =>
        Actions.Visibility == Visibility.Visible && More.Visibility == Visibility.Collapsed &&
        ActionGroup.Visibility == Visibility.Visible && ActionGroup.IsHitTestVisible &&
        (button == Save || SecondaryActions.Visibility == Visibility.Visible && SecondaryActions.IsHitTestVisible) &&
        button.Visibility == Visibility.Visible && button.ActualWidth > 0 && button.IsTabStop &&
        AutomationProperties.GetName(button) == UiStrings.Current[label] &&
        ToolTipService.GetToolTip(button) as string == UiStrings.Current[label] && button.Focus(FocusState.Keyboard);

    private static async Task CheckDirectActionsAsync(Window window, LibraryEntry hidden, Action<bool, string> check)
    {
        async Task<DetailsView> Mount(LibraryEntry entry, bool editable = false)
        {
            var page = new DetailsView(entry, editable) { Width = 400, Height = 640 };
            window.Content = new Grid { Children = { page } };
            for (var i = 0; i < 100 && !page.IsLoaded; i++) await Task.Delay(25);
            page.UpdateLayout();
            return page;
        }

        var series = await Mount(hidden);
        check(series.HasDirectAction(series.History, LabelKey.WindowsRestoreHistory),
            "A non-editable series exposes its single history action directly");
        DesignGallery.CheckHover(series.History, "Restore series history", check);
        series.UpdateEntry(hidden with { Progress = null });
        series.UpdateLayout();
        check(series.Actions.Visibility == Visibility.Collapsed && series.More.Visibility == Visibility.Collapsed,
            "A series with no commands leaves no empty action strip");
        series.ShowSampleTrailer();
        series.UpdateLayout();
        series.FocusPrimaryAction();
        check(series.TrailerToggle.ActualWidth > 0 && series.TrailerToggle.FocusState != FocusState.Unfocused,
            "A trailer remains reachable without library or playback actions");

        var movie = await Mount(new(new("tt1122336", "movie", "Film"), null, null));
        check(movie.Play.Visibility == Visibility.Visible && movie.HasDirectAction(movie.Watched, LabelKey.HeroMarkWatched),
            "A non-editable movie shows Mark watched directly alongside playback");
        DesignGallery.CheckHover(movie.Watched, "Mark movie watched", check);

        var unsupported = await Mount(new(new("unknown", "radio", "Radio"), null, null), editable: true);
        check(unsupported.Unavailable.Visibility == Visibility.Visible && unsupported.RemoveUnavailable.Visibility == Visibility.Visible &&
            unsupported.Actions.Visibility == Visibility.Collapsed, "Library removal is independent of playback");
        DesignGallery.CheckHover(unsupported.RemoveUnavailable, "Remove unavailable title", check);
    }

    private void CheckDetailActions(Action<bool, string> check)
    {
        DesktopMotion.Reduced = true;
        if (actionsOpen) CloseActions();
        foreach (var width in new[] { 400, 1024 })
        {
            Width = width;
            UpdateLayout();
            More.Focus(FocusState.Keyboard);
            var playTop = Play.TransformToVisual(Hero).TransformPoint(default).Y;
            var contentHeight = Info.ActualHeight - Actions.ActualHeight;
            MoreActions(More, new());
            UpdateLayout();
            DesignGallery.CheckHovers(Actions, $"Movie actions at {width}", check);
            check(Watched.FocusState == FocusState.Keyboard, $"Keyboard activation focuses the first action at {width}");
            check(new[] { History, Watched, Save, More }.All(button =>
                    ToolTipService.GetToolTip(button) is string { Length: > 0 } label && label == AutomationProperties.GetName(button)) &&
                ToolTipService.GetToolTip(More) as string == UiStrings.Current[LabelKey.WindowsCloseActions],
                $"Hover titles match the current accessible action names at {width}");
            check(Math.Abs(Info.ActualHeight - Actions.ActualHeight - contentHeight) < 1 &&
                (Grid.GetRow(SecondaryActions) == 1 || Math.Abs(Play.TransformToVisual(Hero).TransformPoint(default).Y - playTop) < 1),
                $"Opening More adds no caption space and keeps inline actions in place at {width}");
            CloseActions();
            check(More.FocusState == FocusState.Keyboard && SecondaryActions.Visibility == Visibility.Collapsed &&
                ToolTipService.GetToolTip(More) as string == UiStrings.Current[LabelKey.DetailsActionsMenuLabel],
                "Closing actions restores focus and the More tooltip");
            Supplement.Visibility = Visibility.Visible;
            SetDetailsBusy(true);
            UpdateLayout();
            var start = Section.TransformToVisual(Supplement).TransformPoint(default).X;
            var headingWidth = Section.ActualWidth;
            SetDetailsBusy(false);
            UpdateLayout();
            check(FindName("Refresh") == null && RetryDetails.Visibility == Visibility.Collapsed &&
                !BusyRing.IsActive && headingWidth > 0 && Section.ActualWidth == headingWidth &&
                Section.TransformToVisual(Supplement).TransformPoint(default).X == start,
                $"Loading keeps the section heading in place with no persistent refresh action at {width}");
            Supplement.Visibility = Visibility.Collapsed;
        }

        SetNeedsProvider(true);
        UpdateEntry(Entry);
        check(PlayText.Text == UiStrings.Current[LabelKey.WindowsConnectToPlay] &&
            AutomationProperties.GetName(Play) == PlayText.Text, "Setup label survives entry changes");
        SetNeedsProvider(false);
        check(PlayText.Text == UiStrings.Current[LabelKey.ActionPlay], "A configured movie plays normally");
    }
}
