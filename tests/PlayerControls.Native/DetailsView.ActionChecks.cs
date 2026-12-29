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
        ((IInvokeProvider)new ButtonAutomationPeer(view.RetryDetails).GetPattern(PatternInterface.Invoke)).Invoke();
        for (var i = 0; i < 100 && view.RetryDetails.Visibility == Visibility.Visible; i++) await Task.Delay(25);
        check(source.Requests == 3 && view.Heading.Text == "Recovered" && view.People.Children.Count == 1 &&
            view.RetryDetails.Visibility == Visibility.Collapsed && view.Status.Visibility == Visibility.Collapsed,
            "Trying again restores the credits and clears the error action");
    }

    private void CheckDetailActions(Action<bool, string> check)
    {
        DesktopMotion.Reduced = true;
        CloseActions();
        foreach (var width in new[] { 400, 1024 })
        {
            Width = width;
            UpdateLayout();
            More.Focus(FocusState.Keyboard);
            var playTop = Play.TransformToVisual(Hero).TransformPoint(default).Y;
            var contentHeight = Info.ActualHeight - Actions.ActualHeight;
            MoreActions(More, new());
            UpdateLayout();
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
        var unsupported = new DetailsView(new(new("unknown", "radio", "Radio"), null, null), true);
        check(unsupported.Unavailable.Visibility == Visibility.Visible && unsupported.RemoveUnavailable.Visibility == Visibility.Visible &&
            unsupported.Actions.Visibility == Visibility.Collapsed, "Library removal is independent of playback");
    }
}
