using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Nuvio.Application.Localization;
using Nuvio.Domain.Cloud;
using Nuvio.Domain.Downloads;
using Nuvio.Domain.Streams;

namespace Nuvio.Desktop.Streams
{
    public sealed partial class StreamsView
    {
        internal static async Task CheckMotionAsync(Window window, List<string> results, ProfileServices profile)
        {
            var view = new StreamsView(new(new("fixture", "series", "Test"), null, null),
                new(profile.Catalog, profile.Plugins, TimeProvider.System), null, preferredAudio: new[] { "ta-IN", "hi" });
            var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            view.Loaded += (_, _) => loaded.TrySetResult();
            window.Content = view;
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(5));
            // Start from an offline provider error, then simulate an episode list arriving.
            view.ShowStatus("Loading", loading: true);
            view.UpdateLayout();
            var loadingTop = view.Status.TransformToVisual(view.Panel).TransformPoint(default).Y;
            if (!ReferenceEquals(view.Panel.Background, App.Current.Resources["ElevatedSurface"]) ||
                !ReferenceEquals(((Border)view.Toolbar.Children[1]).Background, App.Current.Resources["SplitGlass"]))
                throw new InvalidOperationException("Only the floating provider commands should use acrylic in Streams.");
            view._episodes = new Episode[] { new("one", 1, 1, "First"), new("two", 2, 1, "Second") };
            view.ShowSeasons(view._episodes);
            view.Seasons.SelectedIndex = 1;
            view.UpdateLayout();
            if (view.Choices.Items.Single() is not StreamChoice { Episode.Season: 2 } ||
                view.Spinner.IsActive || view.Status.Visibility == Visibility.Visible)
                throw new InvalidOperationException("Stale loading state or season after changing streams.");
            if (loadingTop <= 0 || view.Choices.TransformToVisual(view.Panel).TransformPoint(default).Y != loadingTop)
                throw new InvalidOperationException($"The season selector moved the results area from {loadingTop} to {view.Choices.TransformToVisual(view.Panel).TransformPoint(default).Y}.");
            results.Add("The results area keeps its position when the season selector loads");
            var row = (Grid)((ListViewItem)view.Choices.ContainerFromIndex(0)).ContentTemplateRoot;
            DesignGallery.CheckHovers(view, "Stream seasons", results);
            var size = row.ActualSize;
            view.SetRowSurface(row, true);
            if ((row.BackgroundTransition != null) != DesktopMotion.EffectsEnabled || !ReferenceEquals(row.Background, view.Resources["RowHover"]))
                throw new InvalidOperationException("Unexpected hover policy.");
            var reduced = DesktopMotion.Reduced;
            DesktopMotion.Reduced = true;
            if (row.BackgroundTransition != null || !ReferenceEquals(row.Background, view.Resources["RowHover"]))
                throw new InvalidOperationException("Reduced motion lost the hovered surface or left a brush transition running.");
            DesktopMotion.Reduced = reduced;
            results.Add("Live reduced motion preserves the hovered stream row and stops its brush transition");
            view.LeaveRow(row, null!);
            view.UpdateLayout();
            if (!ReferenceEquals(row.Background, view.Resources["RowSurface"]) || size != row.ActualSize)
                throw new InvalidOperationException("A stream row shifted or stayed highlighted on exit.");
            view.SetRowSurface(row, true);
            view.ResetRow(row, new());
            if (row.BackgroundTransition != null) throw new InvalidOperationException("Hover survived recycling.");
            results.Add("Stream choices follow the latest season and release hover feedback on recycle");
            view.Search("first");
            if (view.Choices.Items.Count != 0 || view.Retry.Visibility == Visibility.Visible)
                throw new InvalidOperationException("A filtered season offered a provider retry.");
            view.Seasons.SelectedIndex = 0;
            if (view.Choices.Items.Single() is not StreamChoice { Episode.Season: 1 })
                throw new InvalidOperationException("Episode search did not follow the selected season.");
            view.Search("");
            var direct = new StreamChoice(new StreamOption("File", "", "https://example.test/video.mp4?token=abc"));
            var playlist = new StreamChoice(new StreamOption("HLS", "", "https://example.test/live.m3u8"));
            view.Seasons.Visibility = Visibility.Collapsed;
            view.ShowChoices([direct, playlist]);
            view.UpdateLayout();
            DesignGallery.CheckHovers(view, "Stream choices", results);
            var streamsTop = view.Choices.TransformToVisual(view.Panel).TransformPoint(default).Y;
            view.Search("token");
            view.UpdateLayout();
            if (streamsTop != loadingTop || view.Status.TransformToVisual(view.Panel).TransformPoint(default).Y != streamsTop)
                throw new InvalidOperationException("Autoplay moved the stream results area.");
            results.Add("Showing and hiding Autoplay keeps the results area in place");
            if (view.Choices.Items.Count != 0 || view.AutoPlay.Visibility == Visibility.Visible)
                throw new InvalidOperationException("Search matched a private stream URL.");
            view.Search(" hls ");
            var filteredRows = view.Choices.ItemsSource;
            view.Search("HLS");
            if (!ReferenceEquals(view.Choices.ItemsSource, filteredRows))
                throw new InvalidOperationException("An equivalent search rebound the visible rows.");
            results.Add("Equivalent stream searches preserve the visible rows without replaying their reveal");
            StreamPlan? plan = null;
            view.PlayRequested += (request, _) => plan = request;
            view.StartAutomatic(view.AutoPlay, new());
            if (plan == null || plan.Current != playlist.Stream || plan.AdvanceAfterFailure())
                throw new InvalidOperationException("Autoplay included a hidden stream.");
            results.Add("Search follows season changes and limits autoplay to visible streams");
            await view.CheckCompareAsync(results);
            view.NotifyDownload("Queued", true);
            DesignGallery.CheckHovers(view, "Stream download notice", results);
            if (direct.CanDownload != Visibility.Visible || direct.StreamingOnly == Visibility.Visible ||
                playlist.CanDownload == Visibility.Visible || playlist.StreamingOnly != Visibility.Visible ||
                view.DownloadNotice.Severity != InfoBarSeverity.Success || view.OpenDownloads.Visibility != Visibility.Visible)
                throw new InvalidOperationException("Stream eligibility or queue confirmation is incorrect.");
            view.NotifyDownload("Failed", false);
            if (view.DownloadNotice.Severity != InfoBarSeverity.Error || view.OpenDownloads.Visibility == Visibility.Visible)
                throw new InvalidOperationException("A failed download was presented as accepted.");
            results.Add("Files and playlists expose distinct download actions and feedback");
            view.Cancel();
            window.Content = null;
        }

