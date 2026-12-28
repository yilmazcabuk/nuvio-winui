# Nuvio WinUI Windows design audit

**Implementation update** · All 23 findings have corresponding changes. See the [verification record](windows-design-verification.md) for the checks and remaining hardware and accessibility coverage. The observations below describe the original builds.

**Scope** · Windows x64 Release at [9f66607](https://github.com/yilmazcabuk/nuvio-winui/tree/9f66607379ab476c832ddb417f7962bdbea7c07e), with a Library follow-up at `c3d00b7` · [Microsoft Windows app design guidance][design] · English UI

**Fix the title bar first.** Restoring the window put the profile avatar over **Close**. Narrowing it hid an active search. People may try to open Profile and hit Close, or see filtered results with no query to edit. Next, make saving, discarding and removing data predictable, and keep failures visible where they happen.

| Priority | Work | Reason |
| --- | --- | --- |
| P1 · 01–05 | Caption, narrow search, Settings dismissal, plugin removal, save failures | Risk of hitting Close, losing access to a task, or changing or losing data unexpectedly |
| P2 · 06–19 | Navigation, keyboard access, feedback, readable content, input and playback | Common tasks take extra effort or give misleading feedback |
| P3 · 20–23 | Settings organization, visual hierarchy, geometry, background power | Improvements to discoverability, consistency and resource use |

Priorities reflect the likely impact in Nuvio. Microsoft’s guidance informs the recommendations. **Observed** means the behavior was seen in the running client. **Source** means the implementation was traced without exercising that scenario. **Risk** indicates a condition to reproduce before treating it as a confirmed failure. Source line links point to 9f66607 so subsequent edits do not shift the evidence.

## Evidence and limits

- Built both revisions in Release with zero warnings and errors. Used fresh `NUVIO_TEST_PROFILE` values with `--catalog tests/VisualFixtures` and `--play tests/Nuvio.Tests/Fixtures/resume.mp4`. Used the window’s visible state, Windows UI Automation and the source. Sizes below are approximate capture dimensions. Use effective pixels (epx) for layout decisions.
- Inspected Home, Discover, a filtered search, Library, Details, Calendar, profile commands, Settings, local playback, Video settings and picture-in-picture (PiP). Used the native Size command for narrow layouts. Checked keyboard actions, focus return and automation names. I did not verify spoken output with a screen reader.
- The source review also covered sign-in, profiles, plugin management, downloads, sync, tracking, watch parties and Windows integration. No live account, remote stream, party, deletion or failure injection was used. System contrast themes, large text, other display scales, touch hardware and right-to-left (RTL) rendering still need device checks.
- **Library follow-up at `c3d00b7`.** Retested the new [toolbar](../src/Nuvio.Desktop/Home/LibraryToolbar.xaml) and [layout](../src/Nuvio.Desktop/Home/HomeView.Library.cs). Sort and Filters now sit alongside the results. At about 540 × 814, Library fit three columns and switched to List view with an updated accessible name. Discover still showed only two columns with a wide empty strip. The caption overlap also reproduced on this build.

### Preserve these behaviors

On initial launch, the wide window has a well-positioned 48 epx title bar, contextual search, native caption commands and a named profile menu. The [title bar guidance][caption] supports this layout. Ctrl+F reached Settings search and the first Escape cleared its text. Back from Calendar returned focus to its Library command. Back from Details restored the poster. The player exposed a named seek slider with elapsed and total time. Shift+Tab stayed inside Video settings, and returning Home offered the correct local resume time. Keep the [system animation check](../src/Nuvio.Desktop/DesktopMotion.cs) and existing [native interaction checks](design-checks.md) when changing the presentation.

## P1 · Prevent lost access and unintended changes

### 01 · Keep the profile button clear of Close after restore

**Observed.** In the 1268 × 814 catalog window the avatar started near x=1098, just before Minimize. After minimizing and restoring, its center moved to about x=1249, over the Close glyph near x=1242. The same overlap was visible on Discover in the previously running client. The overlap persisted beyond the first frame. I reproduced it again on the redesigned Library in `c3d00b7`. Resizing restored the normal separation. I did not click the overlapping controls to determine which one wins.

**Fix.** Recalculate the caption after restore and activation when the platform insets are valid. Activation currently adjusts opacity. Window changes only trigger layout on presenter changes, alongside XAML root changes. Guard against transient invalid geometry, then update the visual positions and native pointer regions from the same measurement. Avoid assuming a fixed caption width. See [title bar design][caption] and [custom caption layout][custom].

**Verify.** Minimize and restore repeatedly on Home and Discover. Include maximize, Snap, monitor changes, RTL and return from PiP. Assert that the avatar and its pointer region never intersect any caption button. Confirm the profile opens, Close remains independent, and empty space still drags the window.

[MainWindow.TitleBar.cs 31–56](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Integration/MainWindow.TitleBar.cs#L31-L56) · [MainWindow.TitleBar.cs 80–134](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Integration/MainWindow.TitleBar.cs#L80-L134) · [MainWindow.xaml 26–37](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/MainWindow.xaml#L26-L37)

### 02 · Keep an active search editable at every supported width

**Observed.** At about 386 × 814 the Discover hint was cut off mid-word. I typed `ice`, then narrowed the window to about 296 × 814. *Ice Wanderers* stayed filtered, but the query, clear button and automation field vanished. Ctrl+F did nothing. Settings search also disappeared at that width.

**Fix.** The field collapses below 48 epx of available space. Switch earlier to a named search button that opens an in-page field or a full-width search row. Keep the current query and Clear accessible, including inside Settings. Route Ctrl+F through a host that remains available. Use a shorter localized hint at intermediate sizes. Measure the field and native hit region together instead of duplicating a 32 epx height. The latter is a [large-text risk][scale]. See [responsive layouts][breakpoints].

**Verify.** Run wide → 386 → 296 → wide with a nonempty query. Edit it, clear it and recover all results without leaving the page. Check Back, profile, window dragging, 225% text and a long translation. Keep a usable drag area.

[TitleBarLayout.cs 29–37](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Integration/TitleBarLayout.cs#L29-L37) · [MainWindow.TitleBar.cs 99–124](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Integration/MainWindow.TitleBar.cs#L99-L124) · [TitleBarSearchBox.xaml 7–13](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Integration/TitleBarSearchBox.xaml#L7-L13) · [TitleBarSearchBox.xaml.cs 63–70](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Integration/TitleBarSearchBox.xaml.cs#L63-L70)

### 03 · Make Escape, Cancel and saving consistent

**Observed.** In Settings I turned off **Rotate featured titles**, pressed Escape and reopened the dialog. The switch stayed off and the interval stayed disabled. I restored the test preference. The instructions say Done saves and clicking outside discards. A keyboard user has no equivalent visible discard action. **Source.** Canceling an import preview can abandon earlier edits, while canceling a reset can save the previous draft.

**Fix.** While keeping drafts, give Save a dedicated affirmative action and put Cancel in the safe close slot. Move Add-ons and Sign in into the body if needed. When search has text, Escape can clear it first. Otherwise Escape, system Back and outside dismissal should follow one cancellation rule. Restore the pending draft when canceling either bulk preview. Keep explicit Apply for imports and resets. [Dialog controls][dialogs] explain why the close slot also handles Escape. [Settings guidance][settings] favors immediate feedback for normal preferences.

**Verify.** Change an ordinary preference and exercise Save, Cancel, Escape, outside click, import cancellation and reset cancellation one by one. Check the stored value and pending sync after reopening. A failed save must retain the draft and offer a retry.

[SettingsDialog.xaml 7–8](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Settings/SettingsDialog.xaml#L7-L8) · [SettingsDialog.xaml.cs 418–426](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Settings/SettingsDialog.xaml.cs#L418-L426) · [SettingsDialog.xaml.cs 453–457](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Settings/SettingsDialog.xaml.cs#L453-L457) · [SettingsDialog.xaml.cs 512–529](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Settings/SettingsDialog.xaml.cs#L512-L529) · [DialogPresentation.cs 48–59](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/DialogPresentation.cs#L48-L59) · [DialogPresentation.cs 77–81](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/DialogPresentation.cs#L77-L81)

### 04 · Protect saved plugin configurations from one-click removal

**Source.** Remove repository sits beside Save settings. It immediately persists the list without the selected repository. Refresh preserves matched scripts’ settings only while the original repository exists. Reinstalling can therefore lose custom configuration.

**Fix.** Separate Remove visually. Ask for confirmation in the existing dialog, show the repository’s safe display name, affected script count and consequence for saved settings, and focus Cancel. Use **Remove repository** as the affirmative label. Avoid displaying private URLs or configuration values. Follow the existing add-on confirmation pattern and [Microsoft’s confirmation guidance][commands].

**Verify.** With two repositories and a configured script, cancel with Escape, cancel explicitly, then confirm in a disposable profile. Only the intended repository changes. Reopening after a failed write must retain the configuration.

[PluginDialog.xaml 30–32](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Plugins/PluginDialog.xaml#L30-L32) · [PluginDialog.xaml.cs 64–67](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Plugins/PluginDialog.xaml.cs#L64-L67) · [ProfilePlugins.cs 46–65](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Application/Plugins/ProfilePlugins.cs#L46-L65) · [ProfilePlugins.cs 113–121](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Application/Plugins/ProfilePlugins.cs#L113-L121) · [ProviderDialog.xaml.cs 113–139](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Home/ProviderDialog.xaml.cs#L113-L139)

### 05 · Report failed saves and sync on the visible surface

**Source.** A failed playback checkpoint sets a Home error while playback hides Home. Returning to Streams or Details can keep it hidden. Manual Sync now closes Settings and also reports failures through Home. The user can continue watching without knowing Resume may be stale.

**Fix.** Show a localized, nonblocking [InfoBar][info] on the visible player or shell for persistent failures. Keep it reachable when controls fade. Deduplicate repeated failures, remove only the matching warning after a successful write and retain unresolved failures across navigation. Give manual sync a visible in-progress state and Retry. Announce a new failure if the bar was already open.

**Verify.** Inject one failed position write, then a successful one. Repeat with a final write failure when returning to Details, and a failed manual sync from another page. Verify one meaningful announcement, no focus theft and correct recovery.

[PlaybackHost.cs 102–123](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Player/PlaybackHost.cs#L102-L123) · [ProfileBrowser.cs 491–501](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Home/ProfileBrowser.cs#L491-L501) · [ProfileBrowser.Navigation.cs 97–120](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Home/ProfileBrowser.Navigation.cs#L97-L120) · [HomeView.xaml 632–633](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Home/HomeView.xaml#L632-L633) · [SettingsDialog.xaml.cs 506–510](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Settings/SettingsDialog.xaml.cs#L506-L510) · [HomeViewModel.cs 268–308](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Home/HomeViewModel.cs#L268-L308)

## P2 · Make navigation and accessibility predictable

### 06 · Route Back consistently from the title bar and page

**Observed.** I opened Details, expanded More, opened Settings via Profile, then dismissed Settings. Alt+Left twice left me on Details with More still open. After I tabbed to a page action, Alt+Left returned to the selected poster. The page handles preview keys, while the title-bar controls are siblings of the page.

**Fix and check.** Handle Alt+Left and the Windows Back command once at the window level, using the current page’s navigation state. Give open menus, dialogs and text editing first refusal. Keep plain Backspace in text fields. Verify one transition per press from the avatar, search field, page action and poster, with focus restored to the originating item. Keep [Back behavior][back] consistent with [transient UI guidance][navigation].

[MainWindow.xaml 8–37](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/MainWindow.xaml#L8-L37) · [MainWindow.TitleBar.cs 21–29](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Integration/MainWindow.TitleBar.cs#L21-L29) · [DetailsView.xaml.cs 185–197](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Details/DetailsView.xaml.cs#L185-L197) · [TitleBarSearchBox.xaml.cs 47–61](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Integration/TitleBarSearchBox.xaml.cs#L47-L61)

### 07 · Expose the selected destination and keep the target still

**Observed + source.** Windows UI Automation listed Home, Discover and Library as ordinary named buttons. Active styling changes the foreground and selection background. At narrow widths the labels disappear. On wide Home, hover or keyboard focus expands all three buttons from the center, moving the outer icons as the pointer arrives.

**Fix and check.** Use a selection-aware navigation control or equivalent automation peers. Expose one current destination, support directional keys along the row or rail, keep accessible names and tooltips, and keep labels visible when they fit. Reserve the layout width before revealing labels. The revised Library already includes the current selection in its scope and view-mode names. Try moving directly to Library, clicking during expansion and navigating with Narrator. Check top and sidebar modes with animation disabled. See [roles and values][roles], [navigation][navigation] and [motion][motion].

[HomeView.xaml 546–584](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Home/HomeView.xaml#L546-L584) · [HomeView.Navigation.cs 39–51](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Home/HomeView.Navigation.cs#L39-L51) · [HomeView.Navigation.cs 70–118](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Home/HomeView.Navigation.cs#L70-L118)

### 08 · Make Calendar a single keyboard destination

**Observed.** The December grid exposed 31 day buttons. After choosing December 1, two Tabs reached the 3rd. Right Arrow stayed there, then Tab advanced to the 4th. The selected day is communicated by a border and the agenda heading. Each day’s accessible name appends the English word “episodes”.

**Fix and check.** Use a [CalendarView][calendar] or a single tab stop with roving focus, day/week arrows and Enter or Space to select. Distinguish focused, selected and today visually and through automation. Use localized dates and counts. Test month boundaries, leap day, RTL, empty days and refresh with the selected date retained. Tab should leave the grid for the next meaningful control. See [keyboard accessibility][keyboard].

[CalendarView.xaml.cs 164–175](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Calendar/CalendarView.xaml.cs#L164-L175) · [CalendarView.xaml.cs 212–221](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Calendar/CalendarView.xaml.cs#L212-L221) · [CalendarView.xaml.cs 245–251](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Calendar/CalendarView.xaml.cs#L245-L251) · [CalendarView.xaml.cs 271–281](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Calendar/CalendarView.xaml.cs#L271-L281)

### 09 · Let Discover fill the available width

**Observed.** At about 386 × 814, Discover showed a single left-aligned 176-wide poster per row and almost half the pane was blank. A card uses 176 epx plus a 10 epx right margin. Two such slots need 372 epx before the page gutters. At about 540 × 814 on `c3d00b7`, the last poster ended near x=379. The revised Library used that same width for three well-spaced columns.

**Fix and check.** Compute complete columns from the measured grid viewport, accounting for the scrollbar and gaps. At this width try two covers around 160–168 epx wide, keep their 2:3 ratio, and switch to a compact row if the title becomes unreadable. Reuse the Library measurement approach where appropriate. Preserve selection, virtualization and scroll anchor while crossing a column boundary. Test 320, 386, 540, 640, 960 and 1280 epx with long titles. See [window breakpoints][breakpoints].

[HomeView.xaml 59–71](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Home/HomeView.xaml#L59-L71) · [HomeView.xaml 458–465](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Home/HomeView.xaml#L458-L465) · [HomeView.Catalog.cs 17–23](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Home/HomeView.Catalog.cs#L17-L23)

### 10 · Give the Home carousel stable touch targets

**Source.** The small dots have 8 epx visuals inside 16 × 24 epx buttons. The active button grows to 40 × 24. Animating the button widths shifts neighboring hit areas. Microsoft’s [touch guidance][touch] recommends 40 × 40 epx targets for small controls.

**Fix and check.** Reserve a stable target for each dot and animate only the inner indicator. Switch to the existing Previous and Next controls when that row cannot fit. Keep rotation paused during interaction. Verify first, middle and last targets with touch, keyboard and reduced motion, including during an automatic transition.

[HomeView.xaml.cs 19–21](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Home/HomeView.xaml.cs#L19-L21) · [HomeView.xaml.cs 314–332](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Home/HomeView.xaml.cs#L314-L332) · [HomeView.Motion.cs 114–131](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Home/HomeView.Motion.cs#L114-L131)

### 11 · Improve small labels and contrast over artwork

**Source + calculated risk.** Continue Watching uses 10.8 epx for time badges, episode labels and episode titles. The title also uses 72% opacity. On Calendar, the small +N count sits above a black overlay with alpha 72/255. Over a white image patch that leaves approximately #B7B7B7 in an sRGB blend. Even white text would yield only about 2.0∶1. This estimate models a worst case. It does not describe a measured frame.

**Fix and check.** Start at 12 epx regular or 14 epx semibold for small functional text. Give counts an opaque, contrast-tested background or a local scrim strong enough for the brightest source. Validate at least 4.5∶1 for these small labels after compositing. Test white, dark and busy artwork, long episode titles and enlarged text. Existing [palette checks](design-checks.md) cover solid surfaces. See [Windows typography][type] and [accessible text][text].

[HomeView.xaml 88–99](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Home/HomeView.xaml#L88-L99) · [CalendarView.xaml.cs 190–202](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Calendar/CalendarView.xaml.cs#L190-L202)

### 12 · Make contrast themes work across custom surfaces

**Risk.** The app requests Dark, sets white and light-gray caption glyphs and mutates shared profile brushes. The custom palette has no dedicated high-contrast mapping. WinUI supplies automatic text adjustments, so the code alone does not establish which elements fail in a real contrast theme.

**Fix and check.** Preserve the dark cinema treatment. Give interactive surfaces semantic theme resources backed by system color pairs in contrast themes. Include focus outlines, selection, title-bar icons, field borders, error text, flyouts and seek progress. Prevent profile changes from overriding those pairs. Switch between light and dark contrast themes while the app is open and restore the profile palette afterwards. See [contrast themes][contrast] and [title-bar colors][caption].

[App.xaml 1–8](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/App.xaml#L1-L8) · [Theme.xaml 7–28](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Theme.xaml#L7-L28) · [ProfileAppearance.cs 11–31](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Settings/ProfileAppearance.cs#L11-L31) · [MainWindow.xaml.cs 35–44](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/MainWindow.xaml.cs#L35-L44)

### 13 · Validate credentials locally and announce errors

**Source + risk.** CanSubmit checks availability and mode. Without a configured server, an empty form can open server selection before checking required fields. Sign-in and PIN errors declare live settings, but these paths lack the explicit announcement used in Updates. Actual Narrator output needs verification.

**Fix and check.** Require an email and password for this sign-in route, show the existing 8–128 character registration rule near the field, and apply the same checks to Enter and the button. Associate errors with fields, focus the first invalid entry and announce new errors once after they appear. Leave server errors separate. Try blank input, invalid registration length, rejected PIN and repeated attempts with Narrator. See [forms][forms] and [live-region notifications][live].

[SignInViewModel.cs 24–32](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Accounts/SignInViewModel.cs#L24-L32) · [SignInView.xaml.cs 96–104](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Accounts/SignInView.xaml.cs#L96-L104) · [AccountService.cs 98–106](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Application/Accounts/AccountService.cs#L98-L106) · [SignInView.xaml 119–125](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Accounts/SignInView.xaml#L119-L125) · [ProfilePicker.xaml 130–138](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Profiles/ProfilePicker.xaml#L130-L138) · [UpdatesDialog.xaml.cs 64–70](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Integration/UpdatesDialog.xaml.cs#L64-L70)

### 14 · Localize decisions and recovery instructions first

**Source.** The permanent profile-deletion warning and checkbox, the tracking activity-sharing option, plugin controls, download deletion confirmation and Calendar empty states contain English literals. These strings affect decisions with consequences for the user.

A scan of 28 desktop XAML files flagged 76 literal attribute values across 19 files, including 16 in Tracking and 11 in Plugins. The scan counted text, content, header, title, placeholder, automation name, tooltip and dialog button attributes starting with a Latin letter and containing another letter. The count includes brand names and examples and excludes C# strings. Each entry still requires review.

**Fix and check.** Route user-facing copy through the existing label resources. Keep provider names and IDs intact. Format whole sentences with placeholders and plural-aware counts. Test Turkish, Arabic and an expanded pseudo-locale with long names and Latin IDs. Compare the visible text and accessible name for each destructive command. See [localization guidance][locale].

[ProfileEditor.xaml 63–67](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Profiles/ProfileEditor.xaml#L63-L67) · [TrackingPanel.xaml 100–110](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Tracking/TrackingPanel.xaml#L100-L110) · [PluginDialog.xaml 16–32](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Plugins/PluginDialog.xaml#L16-L32) · [DownloadsView.xaml.cs 287–292](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Downloads/DownloadsView.xaml.cs#L287-L292) · [CalendarView.xaml.cs 178–186](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Calendar/CalendarView.xaml.cs#L178-L186)

## P2 · Handle changing data and playback accurately

### 15 · Distinguish loading, empty and failed Home states

**Risk.** Home is attached before restore finishes. Its empty state depends on the absence of a featured item while the busy path disables the page. A slow cold load can therefore show empty-library instructions and unusable actions before the first catalog row arrives. Launch artwork can mask this on fast loads.

**Fix and check.** Track initial load separately. Keep cached shelves visible during refresh. Show a labeled progress ring for a blocking wait or a progress bar for background activity, and show the empty state only after a successful empty result. Delay the first response, return zero titles and simulate a failure. Each should show a distinct, actionable state. See [progress controls][progress].

[ProfileBrowser.cs 94–106](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Home/ProfileBrowser.cs#L94-L106) · [ProfileBrowser.cs 163–170](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Home/ProfileBrowser.cs#L163-L170) · [HomeViewModel.cs 158–169](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Home/HomeViewModel.cs#L158-L169) · [HomeViewModel.Catalog.cs 110–136](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Home/HomeViewModel.Catalog.cs#L110-L136) · [HomeView.xaml 435–447](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Home/HomeView.xaml#L435-L447)

### 16 · Preserve the host’s selected guest and chat reading position

**Source.** A membership change selects the first guest, even if the host was about to act on a different person. The confirmation correctly captures and names the current target once opened. It appears below disabled controls with a generic Yes button. Every incoming message scrolls the chat to the bottom.

**Fix and check.** Preserve selection by member ID. Clear it and disable Remove if that member leaves. Bring the confirmation into view, focus Cancel, name the action **Remove** or **End party**, and restore focus on cancel. Auto-scroll only while the reader is near the end. Otherwise offer a new-message indicator. Simulate a join, reorder, departure and chat arrival while the host is reading older messages. See [safe dialog actions][dialogs] and [focus guidance][keyboard].

[PartyPanel.xaml.cs 141–157](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Party/PartyPanel.xaml.cs#L141-L157) · [PartyPanel.xaml.cs 228–239](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Party/PartyPanel.xaml.cs#L228-L239) · [PartyPanel.xaml 80–84](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Party/PartyPanel.xaml#L80-L84)

### 17 · Align volume and seek feedback with available actions

**Observed.** On the paused local clip I set the player slider to 120% with the pointer. Down produced 115%, then Up remained at 115%. The slider allows 150%, while keyboard increments stop at 100%. The test player was returned to 100%.

**Fix and check.** Keep the normal shortcut ceiling if intentional. Expose boost as an explicit, labeled keyboard-accessible choice or let arrows on the focused slider traverse its advertised range. Verify 95 → 100, 120 → 115 → 120, mute restoration and the upper bound using silent media.

**Source risk.** The engine assesses seekability at open, but the UI has no equivalent capability flag. A zero-duration seek returns immediately. Other seeks can raise an automation “completed” event as soon as the engine queues the request. Expose the capability, disable unavailable jumps and report the confirmed position. Test a non-seekable source and one rejected seek. See [sliders][slider] and [keyboard alternatives][keyboard].

[PlayerView.xaml 380–384](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Player/PlayerView.xaml#L380-L384) · [PlayerView.Input.cs 207–211](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Player/PlayerView.Input.cs#L207-L211) · [PlayerView.Input.cs 293–298](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Player/PlayerView.Input.cs#L293-L298) · [PlayerView.xaml.cs 153–164](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Player/PlayerView.xaml.cs#L153-L164) · [PlayerView.xaml.cs 347–355](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Player/PlayerView.xaml.cs#L347-L355) · [FlyleafPlayer.cs 88–108](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Media/Player/FlyleafPlayer.cs#L88-L108) · [FlyleafPlayer.cs 184–201](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Media/Player/FlyleafPlayer.cs#L184-L201)

### 18 · Correct the scope of video settings and the Escape hint

**Observed + source.** The Video settings panel describes all controls as applying to the current video. Brightness is saved and restored per profile, as the [player documentation](player-controls.md) also explains. The switches use the setting title as both On and Off content. In PiP I pressed Escape and returned to the windowed player at the same paused position. The Close player tooltip associates Escape with the action that actually leaves playback.

**Fix and check.** Group persistent and current-video preferences, use stable switch headings and localized state labels, and show effective RTX activity separately from the preference. Put the Escape hint on the relevant restore action when appropriate. Keep the current order of dismissal, unlock, restore and player exit. Verify the labels with a second video, PiP, fullscreen and an open menu. See [switch labels][toggles] and [shortcut discoverability][keyboard].

[PlayerView.Menus.cs 145–164](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Player/PlayerView.Menus.cs#L145-L164) · [PlayerView.Menus.cs 190–218](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Player/PlayerView.Menus.cs#L190-L218) · [FlyleafPlayer.cs 226–232](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Media/Player/FlyleafPlayer.cs#L226-L232) · [FlyleafPlayer.Tracks.cs 101–106](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Media/Player/FlyleafPlayer.Tracks.cs#L101-L106) · [PlayerView.xaml 172–174](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Player/PlayerView.xaml#L172-L174) · [PlayerView.Input.cs 243–253](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Player/PlayerView.Input.cs#L243-L253) · [PlayerView.xaml.cs 329–335](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Player/PlayerView.xaml.cs#L329-L335)

### 19 · Prevent double-click fullscreen from also toggling playback

**Risk.** The first tap schedules playback after 220 ms. A recognized double-tap cancels that work, but it may arrive after the timer fires. Windows allows users to adjust the double-tap interval. The [WinUI event contract][double] explicitly permits the first tap to fire before DoubleTapped.

**Fix and check.** Resolve the single and double gesture together using system timing for the relevant input. Cancel a pending single action as soon as a qualifying second press arrives. Keep hold-to-speed timing separate. With a 500 ms double-click interval, test singles, 150 and 350 ms doubles, a long press and a canceled pointer. Each double should toggle fullscreen once and preserve play or pause state.

[PlayerView.Input.cs 45–70](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Player/PlayerView.Input.cs#L45-L70) · [PlayerView.Input.cs 78–91](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Player/PlayerView.Input.cs#L78-L91) · [PlayerView.xaml.cs 147–152](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Player/PlayerView.xaml.cs#L147-L152)

## P3 · Improve discoverability, visual hierarchy and Windows integration

### 20 · Give Settings one searchable entry point

**Observed.** Searching for `Windows` in Settings gave zero results, although the same profile menu has a Windows command with tray, motion and shortcut options. The zero-result view consisted of a count and blank space. The settings pane can reach 1,700 epx including a 280 epx sidebar.

**Fix and check.** Index Windows and update preferences, including synonyms such as tray and reduce motion. Offer clear search and a route to all settings on zero matches. Keep profile and device scope explicit. Longer term, use a full-window settings destination with a readable content column around 1,000–1,100 epx on large displays, preserving section jumps and Back. Verify deep links, keyboard focus and a return to the previous section after clearing search. See [app settings][settings].

[ProfileButton.xaml 24–36](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Home/ProfileButton.xaml#L24-L36) · [SettingsDialog.Search.cs 26–59](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Settings/SettingsDialog.Search.cs#L26-L59) · [SettingsDialog.xaml 84–97](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Settings/SettingsDialog.xaml#L84-L97) · [SettingsDialog.xaml.cs 176–202](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Settings/SettingsDialog.xaml.cs#L176-L202) · [WindowsDialog.xaml 15–46](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Integration/WindowsDialog.xaml#L15-L46)

### 21 · Give local playback one clear primary action

**Observed.** On returning from the local clip, **Resume at 00:05** and **View Details** were adjacent solid white pills of equal height and emphasis. The item was also repeated in Continue Watching and Library. This is a visual hierarchy recommendation.

**Fix and check.** Keep Play or Resume filled when immediately available. Use a quieter secondary treatment for View Details. Give Details primary emphasis when it is the only next step. Keep the timestamp and both keyboard targets. Compare a local file, an unplayed title and a title that needs an add-on in both default and colored palettes. See [accent use][color].

[HomeView.xaml 319–337](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Home/HomeView.xaml#L319-L337)

### 22 · Use a smaller set of shapes and text styles for utility controls

**Source + design recommendation.** The shared styles use 16 epx regular button corners, 21 epx dialog action corners, 24 epx cards and 28 epx system dialog corners. The Settings dialog uses 16. Text styles range from fractional 15.12 and 16.2 to 34.56 epx. These are intentional desktop design choices. Fractional type sizes alone are harmless.

**Fix and check.** Keep the artwork, display face and distinctive player controls. Pilot common control and overlay resources for Settings, forms and confirmations. Windows defaults are 4 epx for standard controls and 8 epx for transient surfaces. Use fewer named text roles and base utility spacing on the 4 epx grid. Compare Settings, Windows and update dialogs side by side with keyboard focus and long translations before adopting changes broadly. See [geometry][geometry], [typography][type] and [spacing][breakpoints].

[Theme.xaml 19–75](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Theme.xaml#L19-L75) · [SettingsDialog.xaml 7–13](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Settings/SettingsDialog.xaml#L7-L13)

### 23 · Release display wake when video is hidden

**Source risk.** Closing to the tray can hide the window. The playback update sends the playing state to a continuous system and display wake request without a visibility check. This path is disabled in the test sandbox. Actual monitor sleep was not measured.

**Fix and check.** Separate the need for background playback from the need to illuminate a visible video. Release the display request while hidden or minimized and reacquire it for visible playback, including PiP. Verify pause, tray hide and restore, minimize and restore, PiP and exit with a fake wake adapter first. Follow with a physical sleep test. See [media and display power guidance][media].

[MainWindow.xaml.cs 226–235](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/MainWindow.xaml.cs#L226-L235) · [MainWindow.Windows.cs 77–88](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Desktop/Integration/MainWindow.Windows.cs#L77-L88) · [PlaybackActivity.cs 43–60](https://github.com/yilmazcabuk/nuvio-winui/blob/9f66607379ab476c832ddb417f7962bdbea7c07e/src/Nuvio.Windows/Integration/PlaybackActivity.cs#L43-L60)

## Regression plan

| Pass | Minimum coverage | What to record |
| --- | --- | --- |
| Real window | 296, 386, 540, 640, 960 and 1280 epx. Restore, Snap, maximize, fullscreen and PiP. Repeat at 100%, 150% and 200% display scaling. | Measured caption rectangles, drag region, editable query, focused control and selected item. Caption arithmetic tests alone cannot catch a restore timing issue. |
| Accessibility | Mouse, keyboard, Narrator and touch. English, Turkish and Arabic. Default and 225% text, both contrast theme polarities and animations off. | Names, roles, current selection, focus order, clipped text, actual image contrast and announcements per failure. |
| State and recovery | Disposable preferences, plugin settings, delayed catalogs, failing storage, sync failure and roster changes. | Stored draft or committed value, data retained after cancel, visible error, recovery action and restored focus. |
| Player | Silent fixture, a non-seekable source, two different files and a slow double-click setting. | Actual playback state, confirmed seek value, volume, persisted settings and display wake transitions. |

Extend the existing [native navigation checks](../tests/PlayerControls.Native/HomeView.NavigationChecks.cs) and [Settings checks](../tests/PlayerControls.Native/SettingsDialog.Checks.cs) for deterministic cases. Keep a separate real-window pass for caption events, system input and assistive technology. This audit did not rerun the full regression suite.

[design]: https://learn.microsoft.com/en-us/windows/apps/design/
[caption]: https://learn.microsoft.com/en-us/windows/apps/design/basics/titlebar-design
[custom]: https://learn.microsoft.com/en-us/windows/apps/develop/title-bar
[scale]: https://learn.microsoft.com/en-us/windows/apps/develop/input/text-scaling
[breakpoints]: https://learn.microsoft.com/en-us/windows/apps/design/layout/screen-sizes-and-breakpoints-for-responsive-design
[dialogs]: https://learn.microsoft.com/en-us/windows/apps/develop/ui/controls/dialogs-and-flyouts/dialogs
[settings]: https://learn.microsoft.com/en-us/windows/apps/design/app-settings/guidelines-for-app-settings
[commands]: https://learn.microsoft.com/en-us/windows/apps/design/basics/commanding-basics#when-to-confirm-or-undo-actions
[info]: https://learn.microsoft.com/en-us/windows/apps/develop/ui/controls/infobar
[back]: https://learn.microsoft.com/en-us/windows/apps/develop/ui/navigation/navigation-history-and-backwards-navigation
[navigation]: https://learn.microsoft.com/en-us/windows/apps/design/basics/navigation-basics
[roles]: https://learn.microsoft.com/en-us/windows/apps/design/accessibility/basic-accessibility-information
[motion]: https://learn.microsoft.com/en-us/windows/apps/design/signature-experiences/motion
[calendar]: https://learn.microsoft.com/en-us/windows/apps/develop/ui/controls/calendar-view
[keyboard]: https://learn.microsoft.com/en-us/windows/apps/design/accessibility/keyboard-accessibility
[touch]: https://learn.microsoft.com/en-us/windows/apps/develop/input/touch-interactions
[type]: https://learn.microsoft.com/en-us/windows/apps/design/signature-experiences/typography
[text]: https://learn.microsoft.com/en-us/windows/apps/design/accessibility/accessible-text-requirements
[contrast]: https://learn.microsoft.com/en-us/windows/apps/design/accessibility/high-contrast-themes
[forms]: https://learn.microsoft.com/en-us/windows/apps/develop/ui/controls/forms
[live]: https://learn.microsoft.com/en-us/accessibility-tools-docs/items/uwpxaml/text_livesetting
[locale]: https://learn.microsoft.com/en-us/windows/apps/design/globalizing/prepare-your-app-for-localization
[progress]: https://learn.microsoft.com/en-us/windows/apps/develop/ui/controls/progress-controls
[slider]: https://learn.microsoft.com/en-us/windows/apps/develop/ui/controls/slider
[toggles]: https://learn.microsoft.com/en-us/windows/apps/develop/ui/controls/toggles
[double]: https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.uielement.doubletapped
[color]: https://learn.microsoft.com/en-us/windows/apps/design/signature-experiences/color
[geometry]: https://learn.microsoft.com/en-us/windows/apps/design/signature-experiences/geometry
[media]: https://learn.microsoft.com/en-us/windows/apps/develop/ui/controls/media-playback#keep-the-devices-screen-active
