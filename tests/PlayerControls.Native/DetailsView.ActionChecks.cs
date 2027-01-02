using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Details;
using Nuvio.Application.Library;
using Nuvio.Application.Localization;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Playback;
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

        var session = new PlaybackSession(1, "show", "episode", "Series", 1, 1) { IsCatalog = true };
        var show = BrowseLibrary.Project([], new PlaybackProgress[] { new(session, "episode", 150000, 150000, 1, true) },
            new LibraryTitle[] { new("show", "series", "Series") }).Single();
        var next = await new NextUpResolver(catalog, TimeProvider.System)
            .ResolveAsync(new[] { show }, new[] { show.Completion!.Key }, default).SingleAsync();
        var suggestion = new DetailsView(next, false, syncHistory: true);
        suggestion.ShowHistoryFeedback(next, false);
        check(next.NextUpHidden && suggestion.HistoryFeedback.Visibility == Visibility.Collapsed &&
            AutomationProperties.GetName(suggestion.History) == UiStrings.Current[LabelKey.WindowsRestoreHistory],
            "Restoring a Next Up preference never announces a synced progress edit");
    }

    private bool HasDirectAction(Button button, LabelKey label) =>
        Actions.Visibility == Visibility.Visible && Actions.IsHitTestVisible &&
        ActionGroup.Visibility == Visibility.Visible && ActionGroup.IsHitTestVisible &&
        button.Visibility == Visibility.Visible && button.IsHitTestVisible && button.ActualWidth > 0 && button.IsTabStop &&
        AutomationProperties.GetName(button) == UiStrings.Current[label] &&
        ToolTipService.GetToolTip(button) as string == UiStrings.Current[label] && button.Focus(FocusState.Keyboard);

    private static async Task CheckDirectActionsAsync(Window window, LibraryEntry hidden, Action<bool, string> check)
    {
        async Task<DetailsView> Mount(LibraryEntry entry, bool editable = false, bool syncHistory = false)
        {
            var page = new DetailsView(entry, editable, syncHistory: syncHistory) { Width = 400, Height = 640 };
            var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            page.Loaded += (_, _) => loaded.TrySetResult();
            window.Content = new Grid { Children = { page } };
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10));
            page.UpdateLayout();
            return page;
        }

        var series = await Mount(hidden);
        check(series.HasDirectAction(series.History, LabelKey.WindowsRestoreHistory),
            "A non-editable series exposes its single history action directly");
        DesignGallery.CheckHover(series.History, "Restore series history", check);
        series.UpdateEntry(hidden with { Progress = null });
        series.UpdateLayout();
        check(series.Actions.Visibility == Visibility.Collapsed,
            "A series with no commands leaves no empty action strip");
        series.ShowSampleTrailer();
        series.UpdateLayout();
        series.FocusPrimaryAction();
        check(series.TrailerToggle.ActualWidth > 0 && series.TrailerToggle.FocusState != FocusState.Unfocused,
            "A trailer remains reachable without library or playback actions");

        var movie = await Mount(new(new("tt1122336", "movie", "Film"), null, null));
        check(ReferenceEquals(movie.ActionGroup.Background, App.Current.Resources["ArtworkGlass"]) &&
            ReferenceEquals(movie.ActionGroup.BorderBrush, App.Current.Resources["ArtworkRim"]),
            "Details floating actions use one shared glass surface over the artwork");
        check(movie.Play.Visibility == Visibility.Visible && movie.HasDirectAction(movie.Watched, LabelKey.HeroMarkWatched),
            "A non-editable movie shows Mark watched directly alongside playback");
        DesignGallery.CheckHover(movie.Watched, "Mark movie watched", check);
        var marks = new List<bool>();
        movie.WatchedRequested += marks.Add;
        ((IInvokeProvider)new ButtonAutomationPeer(movie.Watched).GetPattern(PatternInterface.Invoke)).Invoke();
        for (var i = 0; i < 100 && marks.Count == 0; i++) await Task.Delay(25);
        check(marks is [true], "The direct movie button requests Mark watched once");

        var title = movie.Entry.Title;
        var session = new PlaybackSession(1, title.ContentId, title.ContentId, title.Name);
        var resume = await Mount(new(title, null, PlaybackProgress.Capture(session, 15000, 150000, false, 1)), editable: true);
        var reduced = DesktopMotion.Reduced;
        DesktopMotion.Reduced = false;
        var saveSize = resume.Save.ActualSize;
        var saveStart = resume.Save.TransformToVisual(resume.ActionGroup).TransformPoint(default);
        resume.UpdateEntry(resume.Entry with { InLibrary = false });
        var unsave = resume.actionMotion.GetValueOrDefault(resume.SaveIcon);
        resume.ApplyTitle();
        resume.UpdateLayout();
        check((unsave != null) == DesktopMotion.EffectsEnabled &&
            ReferenceEquals(unsave, resume.actionMotion.GetValueOrDefault(resume.SaveIcon)) &&
            resume.Save.ActualSize == saveSize && resume.Save.TransformToVisual(resume.ActionGroup).TransformPoint(default).Equals(saveStart),
            "Only the bookmark moves when Save changes and metadata binding preserves the in-flight motion");
        resume.UpdateEntry(resume.Entry with { InLibrary = true });
        check(!DesktopMotion.EffectsEnabled || resume.actionMotion.TryGetValue(resume.SaveIcon, out var save) &&
            !ReferenceEquals(save, unsave) && resume.actionMotion.Count == 1,
            "Rapidly reversing Save replaces the previous glyph animation");
        DesktopMotion.Reduced = true;
        check(resume.actionMotion.Count == 0 && resume.SaveIcon.Opacity == 1,
            "Enabling reduced motion immediately settles Details feedback");
        check(resume.HasDirectAction(resume.Save, LabelKey.HeroRemoveFromLibrary) &&
            resume.HasDirectAction(resume.Watched, LabelKey.HeroMarkWatched) &&
            ReferenceEquals(resume.WatchIcon.Template, App.Current.Resources["UnwatchedSymbol"]) &&
            resume.HasDirectAction(resume.History, LabelKey.WindowsHideHistory),
            "A resumable movie exposes library, watched and history actions together");
        resume.CheckTrailerLayout(check);
        DesktopMotion.Reduced = false;
        resume.UpdateEntry(resume.Entry with { Progress = resume.Entry.Progress!.MarkWatched(true, 2) });
        check(resume.actionMotion.ContainsKey(resume.WatchIcon) == DesktopMotion.EffectsEnabled &&
            !resume.actionMotion.ContainsKey(resume.SaveIcon), "Changing watched state animates the eye independently of Save");
        resume.UpdateLayout();
        check(resume.HasDirectAction(resume.Watched, LabelKey.HeroMarkUnwatched) &&
            ReferenceEquals(resume.WatchIcon.Template, App.Current.Resources["WatchedSymbol"]) &&
            ReferenceEquals(resume.SaveIcon.Template, App.Current.Resources["SavedSymbol"]),
            "Marking a saved movie watched fills the eye and preserves the bookmark");

        var checkpoint = PlaybackProgress.Capture(session with { IsCatalog = true }, 15000, 150000, false, 1)!;
        var alias = title with { Name = "Another name" };
        var saved = new LibraryEntry(title, null, checkpoint);
        var card = new Home.TitleCard(LibraryQuery.CatalogPage(new[] { saved }, new[] { alias }).Single());
        // WinUI can load the incoming view before it dispatches Unloaded to the outgoing view.
        var unloaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        resume.Unloaded += (_, _) => unloaded.TrySetResult();
        var synced = await Mount(card.Entry, syncHistory: true);
        check(synced.actionMotion.Count == 0, "Initial Details binding leaves glyphs still");
        await unloaded.Task.WaitAsync(TimeSpan.FromSeconds(10));
        check(!resume.IsLoaded && resume.actionMotion.Count == 0,
            "Leaving Details clears active glyph feedback on unload");
        check(card.HasProgress == Visibility.Visible && synced.Entry.CanResume && synced.Heading.Text == card.Name &&
            synced.HasDirectAction(synced.History, LabelKey.WindowsHideSyncedHistory),
            "A paged alias shows saved progress and Details explains the effect of hiding it on synced devices");
        var edits = new List<(LibraryEntry Entry, bool Hidden)>();
        synced.HiddenRequested += (target, hide) =>
        {
            edits.Add((target, hide));
            synced.UpdateEntry(target with { Progress = synced.Entry.Progress!.SetHidden(hide) });
            synced.ShowHistoryFeedback(target, hide);
            check(synced.actionMotion.ContainsKey(synced.HistoryStatus) == DesktopMotion.EffectsEnabled &&
                synced.actionMotion.ContainsKey(synced.HistoryIcon) == DesktopMotion.EffectsEnabled &&
                !synced.actionMotion.ContainsKey(synced.UndoHistory),
                "History changes animate the status and icon while leaving the Undo target fixed");
        };
        async Task InvokeHistory(Button button, int count)
        {
            ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
            for (var i = 0; i < 80 && edits.Count < count; i++) await Task.Delay(25);
            synced.UpdateLayout();
        }
        await InvokeHistory(synced.History, 1);
        check(edits is [(_, true)] && synced.HasDirectAction(synced.History, LabelKey.WindowsRestoreHistory) &&
            synced.HistoryFeedback.Visibility == Visibility.Visible && synced.UndoHistory.ActualWidth > 0 &&
            synced.HistoryStatus.Text == UiStrings.Current[LabelKey.WindowsSyncedHistoryHidden] &&
            AutomationProperties.GetLiveSetting(synced.HistoryStatus) == AutomationLiveSetting.Polite,
            "Hiding synced progress offers Undo immediately, announces the scope and keeps Restore");
        await InvokeHistory(synced.UndoHistory, 2);
        check(edits is [(_, true), (_, false)] && ReferenceEquals(edits[0].Entry, edits[1].Entry) &&
            synced.Entry.Progress?.ResumePosition(0) == 15000 && synced.UndoHistory.Visibility == Visibility.Collapsed &&
            synced.HistoryStatus.Text == UiStrings.Current[LabelKey.WindowsSyncedHistoryRestored],
            "Undo restores the same checkpoint and announces restoration");
        for (var i = 0; i < 80 && synced.actionMotion.Count != 0; i++) await Task.Delay(25);
        check(synced.actionMotion.Count == 0 && synced.HistoryStatus.Opacity == 1,
            "Restored history settles into fully visible text");
        DesktopMotion.Reduced = true;
        synced.UpdateEntry(synced.Entry with { Progress = checkpoint.MarkWatched(true, 2) });
        check(synced.HistoryFeedback.Visibility == Visibility.Collapsed && synced.actionMotion.Count == 0,
            "A later history change clears stale feedback and respects reduced motion");
        DesktopMotion.Reduced = reduced;

        var local = await Mount(new(new("sample.mp4", "local", "Sample"), new("sample.mp4", "Sample"),
            PlaybackProgress.Capture(session, 15000, 150000, false, 1)), syncHistory: true);
        check(local.HasDirectAction(local.History, LabelKey.WindowsHideHistory),
            "Local files keep the device-only history command on a synced profile");

        var unsupported = await Mount(new(new("unknown", "radio", "Radio"), null, null), editable: true);
        check(unsupported.Unavailable.Visibility == Visibility.Visible && unsupported.RemoveUnavailable.Visibility == Visibility.Visible &&
            unsupported.Actions.Visibility == Visibility.Collapsed, "Library removal is independent of playback");
        DesignGallery.CheckHover(unsupported.RemoveUnavailable, "Remove unavailable title", check);
    }

    private void CheckDetailActions(Action<bool, string> check)
    {
        DesktopMotion.Reduced = true;
        foreach (var width in new[] { 400, 1024 })
        {
            Width = width;
            UpdateLayout();
            DesignGallery.CheckHovers(Actions, $"Movie actions at {width}", check);
            check(DesignGallery.HoverTargets(ActionGroup).SequenceEqual(new[] { Save, Watched }) &&
                HasDirectAction(Save, LabelKey.HeroRemoveFromLibrary) && HasDirectAction(Watched, LabelKey.HeroMarkWatched),
                $"An unplayed movie offers just the library and watched buttons beside Play at {width}");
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