        private async Task CheckCompareAsync(List<string> results)
        {
            static StreamChoice Row(int id, string label) => new(new StreamOption(
                "[RD+] Sample\nWEB-DL", $"{label}\n👤 {id} ⚙️ Index", $"https://example.test/{id}.mp4"));
            void Check(bool ok, string message)
            {
                if (!ok) throw new InvalidOperationException(message);
                results.Add(message);
            }
            bool Order(params StreamChoice[] rows) => Choices.Items.OfType<StreamChoice>().SequenceEqual(rows);

            Search("");
            Width = 1060;
            Height = 680;
            var hindi = Row(1, "Pilot.720p.Hindi.x264 💾 900 MB");
            var english = Row(2, "Pilot.1080p.English.AAC 💾 2 GB");
            var tamil = Row(3, "Pilot.2160p.Tamil.HEVC 💾 11 GB");
            var unknown = Row(4, "Pilot.mkv");
            ShowChoices([unknown, tamil, english, hindi]);
            UpdateLayout();
            Check(SortHeaders.Visibility == Visibility.Visible && CompactSort.Visibility == Visibility.Collapsed &&
                hindi.Wide == Visibility.Visible && ProviderText.Text == "Sample" && ServiceText.Text == "RD+" &&
                Order(tamil, hindi, english, unknown),
                "Compare shows the common provider and prioritizes primary and secondary audio preferences");
            SortColumn(SortLanguage, new());
            Check(Order(english, hindi, tamil, unknown), "Reversing language priority keeps unspecified audio last");

            var remux = new StreamChoice(new StreamOption("Sample", "BluRay.720p.REMUX 👤 0", "https://example.test/5"));
            var cam = new StreamChoice(new StreamOption("Sample", "CAM.2160p 👤 111", "https://example.test/6"));
            var untagged = new StreamChoice(new StreamOption("Sample", "Pilot", "https://example.test/7"));
            ShowChoices([cam, untagged, hindi, remux, english]);
            SortColumn(SortSource, new());
            Check(Order(remux, english, hindi, cam, untagged),
                "Source sorts by quality before resolution and keeps unrecognized sources last");
            SortColumn(SortSource, new());
            Check(Order(cam, english, hindi, remux, untagged), "Reversing source quality keeps unknown sources last");
            SortColumn(SortResolution, new());
            Check(Order(cam, english, remux, hindi, untagged), "Resolution ranks pixel heights with source quality breaking ties");
            SortColumn(SortResolution, new());
            Check(Order(remux, hindi, english, cam, untagged), "Lowest resolution first keeps missing heights last");
            SortColumn(SortPeers, new());
            Check(Order(cam, english, hindi, remux, untagged), "Peers sorts by count with zero before missing");
            SortColumn(SortPeers, new());
            Check(Order(remux, hindi, english, cam, untagged), "Fewest peers first keeps zero ahead of other counts");

            ShowChoices([unknown, tamil, english, hindi]);
            SortColumn(SortSize, new());
            Check(Order(tamil, english, hindi, unknown), "Descending file size compares bytes across units");
            SortColumn(SortSize, new());
            Check(Order(hindi, english, tamil, unknown), "Ascending file size keeps unknown sizes last");

            StreamPlan? plan = null;
            PlayRequested += (request, _) => plan = request;
            ToggleDetails(hindi);
            UpdateLayout();
            Check(hindi.Details == Visibility.Visible && english.Details == Visibility.Collapsed && plan == null,
                "Opening a release only expands that stream without starting playback");
            ToggleDetails(hindi);
            var root = (Grid)((ListViewItem)Choices.ContainerFromItem(hindi)).ContentTemplateRoot;
            Check(((Button)root.FindName("PlayButton")).Content is Microsoft.UI.Xaml.Shapes.Path
                { Data: not null, Fill: not null, ActualWidth: > 0, ActualHeight: > 0 }, "A repeated row renders its Play icon");
            void Invoke(string name)
            {
                var button = (Button)root.FindName(name);
                ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
            }
            StreamOption? download = null;
            DownloadRequested += (option, _) => download = option;
            Invoke("DownloadButton");
            for (var i = 0; i < 40 && download == null; i++) await Task.Delay(25);
            Check(download == hindi.Stream && plan == null && hindi.Details == Visibility.Collapsed,
                "Download uses the displayed stream without expanding or playing it");
            Invoke("PlayButton");
            for (var i = 0; i < 40 && plan == null; i++) await Task.Delay(25);
            Check(hindi.Details == Visibility.Collapsed && plan != null && plan.Current == hindi.Stream &&
                !plan.AdvanceAfterFailure(), "Manual Play uses exactly the selected stream");
            Width = 400;
            UpdateLayout();
            Check(CompactSort.Visibility == Visibility.Visible && SortHeaders.Visibility == Visibility.Collapsed &&
                hindi.Compact == Visibility.Visible && Order(hindi, english, tamil, unknown),
                "Compact sorting preserves the chosen order");
            var labels = UiStrings.Current;
            var menu = (MenuFlyout)CompactSort.Flyout;
            var sorts = menu.Items.OfType<ToggleMenuFlyoutItem>().ToArray();
            Check(sorts.Length == 10 &&
                sorts[2].Text.EndsWith(labels[LabelKey.StreamsHighestQuality]) &&
                sorts[3].Text.EndsWith(labels[LabelKey.StreamsLowestQuality]) &&
                sorts[4].Text.EndsWith(labels[LabelKey.StreamsPreferredFirst]),
                "Compact sorting describes source quality and preferred audio in the default direction first");

            bool Selected(int index) => sorts.Count(item => item.IsChecked) == 1 && sorts[index].IsChecked &&
                sorts.All(item => DialogPresentation.Part(item, "SelectionMark")?.Visibility ==
                    (item.IsChecked ? Visibility.Visible : Visibility.Collapsed));
            menu.ShowAt(CompactSort);
            try
            {
                for (var i = 0; i < 80 && (!menu.IsOpen || sorts[^1].ActualHeight == 0); i++) await Task.Delay(25);
                Check(menu.IsOpen && sorts.All(item => item.Icon != null && item.ActualHeight >= 40) && Selected(7),
                    "Opening the compact menu marks only the current file size direction");
                DesignGallery.CheckHover(sorts[7], "Selected compact sort", Check);
                SetSort(LabelKey.StreamsSize, true);
                Check(Selected(6) && Order(tamil, english, hindi, unknown),
                    "Reversing file size moves the compact menu selection and reorders streams");
                SetSort(LabelKey.StreamsSize, false);
            }
            finally { menu.Hide(); }

            // Equal quality preserves provider order in automatic plans even when the list is
            // sorted by size. The excluded UHD release would win if the search were lost.
            const int count = 96;
            var matches = Enumerable.Range(1, count).Select(i => Row(i + 10,
                $"Archive.{i}.1080p.English.mkv 💾 {count + 1 - i} GB")).ToArray();
            ShowChoices([tamil, .. matches]);
            Search("archive");
            UpdateLayout();
            var sorted = matches.Reverse().ToArray();
            Check(ResultCount.Text == count.ToString("N0") && Order(sorted) && FindName("Paging") == null,
                "Compare presents every filtered release in one size-sorted list without a pager");
            Check(Choices.ItemsPanelRoot is ItemsStackPanel && Choices.ContainerFromItem(sorted[^1]) == null,
                "The long stream list virtualizes offscreen releases");

            async Task ScrollToAsync(StreamChoice target)
            {
                Choices.ScrollIntoView(target);
                for (var i = 0; i < 80; i++)
                {
                    if (Choices.ContainerFromItem(target) is ListViewItem { ActualHeight: > 0 } item)
                    {
                        var top = item.TransformToVisual(Choices).TransformPoint(default).Y;
                        if (top >= -1 && top + item.ActualHeight <= Choices.ActualHeight + 1) return;
                    }
                    await Task.Delay(25);
                }
                throw new InvalidOperationException($"Could not scroll to {target.Description} in the stream comparison.");
            }

            var source = Choices.ItemsSource;
            await ScrollToAsync(sorted[^1]);
            await ScrollToAsync(sorted[0]);
            Check(ReferenceEquals(source, Choices.ItemsSource) && Order(sorted),
                "Scrolling to the last release and back preserves the full list and its order");
            plan = null;
            StartAutomatic(AutoPlay, new());
            if (plan == null) throw new InvalidOperationException("Autoplay did not produce a stream plan.");
            foreach (var match in matches)
            {
                if (plan.Current != match.Stream || plan.AdvanceAfterFailure() != (match != matches[^1]))
                    throw new InvalidOperationException("Autoplay lost the filtered provider order after scrolling.");
            }
            results.Add("Autoplay includes offscreen matches in provider order for ties");
        }
    }
}

