using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Nuvio.Application.Localization;
using Nuvio.Application.Player.Controls;
using Nuvio.Desktop.Settings;
using Nuvio.Domain.Streams;
using global::Windows.System;
using global::Windows.UI.ViewManagement;

namespace Nuvio.Desktop.Player;

/// <summary>Compiled into the isolated test build only. Exercise the native visual tree on its UI thread.</summary>
public sealed partial class PlayerView
{
    private FrameworkElement? FindSubtitleControl(string id)
    {
        UpdateLayout();
        return Find(SubtitleCard);

        FrameworkElement? Find(DependencyObject parent)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is FrameworkElement item)
                {
                    if (item.Visibility == Visibility.Collapsed) continue;
                    if (AutomationProperties.GetAutomationId(item) == id) return item;
                }
                if (Find(child) is { } match) return match;
            }
            return null;
        }
    }

    private bool HasSubtitleControl(string id) => FindSubtitleControl(id) != null;
    private T SubtitleControl<T>(string id) where T : FrameworkElement => FindSubtitleControl(id) as T
        ?? throw new InvalidOperationException($"Missing {typeof(T).Name} {id}");

    internal async Task CheckInteractionsAsync(MediaFixture media, List<string> results)
    {
        _timer.Stop();
        SetWindowActive(true);
        var strings = UiStrings.Current;
        FlowDirection = strings.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        void Check(bool ok, string title)
        {
            if (!ok) throw new InvalidOperationException(title);
            results.Add(title);
        }
        void CheckSliderHover(Slider slider, string label)
        {
            var value = slider.Value;
            DesignGallery.CheckHover(slider, label, Check);
            Check(slider.Value == value, $"{label} hover leaves its value unchanged");
        }
        static async Task Invoke(Button button)
        {
            var peer = new ButtonAutomationPeer(button);
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
            await Task.Delay(100);
        }

        bool HasKeyboardFocus(Control origin) => origin.FocusState == FocusState.Keyboard &&
            ReferenceEquals(FocusManager.GetFocusedElement(XamlRoot), origin);

        async Task CheckShortcutFocus(Control origin, VirtualKey key, string title)
        {
            if (!HasKeyboardFocus(origin)) await FocusManager.TryFocusAsync(origin, FocusState.Keyboard);
            if (!HasKeyboardFocus(origin))
                throw new InvalidOperationException($"{origin.Name} did not receive keyboard focus before {key}");
            if (!RouteKey(key) || !MenuOpen)
                throw new InvalidOperationException($"{key} did not open a menu from {origin.Name} (modified={Modified})");
            await CheckEscapeFocus(origin, title);
        }

        async Task CheckEscapeFocus(Control origin, string title)
        {
            // Listen before Escape so a delayed GotFocus cannot race the next shortcut.
            var restored = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnFocus(object sender, RoutedEventArgs args)
            {
                if (HasKeyboardFocus(origin)) restored.TrySetResult();
            }
            origin.GotFocus += OnFocus;
            try
            {
                if (!RouteKey(VirtualKey.Escape) || MenuOpen)
                    throw new InvalidOperationException($"Escape did not close the menu opened from {origin.Name}");
                await restored.Task.WaitAsync(TimeSpan.FromSeconds(3));
            }
            catch (TimeoutException error)
            {
                var focused = FocusManager.GetFocusedElement(XamlRoot) as FrameworkElement;
                throw new InvalidOperationException($"{title} (focus={focused?.Name}, state={origin.FocusState})", error);
            }
            finally { origin.GotFocus -= OnFocus; }
            Check(Chrome.Visibility == Visibility.Visible && HasKeyboardFocus(origin), title);
        }

        void Idle()
        {
            Focus(FocusState.Programmatic);
            _overlay.Hover = false;
            RenderFrame(Environment.TickCount64 + 3600);
        }

        RenderFrame(Environment.TickCount64);
        foreach (var light in new[] { true, false })
        {
            ProfileAppearance.ApplyContrast(role => (role is UIElementType.Window or UIElementType.HighlightText) == light
                ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black);
            UpdateLayout();
            Check(SeekRail.Height == 2 && Played.Height == 6 && ChapterMarks.Height == Played.Height &&
                VolumeRail.Height == 2 && VolumeFill.Height == 6 && VolumeBoostTint.Visibility == Visibility.Collapsed &&
                Identity.Background == Footer.Background && PauseIdentity.Background == Footer.Background &&
                Identity.Padding.Left > 0 && EpisodeCode.Opacity == 1 &&
                ((SolidColorBrush)SeekRail.Background).Color != _controlSurface.Color &&
                VolumeRail.Background == SeekRail.Background,
                $"Live {(light ? "light" : "dark")} contrast separates the title, played and unplayed rails");
            await CapturePartyAsync(light ? "contrast-light" : "contrast-dark");
            ShowAudio(Audio, new RoutedEventArgs());
            Check(MenuOpen && _panelAnimation == null && PanelCard.Opacity == 1 && Chrome.OpacityTransition == null &&
                PlayPause.Content is UIElement { ScaleTransition: null },
                "A contrast theme keeps the player panel, controls and hover icons still");
            CloseMenu();
        }
        ProfileAppearance.Reset();
        Check(ProfileAppearance.Contrast.HighContrast || (SeekRail.Height == 4 && Played.Height == 4 &&
            VolumeRail.Height == 4 && VolumeFill.Height == 4 && VolumeBoostTint.Visibility == Visibility.Visible &&
            Identity.Padding.Left == 0), "Ordinary playback restores its overlay after contrast mode");
        ShowAudio(Audio, new RoutedEventArgs());
        bool StretchesAlong(string property) => _panelAnimation?.Children.OfType<DoubleAnimationUsingKeyFrames>()
            .Any(tween => Storyboard.GetTargetProperty(tween) == property && tween.KeyFrames.Count == 3 &&
                ((SplineDoubleKeyFrame)tween.KeyFrames[1]).Value > 1 && ((SplineDoubleKeyFrame)tween.KeyFrames[2]).Value == 1) == true;
        Check(!AnimatePanels || StretchesAlong("ScaleY"), "The center panel stretches vertically and settles at full size");
        DesignGallery.CheckHovers(PanelCard, "Audio tracks and delay", Check);
        var tracks = _trackRows!;
        var original = tracks.Children[0];
        RefreshAudioTracks();
        bool unchanged = original == tracks.Children[0];
        media.SelectAudio(3);
        RefreshAudioTracks();
        bool selected = original != tracks.Children[0];
        media.AudioTracks = new[] { media.AudioTracks[1] };
        RefreshAudioTracks();
        Check(unchanged && selected && tracks.Children.Count == 1, "Tracks retain, reselect, remove");
        CloseMenu();

        Check(AutomationProperties.GetName(Resize) == strings[LabelKey.WindowsFitOrFill] &&
            ToolTipService.GetToolTip(PlayPause) as string == strings[LabelKey.WindowsPlayPause] &&
            ToolTipService.GetToolTip(Mute) as string == $"{strings[LabelKey.WindowsMuteUnmute]} (M)",
            "Transport help uses the active UI language");
        Task ClickSubtitle(string id) => Invoke(SubtitleControl<Button>(id));
        ShowSubtitles(Subtitles, new RoutedEventArgs());
        Check(!AnimatePanels || StretchesAlong("ScaleX"), "Subtitles settle horizontally from the trailing edge");
        bool PageEntersFrom(double offset) => _panelAnimation?.Children.OfType<DoubleAnimationUsingKeyFrames>()
            .Any(tween => Storyboard.GetTargetProperty(tween) == "X" &&
                tween.KeyFrames[0] is DiscreteDoubleKeyFrame start && start.Value == offset) == true;
        var second = SubtitleControl<ChoiceButton>("SubtitleSecondary");
        DesignGallery.CheckHovers(SubtitleCard, "Subtitle layers and tools", Check);
        Check(!second.Selected && AutomationProperties.GetName(second).Contains(strings[LabelKey.WindowsSecondSubtitles]) &&
            AutomationProperties.GetName(SubtitleControl<Button>("SubtitleOff")) ==
                strings.Format(LabelKey.WindowsSelected, strings[LabelKey.ComposeActionOff]) &&
            !HasSubtitleControl("SubtitleAddons") && HasSubtitleControl("SubtitleFile"),
            "Layer controls announce the current selection and omit unavailable providers");
        await Invoke(second);
        await ClickSubtitle("SubtitleTiming");
        Check(!AnimatePanels || (PageEntersFrom(10) && SubtitleTransform.ScaleX == 1 && ModalShade.Opacity == 1),
            "Entering subtitle timing moves the page inside the settled panel");
        var earlier = SubtitleControl<Button>("SubtitleDelay-100");
        await Invoke(earlier);
        string offset = strings.IsRightToLeft ? "\u200e-100\u200e" : "-100";
        Check(SubtitleControl<TextBlock>("SubtitleDelay").Text == strings.Format(LabelKey.WindowsDelay, offset) &&
            earlier.FlowDirection == FlowDirection.LeftToRight && media.SecondarySubtitleDelay.TotalMilliseconds == -100 &&
            media.SubtitleDelay == TimeSpan.Zero && !HasSubtitleControl("TimingReference"),
            "Signed secondary delay stays readable and independent");
        await ClickSubtitle("SubtitleDelay0");
        await ClickSubtitle("SubtitlePrimary");
        DesignGallery.CheckHovers(SubtitleCard, "Subtitle timing", Check);
        Check(HasSubtitleControl("TimingReference") && HasSubtitleControl("FindTiming") && HasSubtitleControl("SpeechModel"),
            "Primary timing exposes auto-sync and speech controls");
        await ClickSubtitle("SubtitleSecondary");
        await ClickSubtitle("SubtitleBack");
        Check(!AnimatePanels || PageEntersFrom(-10), "Back reverses the subtitle page transition");
        await ClickSubtitle("SubtitleAppearance");
        var originalColor = SecondaryCaption.Foreground;
        var cyan = SubtitleControl<ChoiceButton>("SubtitleColorCyan");
        await Invoke(cyan);
        var sample = SubtitleControl<TextBlock>("SubtitlePreview");
        Check(cyan.Selected && cyan.Label == strings[LabelKey.WindowsCyan] &&
            ((SolidColorBrush)SecondaryCaption.Foreground).Color == Microsoft.UI.Colors.Cyan &&
            ((SolidColorBrush)PrimaryCaption.Foreground).Color == Microsoft.UI.Colors.White &&
            sample.Foreground == SecondaryCaption.Foreground && media.SecondarySubtitleDelay == TimeSpan.Zero,
            "Localized swatches update only the active layer and live preview");
        SecondaryCaption.Foreground = originalColor;
        var scale = SubtitleControl<Slider>("SubtitleScale");
        DesignGallery.CheckHovers(SubtitleCard, "Subtitle appearance", Check);
        CheckSliderHover(scale, "Subtitle size");
        scale.Value = 1.4;
        SubtitleControl<ToggleSwitch>("SubtitleTop").IsOn = true;
        Check(PrimaryCaption.FontSize == SecondaryCaption.FontSize && sample.FontSize > 24 &&
            Captions.VerticalAlignment == VerticalAlignment.Top, "Size and placement apply to both lines and the preview");
        scale.Value = 1;
        SubtitleControl<ToggleSwitch>("SubtitleTop").IsOn = false;
        CloseMenu();

        media.SubtitleTracks = (Nuvio.Application.Player.PlaybackTrack[])[
            new(4, "Embedded", "de") { SupportsSecondLine = false }, new(-1, "Sidecar", "fr", true),
            new(3, "English SDH", "eng"), new(2, "Turkish", "tur", IsForced: true), new(5, "Spanish", "es")];
        ShowSubtitles(Subtitles, new RoutedEventArgs());
        var filter = SubtitleControl<TextBox>("SubtitleSearch");
        filter.Focus(FocusState.Keyboard);
        filter.Text = "SDH";
        await Task.Delay(60);
        Check(SubtitleControl<ChoiceButton>("PrimaryTrack3").Label == UiStrings.LanguageName("en") &&
            !HasSubtitleControl("PrimaryTrack4") && !HasSubtitleControl("SubtitleOff"),
            "Filtering uses track details and resolves three-letter languages");
        filter.Text = "nomatch";
        await Task.Delay(60);
        Check(SubtitleControl<TextBlock>("SubtitleStatus").Text == strings[LabelKey.ComposePlayerNoSubtitlesFound],
            "A filter with no matches reports an empty result");
        var clear = (Button)DialogPresentation.Part(filter, "DeleteButton")!;
        DesignGallery.CheckHover(clear, "Clear subtitle search", Check);
        await Invoke(clear);
        Check(filter.Text == "" && clear.Visibility == Visibility.Collapsed, "Clear resets the subtitle filter");
        DesignGallery.CheckHovers(SubtitleCard, "Subtitle tracks and search", Check);
        Check(AutomationProperties.GetHelpText(SubtitleControl<Button>("PrimaryTrack2")).Contains(strings[LabelKey.WindowsSubtitleForced]),
            "Forced tracks are labeled even if the title omits the flag");
        await ClickSubtitle("PrimaryTrack3");
        Check(!MenuOpen && media.SubtitleId == 3, "Selecting the primary track returns to the player");
        Subtitles.Focus(FocusState.Keyboard);
        ShowSubtitles(Subtitles, new RoutedEventArgs());
        SubtitleControl<TextBox>("SubtitleSearch").Focus(FocusState.Keyboard);
        Check(Chrome.Visibility == Visibility.Collapsed && !RouteKey(VirtualKey.M) &&
            !RouteWheel(false, 1, false, false, false), "Search keeps keyboard shortcuts and the wheel away from playback");
        await CheckEscapeFocus(Subtitles, "Escape restores keyboard focus to the subtitle opener");
        foreach (var origin in new Control[] { SeekSlider, PlayPause })
        foreach (var key in new[] { VirtualKey.A, VirtualKey.C, VirtualKey.I, VirtualKey.GamepadView,
                                   VirtualKey.GamepadX, VirtualKey.GamepadMenu })
        {
            await CheckShortcutFocus(origin, key, $"{key} restores keyboard focus to {origin.Name}");
        }
        ShowSubtitles(Subtitles, new RoutedEventArgs());
        await ClickSubtitle("SubtitleSecondary");
        var sidecar = SubtitleControl<ChoiceButton>("SecondaryTrack-1");
        Check(!HasSubtitleControl("SecondaryTrack4") &&
            SubtitleControl<TextBlock>("SubtitleHint").Text == strings[LabelKey.WindowsSecondSubtitleLocal],
            "Second line offers only supported text tracks");
        await Invoke(sidecar);
        _subtitleMenu!.RefreshTracks();
        Check(sidecar.Selected && sidecar == SubtitleControl<ChoiceButton>("SecondaryTrack-1") &&
            media.SecondarySubtitleId == -1 && media.SubtitleId == 3,
            "Secondary confirmation keeps its row and the primary selection");
        media.SubtitleTracks = media.SubtitleTracks.Append(new(-2, "Another file", "es", true)).ToArray();
        _subtitleMenu.RefreshTracks();
        Check(HasSubtitleControl("SecondaryTrack-2") && sidecar == SubtitleControl<ChoiceButton>("SecondaryTrack-1"),
            "New local files append without replacing the active subtitle row");
        media.SecondarySubtitleFailed = true;
        _subtitleMenu.RefreshTracks();
        Check(SubtitleControl<TextBlock>("SubtitleHint").Text == strings[LabelKey.WindowsSecondSubtitleFailed],
            "Failed replacement reports a recovery hint");
        DismissModal(ModalShade, null!);
        Check(!MenuOpen, "Tapping the modal shade closes the player panel");
        media.SecondarySubtitleFailed = false;
        Width = 380;
        Height = 338;
        UpdateLayout();
        ShowSubtitles(PlayerSettings, new RoutedEventArgs());
        var compactTool = SubtitleControl<Button>("SubtitleTiming");
        DesignGallery.CheckHovers(SubtitleCard, "Compact subtitles", Check);
        Check(SubtitleCard.ActualHeight <= ActualHeight - 23 && SubtitleCard.ActualWidth <= ActualWidth - 23 &&
            compactTool.ActualWidth >= 40, "Short windows keep subtitle tools and the track list within the player");
        await ClickSubtitle("SubtitleAppearance");
        Width = 900;
        Height = 660;
        UpdateLayout();
        await ClickSubtitle("SubtitleBack");
        Check(SubtitleControl<Button>("SubtitleTiming") != compactTool && HasSubtitleControl("PrimaryTrack3"),
            "Resize while editing restores the full toolbar and the active layer");
        await ClickSubtitle("SubtitleOff");
        Check(!MenuOpen && media.SubtitleId == null && media.SecondarySubtitleId == -1, "Off changes only the chosen layer");
        Width = Height = double.NaN;
        UpdateLayout();
        media.SelectSubtitle(null, true);
        media.SubtitleTracks = [];
        await CheckAddonSubtitlesAsync(media, Invoke, Check);

        RouteWheel(false, 1, false, false, false);
        RouteWheel(true, 1, false, false, false);
        RouteWheel(false, 1, false, true, false);
        bool modified = RouteWheel(false, 1, false, false, true);
        RenderFrame(Environment.TickCount64 + 120);
        Check(media.Snapshot.Volume == 55 && media.Snapshot.Position.TotalSeconds == 40 && !modified, "Wheel routing");

        Idle();
        bool hidden = !Chrome.IsHitTestVisible;
        Reveal();
        RenderFrame(Environment.TickCount64 + 2500);
        Check(hidden && Chrome.IsHitTestVisible && Chrome.Opacity == 1, "Motion reveals idle controls");
        _overlay.Hover = true;
        RenderFrame(Environment.TickCount64 + 3600);
        bool held = Chrome.IsHitTestVisible;
        Idle();
        Check(held && !Chrome.IsHitTestVisible, "Hover holds controls");
        Reveal();
        UpdateLayout();

        VolumeSlider.Focus(FocusState.Keyboard);
        RouteKey(VirtualKey.Right);
        Check(media.Snapshot.Volume == 60 && _seekAt == 0, "Volume arrow stays on slider");
        media.SetVolume(120);
        RouteKey(VirtualKey.Down);
        bool lowered = media.Snapshot.Volume == 115;
        RouteKey(VirtualKey.Up);
        ToggleMute();
        ToggleMute();
        bool restoredVolume = media.Snapshot.Volume == 120;
        media.SetVolume(150);
        RouteKey(VirtualKey.Up);
        Check(lowered && restoredVolume && media.Snapshot.Volume == 150,
            "Focused volume arrows and mute restore cover the full slider range");
        media.SetVolume(60);
        RenderFrame(Environment.TickCount64);
        bool external = false;
        ArrangeControls();
        bool unavailable = External.Visibility == Visibility.Collapsed;
        EnableExternal("VLC", () => external = true);
        ArrangeControls();
        await Invoke(External);
        Check(unavailable && external && AutomationProperties.GetName(External) ==
            strings.Format(LabelKey.WindowsOpenInPlayer, "VLC"), "External handoff visibility");

        Task? transfer = null;
        bool pausedAtLaunch = false;
        bool accept = false;
        EnableExternal("external player", () => transfer = HandoffAsync(() =>
        {
            pausedAtLaunch = media.Snapshot.IsPaused;
            return Task.FromResult(accept);
        }));
        await Invoke(External);
        await transfer!;
        Check(pausedAtLaunch && !media.Snapshot.IsPaused, "Cancelling external launch resumes playback");
        accept = true;
        await Invoke(External);
        await transfer!;
        Check(media.Snapshot.IsPaused, "Successful external dispatch keeps playback paused");
        accept = false;
        await Invoke(External);
        await transfer!;
        Check(media.Snapshot.IsPaused, "Cancelled handoff preserves pause");
        media.SetPaused(false);

        Mute.Focus(FocusState.Keyboard);
        int before = media.PauseChanges;
        bool intercepted = RouteKey(VirtualKey.Space);
        if (!intercepted) await Invoke(Mute);
        Check(!intercepted && before == media.PauseChanges && media.Snapshot.Volume == 0, "Space delegates focused button");
        media.SetPaused(true);
        SeekSlider.Focus(FocusState.Pointer);
        RouteKey(VirtualKey.Space);
        ReleaseSpace();
        Check(!media.Snapshot.IsPaused, "Space resumes after timeline click");
        Idle();
        before = media.PauseChanges;
        BeginVideoPress(true);
        TapVideo();
        RenderFrame(Environment.TickCount64 + 300);
        Check(Chrome.IsHitTestVisible && before == media.PauseChanges, "Touch reveals without pausing");
        foreach (bool paused in new[] { false, true })
        {
            media.SetPaused(paused);
            before = media.PauseChanges;
            BeginVideoPress(false);
            ApplyInput(_input.Release(PressTarget.Video));
            TapVideo();
            BeginVideoPress(false);
            ApplyInput(_input.Release(PressTarget.Video));
            OnVideoDoubleTapped(Screen, null!);
            RenderFrame(Environment.TickCount64 + _system.DoubleClickTime + 1);
            Check(IsFullscreen && before == media.PauseChanges && media.Snapshot.IsPaused == paused,
                $"Double-click preserves playback while entering fullscreen (paused = {paused})");
            RouteKey(VirtualKey.Escape);
        }
        media.SetPaused(false);

        Idle();
        RouteKey(VirtualKey.Tab);
        PlayPause.Focus(FocusState.Keyboard);
        RenderFrame(Environment.TickCount64 + 3600);
        Check(Chrome.IsHitTestVisible && PlayPause.FocusState == FocusState.Keyboard, "Tab keeps controls visible");
        Focus(FocusState.Programmatic);
        await Task.Delay(80); // WinUI queues GotFocus and LostFocus after the focus request.
        RouteKey(VirtualKey.Space);
        RenderFrame(Environment.TickCount64 + 300);
        bool fast = media.Rate == 2;
        ReleaseSpace();
        bool restored = media.Rate == 1.25;
        RouteKey(VirtualKey.Space);
        RenderFrame(Environment.TickCount64 + 300);
        Mute.Focus(FocusState.Keyboard);
        await Task.Delay(80);
        Check(fast && restored && media.Rate == 1.25, $"Hold restores speed on release or blur ({fast}, {restored}, {media.Rate})");
        ShowAudio(Audio, new RoutedEventArgs());
        Check(!RouteWheel(false, 1, false, true, false) && _seekAt == 0, "Panel wheel does not seek");
        ShowSpeed(Audio, new RoutedEventArgs());
        Check((!AnimatePanels || PageEntersFrom(10)) && ModalShade.Opacity == 1 && PanelCard.Opacity == 1,
            "Replacing the current player page retains the shade and panel");
        SetWindowActive(false);
        Check(MenuOpen && _panelAnimation == null && Chrome.OpacityTransition == null && !LoadingRing.IsActive &&
            PanelRows.Opacity == 1 && PlayPause.Content is UIElement { ScaleTransition: null },
            "Deactivation stops player motion without hiding the current page");
        SetWindowActive(true);
        ShowAudio(Audio, new RoutedEventArgs());
        Check(!DesktopMotion.EffectsEnabled || (PageEntersFrom(10) && Chrome.OpacityTransition != null),
            "Player motion resumes on the next page after activation");
        bool reduced = DesktopMotion.Reduced;
        DesktopMotion.Reduced = true;
        Check(MenuOpen && _panelAnimation == null && PanelRows.Opacity == 1 && PanelTitle.Opacity == 1 &&
            PanelRows.RenderTransform is not TranslateTransform { X: not 0 },
            "Reducing motion during a page change keeps its controls visible in place");
        DesktopMotion.Reduced = reduced;
        CloseMenu();

        _glassLights[1].Follow(TransportGroup.ActualSize / 2);
        Check(!AnimatePanels || !DesktopMotion.SystemSettings.AdvancedEffectsEnabled ||
            ElementCompositionPreview.GetElementChildVisual(TransportGroup) != null,
            "The player transport can reflect a pointer without moving its buttons");
        _overlay.ReduceMotion = true;
        ApplyMotion(true);
        _glassLights[1].Follow(TransportGroup.ActualSize / 2);
        Check(ElementCompositionPreview.GetElementChildVisual(TransportGroup) == null,
            "Player-only reduced motion removes and suppresses the transport reflection");
        ShowAudio(Audio, new RoutedEventArgs());
        ShowSpeed(Audio, new RoutedEventArgs());
        Check(MenuOpen && _panelAnimation == null && PanelCard.Opacity == 1 && PanelRows.Opacity == 1,
            "Player-only reduced motion skips panel and page travel");
        CloseMenu();
        UpdateIconScale(PlayPause, pointerOver: true, pressed: false);
        Check(PlayPause.Content is UIElement { ScaleTransition: null } still && still.Scale == Vector3.One,
            "Reduced motion keeps the playback icon still on hover");
        var wash = DialogPresentation.Part(PlayPause, "Wash")!;
        var press = (ScaleTransform)((Grid)wash.Parent).RenderTransform;
        VisualStateManager.GoToState(PlayPause, "Pressed", true);
        Check(wash.Opacity == 1 && press.ScaleX == 1 && press.ScaleY == 1,
            "Player-only reduced motion preserves the button tint without press scaling");
        VisualStateManager.GoToState(PlayPause, "Normal", false);
        ConfigureOverlay("Guide", [], new(TimeSpan.Zero, TimeSpan.FromSeconds(60), "Skip intro"));
        Focus(FocusState.Programmatic);
        long now = Environment.TickCount64;
        RefreshOverlays(media.Snapshot, now);
        RefreshOverlays(media.Snapshot with { Position = TimeSpan.FromSeconds(44) }, now + 4000);
        bool guideVisible = Guide.Visibility == Visibility.Visible;
        RefreshOverlays(media.Snapshot with { Position = TimeSpan.FromSeconds(45.5) }, now + 5500);
        bool guideEnded = Guide.Visibility == Visibility.Collapsed;
        RefreshOverlays(media.Snapshot with { Position = TimeSpan.FromSeconds(49) }, now + 9000);
        bool skipVisible = SkipPrompt.Visibility == Visibility.Visible && SkipProgress.Visibility == Visibility.Collapsed;
        DesignGallery.CheckHovers(SkipPrompt, "Skip prompt with reduced motion", Check);
        media.SetPaused(true);
        RefreshOverlays(media.Snapshot, now + 10500);
        bool ended = SkipPrompt.Visibility == Visibility.Collapsed;
        RefreshOverlays(media.Snapshot, now + 14500);
        bool wait = PauseInfo.Visibility == Visibility.Collapsed;
        RefreshOverlays(media.Snapshot, now + 16000);
        Check(skipVisible && ended && wait && PauseInfo.Visibility == Visibility.Visible, "Reduced motion preserves skip and pause deadlines");
        Check(guideVisible && guideEnded, "Parental guide lasts five seconds");

        bool appOverride = Chrome.OpacityTransition == null;
        _overlay.ReduceMotion = false;
        ApplyMotion(false);
        bool systemOverride = Chrome.OpacityTransition == null;
        ApplyMotion(true);
        Check(appOverride && systemOverride && Chrome.OpacityTransition?.Duration == TimeSpan.FromMilliseconds(DesktopMotion.Fast),
            "Live motion policy restores the short controls fade");
        Reveal();
        UpdateLayout();
        // VisualStateManager does not change the read-only IsPointerOver or IsPressed flags.
        foreach (var button in TransportButtons().Where(b => b.Visibility == Visibility.Visible && b.IsEnabled))
        {
            var icon = (UIElement)button.Content;
            var size = button.ActualSize;
            UpdateIconScale(button, pointerOver: true, pressed: false);
            bool hovered = icon.Scale.X > 1 && icon.Scale.X == icon.Scale.Y &&
                icon.CenterPoint == new Vector3(icon.ActualSize / 2, 0) && button.Scale == Vector3.One;
            UpdateIconScale(button, pointerOver: true, pressed: true);
            bool pressed = icon.Scale == Vector3.One;
            UpdateIconScale(button, pointerOver: false, pressed: false);
            Check(hovered && pressed && icon.Scale == Vector3.One && button.ActualSize == size,
                $"{button.Name} lifts its icon on hover and leaves press feedback to the button face");
        }
        ConfigureOverlay(null, (PlayerChapter[])[new(TimeSpan.Zero, "Opening"), new(TimeSpan.FromMinutes(1), "Finale")], null);
        Check(MediaTitle.Text == "Afterlight" && EpisodeCode.Text == strings.Format(LabelKey.ComposePlayerEpisodeCodeFull, 1, 3) &&
            PauseTitle.Text == "Afterlight · S01E03", "The header separates localized episode details from the catalog title");
        Check(ChapterMarks.Children.Count == 1 && Math.Abs(Canvas.GetLeft(ChapterMarks.Children[0]) + 1 - .6 * SeekTrack.ActualWidth) < 1,
            "The timeline marks chapter boundaries inside the video");
        int seeks = media.Seeks;
        PreviewAt(.75, fromPointer: true);
        bool preview = PreviewTime.Text == "01:15" && PreviewChapter.Text == "Finale" && media.Seeks == seeks;
        HideSeekPreview(SeekSlider, null!);
        Check(SeekPoint.Visibility == Visibility.Collapsed && SeekBubble.Visibility == Visibility.Collapsed,
            "Leaving an unfocused timeline clears the hover marker and chapter bubble");
        SeekSlider.Focus(FocusState.Keyboard);
        await Task.Delay(80);
        bool keyboard = PreviewChapter.Text == "Opening";
        PreviewAt(.75, fromPointer: true);
        media.Snapshot = media.Snapshot with { Position = TimeSpan.FromSeconds(41) };
        RenderFrame(Environment.TickCount64 + 120);
        Check(SeekSlider.Value == 41 && PreviewTime.Text == "01:15" && PreviewChapter.Text == "Finale",
            "Playback advances under a stationary pointer without replacing its chapter preview");
        HideSeekPreview(SeekSlider, null!);
        Check(SeekBubble.Visibility == Visibility.Visible && PreviewTime.Text == "00:41" &&
            PreviewChapter.Text == "Opening" && media.Seeks == seeks,
            "Pointer exit restores the keyboard timeline position and chapter without seeking");
        _scrubbing = true;
        SeekSlider.Value = 85;
        HideSeekPreview(SeekSlider, null!);
        RenderFrame(Environment.TickCount64 + 300);
        bool dragging = SeekBubble.Visibility == Visibility.Visible && PreviewTime.Text == "01:25" && media.Seeks == seeks;
        _scrubbing = false;
        RenderFrame(Environment.TickCount64 + 400);
        Check(preview && keyboard && dragging && media.Seeks == seeks + 1, $"Preview on hover, focus, drag ({preview}, {keyboard}, {dragging})");
        Check(_awaitingSeek, "Queueing a seek does not claim completion");
        media.Snapshot = media.Snapshot with { LastSeek = new(1, TimeSpan.FromSeconds(85), true) };
        RenderFrame(Environment.TickCount64 + 450);
        var sliderPeer = FrameworkElementAutomationPeer.CreatePeerForElement(SeekSlider);
        var range = (IRangeValueProvider)sliderPeer.GetPattern(PatternInterface.RangeValue);
        Check(!_awaitingSeek && range.Value == 85 && range.Maximum == 100 && sliderPeer.GetHelpText().Contains("01:25 / 01:40"),
            "The timeline exposes elapsed and total seconds with readable time");
        SeekTo(95);
        RenderFrame(Environment.TickCount64 + 500);
        media.Snapshot = media.Snapshot with { Position = TimeSpan.FromSeconds(85), LastSeek = new(2, TimeSpan.FromSeconds(95), false) };
        RenderFrame(Environment.TickCount64 + 550);
        Check(!_awaitingSeek && range.Value == 85 && sliderPeer.GetHelpText().Contains("01:25 / 01:40"),
            "Rejected seeks keep the confirmed time");
        media.Snapshot = media.Snapshot with { IsSeekable = false };
        RenderFrame(Environment.TickCount64 + 600);
        RouteKey(VirtualKey.J);
        SeekTo(30);
        Check(!SeekSlider.IsEnabled && !Rewind.IsEnabled && !Forward.IsEnabled && !Chapters.IsEnabled && _seekAt == 0,
            "Non-seekable sources disable the timeline, jumps, chapters and keyboard seeks");
        media.Snapshot = media.Snapshot with { IsSeekable = true };
        RenderFrame(Environment.TickCount64 + 650);
        var loading = media.Snapshot with { IsReady = false };
        RefreshOverlays(loading with { Duration = TimeSpan.Zero }, now);
        Check(_loadingAnimation == null && LoadingRing.IsActive, "Opening reveals the loading surface and label together");
        RefreshOverlays(loading, now);
        var animation = _loadingAnimation;
        RefreshOverlays(loading, now);
        bool one = animation != null && animation == _loadingAnimation;
        ApplyMotion(false);
        Check(one && !LoadingRing.IsActive && _loadingAnimation == null, "Loading animates once per changed message");
        RefreshOverlays(media.Snapshot, now);
        ApplyMotion(true);
        ShowSpeed(Speed, new());
        DesignGallery.CheckHovers(PanelCard, "Playback speeds", Check);
        ShowChapters(Chapters, new());
        DesignGallery.CheckHovers(PanelCard, "Chapters", Check);
        CloseMenu();

        var items = Enumerable.Range(0, 40).Select(i => new StreamOption("Stream " + i, "", "https://example.test/" + i)).ToList();
        StreamPlan? selectedPlan = null;
        List<(bool Next, bool Refresh)> loads = [];
        var failReload = false;
        EnableStreams((next, _, refresh) =>
        {
            if (failReload) throw new IOException("private URL");
            loads.Add((next, refresh));
            return Task.FromResult<IReadOnlyList<StreamOption>>(items);
        }, (_, plan) => selectedPlan = plan, canPlayNext: true);
        OpenStreams(Sources, false);
        Check(_sourceAnimation == null, "Cached streams enter with the panel without a second fade");
        var list = (StackPanel)PanelRows.Children.Last();
        var first = list.Children[0];
        UpdateLayout();
        DesignGallery.CheckHovers(PanelCard, "Stream actions and sources", Check);
        PanelScroll.ChangeView(null, 600, null, true);
        await Task.Delay(100);
        var scroll = PanelScroll.VerticalOffset;
        var panelAnimation = _panelAnimation;
        items.Add(new("Late", "", "https://example.test/late"));
        await Invoke((Button)PanelRows.Children[2]);
        Check(scroll > 0 && PanelScroll.VerticalOffset == scroll && list.Children[0] == first &&
            list.Children.Count == 41 && _panelAnimation == panelAnimation, "Late sources retain rows and scroll");
        OpenStreams(Next, true);
        list = (StackPanel)PanelRows.Children.Last();
        var originalItems = items;
        items = [];
        await Invoke((Button)PanelRows.Children[2]);
        var autoplay = (Button)PanelRows.Children[0];
        bool cleared = list.Children.Count == 0 && !autoplay.IsEnabled;
        var sourceStatus = (TextBlock)PanelRows.Children[1];
        Check(AutomationProperties.GetLiveSetting(sourceStatus) == AutomationLiveSetting.Polite &&
            sourceStatus.Text == strings[LabelKey.ComposePlayerNoStreamsFound],
            "Empty reload results use a localized live region");
        failReload = true;
        await Invoke((Button)PanelRows.Children[2]);
        Check(sourceStatus.Visibility == Visibility.Visible && sourceStatus.Text == strings[LabelKey.WindowsStreamLoadFailed],
            "The live region announces a failed reload without provider details");
        failReload = false;
        items = originalItems;
        await Invoke((Button)PanelRows.Children[2]);
        Check(cleared && list.Children.Count == 41 && autoplay.IsEnabled, "Episode results return after empty refresh");
        (bool Next, bool Refresh)[] expectedLoads = [(false, false), (false, true), (true, false), (true, true), (true, true)];
        Check(loads.SequenceEqual(expectedLoads),
            "Only explicit reloads refresh current or next episode sources");
        var beforePlay = loads.Count;
        await Invoke(autoplay);
        Check(loads.Count == beforePlay && selectedPlan?.Current == originalItems[0] && selectedPlan.AdvanceAfterFailure(),
            "Next episode uses the displayed options with automatic fallback");
        RouteKey(VirtualKey.GamepadRightShoulder);
        RenderFrame(Environment.TickCount64 + 120);
        RouteKey(VirtualKey.GamepadMenu);
        bool menu = MenuOpen;
        RouteKey(VirtualKey.GamepadB);
        Check(media.Snapshot.Position.TotalSeconds == 95 && menu && !MenuOpen, "Controller shoulder, menu and back");

        EnableChangeSource(() => { });
        await CheckPlayerUpdatesAsync(media, Check);
        Reveal();
        bool SplitControlsFit()
        {
            static double End(FrameworkElement element, FrameworkElement parent) =>
                element.TransformToVisual(parent).TransformBounds(new(0, 0, element.ActualWidth, element.ActualHeight)).Right;
            static double Start(FrameworkElement element, FrameworkElement parent) =>
                element.TransformToVisual(parent).TransformBounds(new(0, 0, element.ActualWidth, element.ActualHeight)).Left;
            double playCenter = (Start(PlayPause, Footer) + End(PlayPause, Footer)) / 2;
            return Math.Abs(playCenter - Footer.ActualWidth / 2) <= 1.5 &&
                VolumeGroup.ActualWidth > 0 && TransportGroup.ActualWidth > 0 && ToolsGroup.ActualWidth > 0 &&
                new[] { VolumeGroup, TransportGroup, ToolsGroup }.All(group =>
                    Math.Abs(group.CornerRadius.TopLeft * 2 - group.ActualHeight) <= 1.5) &&
                End(VolumeGroup, Footer) < Start(TransportGroup, Footer) &&
                End(TransportGroup, Footer) < Start(ToolsGroup, Footer) &&
                Tools.ActualWidth >= Tools.DesiredSize.Width - 1 && PlayerSettings.ActualWidth > 0 &&
                Rewind.ActualWidth > 0 && Forward.ActualWidth > 0;
        }
        foreach (var width in new[] { 320, 380, 540, 640, 767, 768, 1023, 1024, 1439, 1440 })
        {
            Width = width;
            Height = 338;
            UpdateLayout();
            bool shortView = MediaTitle.Visibility == Visibility.Collapsed && SplitControlsFit();
            if (width == 380)
                await CheckShortcutFocus(SeekSlider, VirtualKey.A,
                    "Seek retains keyboard focus when the audio command is in overflow");
            Height = 660;
            UpdateLayout();
            var expected = PlayerLayout.For(width, 660);
            Check(shortView && MediaTitle.FontSize == expected.Title && Footer.Margin.Left == expected.Side &&
                SplitControlsFit(), $"Split controls, centered playback at {width}, short and regular heights");
        }
        Reveal();
        DesignGallery.CheckHovers(Chrome, "Player header, transport and clock", Check);
        CheckSliderHover(VolumeSlider, "Volume");
        double MutePosition()
        {
            UpdateLayout();
            return Mute.TransformToVisual(Footer).TransformPoint(default).X;
        }
        UpdateClock(TimeSpan.Zero, TimeSpan.Zero);
        var beforeDuration = MutePosition();
        UpdateClock(TimeSpan.FromHours(1), TimeSpan.FromHours(12));
        var afterHour = MutePosition();
        Check(Elapsed.Text == "1:00:00" && ClockText.Text == "−11:00:00" &&
            Math.Abs(PlayheadOffset.X + Playhead.Width / 2 - Played.Width) < 0.1,
            "Timeline separates elapsed and remaining time and anchors the playhead to the fill");
        ToggleRemaining(Clock, new());
        var remaining = MutePosition();
        ToggleRemaining(Clock, new());
        Check(Clock.ActualWidth > 0 && VolumeTrack.ActualWidth > 0 &&
            beforeDuration == afterHour && remaining == afterHour && MutePosition() == beforeDuration,
            "Volume controls stay put as duration arrives, playback passes an hour and the clock switches modes");

        var audioName = AutomationProperties.GetName(Audio);
        var title = MediaTitle.Text;
        MediaTitle.Text = string.Concat(Enumerable.Repeat("A long series title ", 25));
        AutomationProperties.SetName(Audio, MediaTitle.Text);
        ArrangeControls();
        UpdateLayout();
        Check(MediaTitle.IsTextTrimmed && Audio.Visibility == Visibility.Visible &&
            AutomationProperties.GetName(Audio) == MediaTitle.Text && SplitControlsFit(),
            "Long localized text keeps action targets accessible");
        MediaTitle.Text = title;
        AutomationProperties.SetName(Audio, audioName);
        media.SetPaused(false);
        RenderFrame(Environment.TickCount64);
        Focus(FocusState.Programmatic);
        OpenMenu("Pointer selection", Audio);
        CloseMenu();
        Idle();
        Check(!Chrome.IsHitTestVisible, "Closing a pointer menu restores idle hiding");
        Reveal();
        Mute.Focus(FocusState.Keyboard);
        BeginVideoPress(false);
        await Task.Delay(80);
        RenderFrame(Environment.TickCount64 + 300);
        Check(media.Rate == 2, "A press leaving a focused button still boosts");
        CancelHold();
        RouteKey(VirtualKey.GamepadMenu);
        var settings = _resolution!;
        DesignGallery.CheckHovers(PanelCard, "Playback settings", Check);
        CheckSliderHover(PanelRows.Children.OfType<Slider>().Single(), "Player brightness");
        var sections = PanelRows.Children.OfType<TextBlock>().Select(item => item.Text).ToList();
        Check(sections[0] == strings[LabelKey.SettingsProfilePreferences] &&
            sections.IndexOf(strings[LabelKey.WindowsCurrentVideoOnly]) > 1 &&
            PanelRows.Children.OfType<ToggleSwitch>().All(item =>
                item.Header is TextBlock header && header.Text == AutomationProperties.GetName(item) &&
                !Equals(item.OnContent, header.Text) && !Equals(item.OffContent, header.Text)),
            "Profile brightness and session controls have separate scope and stable headings");
        Check(PanelRows.Children.OfType<ToggleSwitch>().Any(item =>
                AutomationProperties.GetName(item) == strings[LabelKey.WindowsHardwareDecoding]) &&
            PanelRows.Children.OfType<TextBlock>().Any(item =>
                item.Text == strings.Format(LabelKey.WindowsVideoOutput, "SDR")), "Video settings identify hardware and display output");
        settings.IsOn = true;
        RefreshResolution();
        string inactive = _resolutionStatus!.Text;
        media.SuperResolutionActive = true;
        RefreshResolution();
        bool active = _resolutionStatus.Text.Contains(strings[LabelKey.WindowsResolutionActive]) &&
            AutomationProperties.GetHelpText(settings) == _resolutionStatus.Text &&
            AutomationProperties.GetName(settings) == "RTX Super Resolution";
        media.SuperResolutionActive = false;
        RefreshResolution();
        Check(media.SuperResolutionRequested && active && _resolutionStatus.Text == inactive &&
            inactive.Contains(strings[LabelKey.ComposeActionOff]) && AutomationProperties.GetName(settings) == "RTX Super Resolution",
            "Live super-resolution status follows the renderer");
        IsFullscreen = true;
        RouteKey(VirtualKey.Escape);
        Check(!MenuOpen && IsFullscreen && ToolTipService.GetToolTip(ClosePlayer) as string == strings[LabelKey.ComposePlayerClose] &&
            (ToolTipService.GetToolTip(Fullscreen) as string)?.Contains("Esc") == true,
            "Escape closes the open panel before restoring fullscreen");
        RouteKey(VirtualKey.Escape);
        Check(!IsFullscreen && (ToolTipService.GetToolTip(Fullscreen) as string)?.Contains("Esc") == false,
            "The fullscreen restore hint follows the presenter");
        var position = media.Snapshot.Position;
        RouteKey(VirtualKey.P);
        var exitPip = strings[LabelKey.WindowsExitPip];
        for (int i = 0; i < 80 && AutomationProperties.GetName(PictureInPicture) != exitPip; i++)
            await Task.Delay(25);
        Check(_compact && (ToolTipService.GetToolTip(PictureInPicture) as string) == $"{exitPip} (P, Esc)",
            "Picture in picture advertises Escape on the restore action");
        Reveal();
        DesignGallery.CheckHovers(Chrome, "Picture in picture controls", Check);
        LockControls(this, new());
        DesignGallery.CheckHovers(UnlockPlayer, "Unlock player", Check);
        RouteKey(VirtualKey.Escape);
        Check(_compact && !_locked, "Escape unlocks the player before restoring the window");
        RouteKey(VirtualKey.Escape);
        for (int i = 0; i < 80 && AutomationProperties.GetName(PictureInPicture) == exitPip; i++)
            await Task.Delay(25);
        Check(!_compact && media.Snapshot.Position == position &&
            (ToolTipService.GetToolTip(PictureInPicture) as string)?.Contains("Esc") == false,
            "Leaving picture in picture preserves the position and clears the restore hint");
        await CheckPartyDismissalAsync(media, results);
        CheckPlaybackRecovery(media, results);
        // Recovery was collapsed and reopened twice in the same dispatcher turn.
        // Measure its controls only after WinUI has presented their final bounds.
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnFrame(object? sender, object args) => ready.TrySetResult();
        CompositionTarget.Rendering += OnFrame;
        try { await ready.Task.WaitAsync(TimeSpan.FromSeconds(5)); }
        finally { CompositionTarget.Rendering -= OnFrame; }
        DesignGallery.CheckHovers(Recovery, "Playback recovery", Check);
    }

    private void CheckPlaybackRecovery(MediaFixture media, List<string> results)
    {
        var retries = 0;
        RetryRequested += () => retries++;
        ReturnsToStreams = true;
        foreach (bool hidden in new[] { false, true })
        {
            Recovery.Visibility = Visibility.Collapsed;
            Chrome.Visibility = Visibility.Visible;
            MediaTitle.Visibility = Footer.Visibility = TopBar.Visibility = Visibility.Visible;
            Focus(FocusState.Programmatic);
            _overlay.Hover = false;
            Reveal();
            if (hidden) RefreshOverlays(media.Snapshot with { Position = media.Snapshot.Position + TimeSpan.FromSeconds(4) },
                Environment.TickCount64 + 4000);
            if (Chrome.IsHitTestVisible == hidden) throw new InvalidOperationException("Incorrect initial control visibility.");
            var before = media.Snapshot;
            media.Snapshot = before with { Error = "Fixture failure" };
            RenderFrame(Environment.TickCount64);
            Reveal();
            if (Recovery.Visibility != Visibility.Visible || Chrome.Visibility != Visibility.Collapsed ||
                Footer.Visibility != Visibility.Collapsed || RetryPlayback.Visibility != Visibility.Visible ||
                RecoverySources.Visibility != Visibility.Visible || RouteKey(VirtualKey.Right))
                throw new InvalidOperationException("A failed player exposed stale controls.");
            RetryFailedPlayback(RetryPlayback, new());
            media.Snapshot = before;
        }
        if (retries != 2) throw new InvalidOperationException("Recovery did not route retry.");
        results.Add("Playback failures with visible and hidden controls share recovery actions");
    }
}