namespace Nuvio.Desktop.Downloads
{
    public sealed partial class DownloadsView
    {
        internal static async Task CheckMotionAsync(Window window, List<string> results, ProfileServices profile)
        {
            var view = new DownloadsView(profile.Downloads);
            var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            view.Loaded += (_, _) => loaded.TrySetResult();
            window.Content = view;
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(5));
            for (var i = 0; i < 150 && view.refreshing; i++) await Task.Delay(20);
            if (view.refreshing) throw new TimeoutException("The initial download queue did not load.");
            view.ContentList.Visibility = view.Pending.Visibility = Visibility.Visible;
            var item = new Download(Guid.NewGuid(), new(1, "fixture", "one", "Test"), DownloadKind.Direct,
                DownloadStatus.Downloading, 10, 100);
            Update(view.Active, view.pending, new[] { item });
            view.UpdateLayout();
            var row = view.Active.ContainerFromIndex(0);
            Update(view.Active, view.pending, new[] { item with { Bytes = 20 } });
            Update(view.Active, view.pending, new[] { item with { Status = DownloadStatus.Paused, Bytes = 20 } });
            view.UpdateLayout();
            if (row == null || row != view.Active.ContainerFromIndex(0) || view.pending[0].Percent != 20 ||
                !view.pending[0].Item.CanResume) throw new InvalidOperationException("Download row lost its identity or progress.");
            results.Add("Progress and status changes reuse a download row and preserve its new action");
            DesignGallery.CheckHovers(view, "Paused download", results);
            var done = item with { Id = Guid.NewGuid(), Session = item.Session with { Title = "Finished" },
                Status = DownloadStatus.Completed };
            view.downloads = new[] { item, done };
            view.Search(" FINISH ");
            if (view.pending.Count != 0 || view.finished.Single().Item != done)
                throw new InvalidOperationException("Downloads search did not filter both sections.");
            view.UpdateLayout();
            DesignGallery.CheckHovers(view, "Completed download", results);
            view.SubmitSearch();
            if (FocusManager.GetFocusedElement(view.XamlRoot) is not Button { DataContext: DownloadRow match } || match.Item != done)
                throw new InvalidOperationException("Enter did not focus a matching download.");
            view.Search("missing");
            if (view.Empty.Visibility != Visibility.Visible || view.EmptyHint.Visibility == Visibility.Visible)
                throw new InvalidOperationException("Downloads search showed an empty-queue hint.");
            view.SetFullscreen(true);
            var back = 0;
            view.BackRequested += (_, _) => back++;
            ITitleBarSearch target = view;
            if (!target.EscapeSearch() || !view.fullscreen || view.SearchText.Length != 0 || back != 0 ||
                !target.EscapeSearch() || view.fullscreen || back != 0 || !target.EscapeSearch() || back != 1)
                throw new InvalidOperationException("Downloads Escape must clear the query, then exit fullscreen, then go back.");
            if (view.pending.Single().Item != item || view.finished.Single().Item != done)
                throw new InvalidOperationException("Clearing search lost a download.");
            results.Add("Search filters active and completed downloads without changing the queue");
            view.Width = 376;
            view.UpdateLayout();
            DesignGallery.CheckHovers(view, "Compact Downloads", results);
            if (view.MoreCommands.Visibility != Visibility.Visible || view.Fullscreen.Visibility != Visibility.Collapsed ||
                view.Header.Title != UiStrings.Current[LabelKey.ComposeSettingsRootDownloadsTitle])
                throw new InvalidOperationException("Downloads header did not adapt to a narrow window.");
            view.Width = 551;
            view.UpdateLayout();
            if (view.MoreCommands.Visibility != Visibility.Collapsed || view.ShowFolder.Visibility != Visibility.Visible)
                throw new InvalidOperationException("Downloads actions did not return at desktop width.");
            results.Add("Downloads exposes compact overflow and restores visible actions on resize");
            foreach (var kind in Enum.GetValues<DownloadKind>()) await view.CheckInvalidFieldAsync(kind, results);
            results.Add("Download forms retain drafts and focus missing titles, consent, index, port and rejected links");
            await view.CheckSubmitRetryAsync();
            results.Add("Download storage failures retain the draft until a successful retry");
            window.Content = null;
            await Cloud.CloudView.CheckSearchAsync(window, profile, results);
            await Servers.ServersView.CheckRetryAsync(window, results);
        }

        private async Task CheckSubmitRetryAsync()
        {
            var source = new TextBox { Text = "My draft" };
            var form = new StackPanel { Children = { source } };
            var attempts = 0;
            var showing = SubmitFormAsync("Storage retry", form, "Submit", source, () => null,
                _ => ++attempts == 1 ? Task.FromException(new UnauthorizedAccessException("private path")) : Task.CompletedTask);
            var modal = dialog ?? throw new InvalidOperationException("Test form did not open.");
            try
            {
                for (int i = 0; i < 80 && !source.IsLoaded; i++) await Task.Delay(25);
                var button = (Button)DialogPresentation.Part(modal, "PrimaryButton")!;
                var invoke = (IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke);
                invoke.Invoke();
                for (int i = 0; i < 80 && !form.Children.OfType<TextBlock>().Any(); i++) await Task.Delay(25);
                if (showing.IsCompleted || source.Text != "My draft" || !source.IsEnabled || !modal.IsPrimaryButtonEnabled ||
                    form.Children.OfType<TextBlock>().Single().Text != UiStrings.Current[LabelKey.SettingsFileFailed])
                    throw new InvalidOperationException("A storage failure did not leave the form ready to retry.");
                invoke.Invoke();
                if (!await showing.WaitAsync(TimeSpan.FromSeconds(5)) || attempts != 2)
                    throw new InvalidOperationException("Successful retry did not dismiss the download form.");
            }
            finally { if (!showing.IsCompleted) modal.Hide(); }
        }

        private async Task CheckInvalidFieldAsync(DownloadKind kind, List<string> results)
        {
            var showing = kind switch
            {
                DownloadKind.Direct => AddVideoAsync(),
                DownloadKind.Torrent => AddTorrentAsync(),
                _ => AddUsenetAsync()
            };
            var modal = dialog ?? throw new InvalidOperationException("Transfer form did not open.");
            try
            {
                var form = (StackPanel)((ScrollViewer)modal.Content).Content;
                var boxes = form.Children.OfType<TextBox>().ToArray();
                for (int i = 0; i < 80 && !boxes[0].IsLoaded; i++) await Task.Delay(25);
                DesignGallery.CheckHovers(modal, $"{kind} form", results);
                var button = (Button)DialogPresentation.Part(modal, "PrimaryButton")!;
                boxes[1].Text = "https://example.invalid/video.mp4";
                await ExpectErrorAsync(boxes[0], LabelKey.WindowsRequiredField);
                boxes[0].Text = "Keep this title";
                if (kind == DownloadKind.Direct)
                {
                    boxes[1].Text = "invalid";
                    await ExpectErrorAsync(boxes[1], LabelKey.WindowsInvalidDownloadLink);
                    return;
                }
                if (kind == DownloadKind.Usenet)
                {
                    boxes[2].Text = "example.invalid";
                    boxes[3].Text = "abc";
                    await ExpectErrorAsync(boxes[3], LabelKey.WindowsInvalidPort);
                    return;
                }
                boxes[1].Text = "https://example.invalid/video.torrent";
                boxes[2].Text = "abc";
                await ExpectErrorAsync(boxes[2], LabelKey.WindowsInvalidFileIndex);
                boxes[2].Text = "0";
                await ExpectErrorAsync(form.Children.OfType<CheckBox>().Last(), LabelKey.WindowsRequiredField);

                async Task ExpectErrorAsync(Control field, LabelKey key)
                {
                    var draft = boxes.Select(box => box.Text).ToArray();
                    ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
                    bool CorrectError() => form.Children.OfType<TextBlock>().Any(t => t.Text == UiStrings.Current[key]) &&
                        field.FocusState != FocusState.Unfocused;
                    for (int i = 0; i < 80 && !CorrectError(); i++) await Task.Delay(25);
                    if (showing.IsCompleted || !draft.SequenceEqual(boxes.Select(box => box.Text)) || !CorrectError())
                        throw new InvalidOperationException($"{kind} lost the draft or failed to focus the field for {key}.");
                }
            }
            finally
            {
                // Never add a download or contact a provider during this UI check.
                modal.Hide();
                await showing.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }
    }
}

namespace Nuvio.Desktop.Cloud
{
    public sealed partial class CloudView
    {
        internal static async Task CheckSearchAsync(Window window, ProfileServices profile, List<string> results)
        {
            var view = new CloudView(profile.Cloud);
            view.Loaded -= view.Opened; // Use the fixture listing instead of refreshing a real account.
            var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            view.Loaded += (_, _) => loaded.TrySetResult();
            window.Content = view;
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var file = new CloudFile(CloudProvider.Torbox, CloudKind.File, "1", "1", "First", "Test", 100);
            var other = file with { FileId = "2", Collection = "Second", Name = "Another" };
            var listing = new Application.Cloud.CloudListing(file.Provider, true, new[] { file, other }, null,
                new[] { file.Provider }, true, false);
            view.Render(listing);
            DesignGallery.CheckHovers(view, "Cloud library", results);
            view.Search("SECOND");
            if (view.Files.Items.Single() is not CloudRow row || row.File != other)
                throw new InvalidOperationException("Cloud search missed the matching folder.");
            using var request = new CancellationTokenSource();
            view.pending = request;
            ITitleBarSearch target = view;
            if (!target.EscapeSearch() || view.SearchText.Length != 0 || request.IsCancellationRequested ||
                !target.EscapeSearch() || !request.IsCancellationRequested)
                throw new InvalidOperationException("Cloud Escape must clear the query, then cancel pending work.");
            view.pending = null;
            view.Search("SECOND");
            view.Render(listing, [file]);
            if (view.SearchText.Length != 0 || view.Files.Items.Count != 1)
                throw new InvalidOperationException("Cached files inherited a previous folder filter.");
            view.Render(listing with { Connected = false });
            DesignGallery.CheckHovers(view, "Connected services", results);
            if (view.SearchPlaceholder.Length != 0)
                throw new InvalidOperationException("Search remained available in connected services.");
            results.Add("Cloud search matches folders and resets when the source changes");
        }
    }
}
