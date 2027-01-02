# Nuvio WinUI design system

Use the gallery to try the same XAML styles that ship in Nuvio. On Windows x64, follow the [build prerequisites](../README.md#build-on-windows-x64) and run this command from the repository root.

```powershell
./tools/Show-DesignSystem.ps1
```

Switch between Featured and Playback to try the split controls. Choose a profile theme, toggle pure black, edit the sample title or open the details dialog. Select a hex value to copy it. Play switches the example between playing and paused states. The reset button restores the defaults. The [gallery](../tests/PlayerControls.Native/DesignGallery.xaml) runs in an isolated host with no account, video source or saved preferences.

![Native Nuvio gallery showing the White profile, media actions, color roles, type scale and settings controls](reference/winui/design-system.png)

| Preview | Desktop | Compact |
| --- | --- | --- |
| Gallery | [Featured](reference/winui/design-system.png) · [Playback](reference/winui/design-system-playback.png) | [420 units](reference/winui/design-system-compact.png) |
| Sign-in | [Split view](reference/winui/welcome-sign-in.png) | [Single column](reference/winui/welcome-sign-in-compact.png) |
| Guest Home | [Inline actions](reference/winui/welcome-home.png) | [Stacked actions](reference/winui/welcome-home-compact.png) |
| Featured Home | [Warm](reference/winui/featured-eclipse.png) · [Cool](reference/winui/featured-lagoon.png) · [Continue Watching](reference/winui/featured-continue.png) | [Compact pager](reference/winui/featured-eclipse-compact.png) |
| Details | [Movie](reference/winui/split-movie.png) · [Series](reference/winui/split-series.png) | [Episodes](reference/winui/split-series-compact.png) |
| Navigation | [Top bar](reference/winui/navigation-top.png) · [Side rail](reference/winui/navigation-side.png) | [Icon tabs](reference/winui/library-filters-compact.png) |
| Settings | [Sidebar](reference/winui/settings-sections.png) | [Section picker](reference/winui/settings-sections-compact.png) |
| Profile settings | [Inline controls](reference/winui/settings-profile.png) | [Stacked controls](reference/winui/settings-profile-compact.png) |
| On this PC | [Icon strip](reference/winui/settings-pc.png) | [Wrapped choices](reference/winui/settings-pc-compact.png) |
| Library | [Filter labels](reference/winui/library-filters.png) | [Active filters and Clear](reference/winui/library-filters-compact.png) |
| Accessibility simulations | [Light player](reference/winui/player-contrast-light.png) · [Dark player](reference/winui/player-contrast-dark.png) | [Wide card at 200%](reference/winui/wide-200.png) |

## Split controls

Arrange commands in small groups with a single purpose. On Home, the brand anchors the leading edge, the destinations stay centered and utilities sit at the trailing edge. In the [player](player-controls.md), the timeline spans the video above three separate groups for volume, transport and tools. The play button stays centered as the side groups change width. Compare the native player in [English](reference/winui/split-player.png) and [Arabic](reference/winui/split-player-rtl.png). The test host leaves the video surface black so you can inspect the controls.

- Use one `SplitControlGroup` for each related set. It supplies a 1-unit rim, 5 units of inset and a shared `SplitGlass` acrylic backdrop. Leave space between groups so the artwork can show through.
- Home and Details adapt Liquid Glass with WinUI acrylic. Use `ArtworkControlGroup` for the floating navigation, utilities, featured actions, Details actions and pager. The directional highlight follows the perimeter. Leave the wordmark on the shaded artwork. The selected destination and Play carry the sampled accent.
- Attach [GlassLight](../src/Nuvio.Desktop/Design/GlassLight.cs) once per floating group on Home, Details and the player. The reflection follows the mouse or pen and pulses on touch. It stays inside the rounded surface and turns off with reduced motion, contrast themes or disabled Windows transparency effects.
- Keep a solid surface under long lists, text menus, dialogs and the Settings section rail. In Streams, only the provider and refresh commands share glass. Use solid fills for repeated row commands in Downloads and Cloud.
- Give each icon a 40 × 40 target with `SplitIconButton`. Use `RoundIconButton` for an isolated icon that needs its own fill. Put a localized name and tooltip on each icon button.
- Use `SplitTabButton` and `SplitSelectedTabButton` for alternatives. `ChoiceButton.SetFilterPill` sets both the style and the accessible selection state for text filters. Navigation animates a single selection background between destinations.
- On Home, give Play or Resume the featured artwork accent and its contrasting ink. Use the profile accent on other pages. For the filled play icon, use the `PlaySymbol` template on an 18 × 18 `ContentControl`. Keep Save, Details and other secondary actions in a separate group. Preserve the selected tab and primary action when labels collapse or tools move into an overflow menu.
- In [Profile settings](../src/Nuvio.Desktop/Settings/SettingsDialog.xaml), place account actions beside the profile name and pair Import and Export in one pill. On narrow screens, move each group below its label and keep the two file actions side by side. Give Restore defaults a separate full-width row that opens the settings review.
- In **On this PC**, preview the selected icon in both the banner and the taskbar. Keep the checkmark visible and center the last row when the icon strip wraps. **Save** applies the window icon. [Update shortcuts](reference/winui/settings-shortcuts.png) asks for confirmation before changing matching Desktop and Start menu shortcuts. Keep the Settings draft open and return focus to the shortcut button.
- Expand [Windows](reference/winui/settings-windows.png) and [Updates](reference/winui/settings-updates.png) within On this PC. Keep one group open at a time. Search reveals the matching control and Enter focuses it. Use the main Save and Cancel buttons for icon, tray, motion, Discord and update preferences. A manual update check uses the selected channel without committing it. Installation requires a separate click on Install after verification.
- Keep Save then Cancel at the trailing edge of the [shared footer](../src/Nuvio.Desktop/Settings/SettingsDialog.SplitControls.cs) across all six Settings sections. Mirror the order in right-to-left languages. Show the unsaved indicator while either draft differs from its saved state. Confirmation uses the native three-command footer.
- Let pages, forms and long lists scroll independently of command groups. Use `PanelCorner` for reading surfaces and `MediaCorner` for artwork.

This example groups the Calendar actions. The surrounding grid keeps its page heading independent of the width of either button.

```xml
<Border Grid.Column="1" Style="{StaticResource SplitControlGroup}">
    <StackPanel Orientation="Horizontal">
        <Button Style="{StaticResource SplitTabButton}" Content="{loc:Label Key=CwAirsTodayShort}" Click="Today"/>
        <Button Style="{StaticResource SplitIconButton}" Click="RefreshSchedule"
                AutomationProperties.Name="{loc:Label Key=ActionRefresh}"
                ToolTipService.ToolTip="{loc:Label Key=ActionRefresh}">
            <FontIcon Glyph="&#xE72C;" FontSize="16"/>
        </Button>
    </StackPanel>
</Border>
```

## Find a resource

[App.xaml](../src/Nuvio.Desktop/App.xaml) loads WinUI resources first, then the Nuvio dictionaries in dependency order. Use explicit styles so a specialized control can keep its native behavior.

| File | Responsibility |
| --- | --- |
| [Theme.xaml](../src/Nuvio.Desktop/Theme.xaml) | Default brushes, font files, sizing, spacing, padding and corners |
| [Typography.xaml](../src/Nuvio.Desktop/Design/Typography.xaml) | Text hierarchy, line limits, heading levels and validation messages |
| [Controls.xaml](../src/Nuvio.Desktop/Design/Controls.xaml) | Shared Cinematic button template, actions, icons, editors and list items |
| [CompactMenus.xaml](../src/Nuvio.Desktop/Design/CompactMenus.xaml) | Command menus, checked choices, separators and nested menus |
| [SelectionControls.xaml](../src/Nuvio.Desktop/Design/SelectionControls.xaml) | Checkbox, switch, drag thumb and state transitions |
| [SearchField.xaml](../src/Nuvio.Desktop/Design/SearchField.xaml) | Editor, icon and focus halo scoped to title bar and subtitle searches |
| [Surfaces.xaml](../src/Nuvio.Desktop/Design/Surfaces.xaml) | Pages, dialogs, cards, settings rows, separators and empty states |
| [Media.xaml](../src/Nuvio.Desktop/Design/Media.xaml) | Welcome scenes, featured titles, synopsis, metadata, cover art, progress and playback controls |
| [AuthFields.xaml](../src/Nuvio.Desktop/Accounts/AuthFields.xaml) | Account actions, sign-in and server address editors with native editing and placeholder parts |
| [DesignMetrics.cs](../src/Nuvio.Desktop/Design/DesignMetrics.cs) | Access to the shared styles and sizes from C# and the responsive media gutter |

## Compose a view

Use `NuvioPage` on an opaque secondary page. Place a [PageHeader](../src/Nuvio.Desktop/PageHeader.cs) beside its commands. Keep translated strings, automation identifiers, event handlers and responsive arrangements in the view. A typical settings row pairs its visible label with the switch so assistive technology can announce the control.

```xml
<Border Style="{StaticResource SettingsCard}">
    <Grid Style="{StaticResource SettingsRow}" ColumnDefinitions="*,Auto">
        <TextBlock x:Name="BlackLabel" Style="{StaticResource FieldLabel}"
                   Text="{loc:Label Key=SettingsAppearanceAmoledBlack}" VerticalAlignment="Center"/>
        <ToggleSwitch Grid.Column="1" Style="{StaticResource SettingsSwitch}"
                      AutomationProperties.LabeledBy="{Binding ElementName=BlackLabel}"/>
    </Grid>
</Border>
```

In code, use `DesignMetrics.Style("DialogTextBox")` for a generated field and `DesignMetrics.Size("SpaceM")` for its group spacing. For a variation that only one view needs, use a local `BasedOn` style. Promote a repeated pattern to the dictionary that owns the base style.

### Welcome and navigation

- At 900 units and wider, [sign-in](../src/Nuvio.Desktop/Accounts/SignInView.xaml) pairs a `WelcomeScene` illustration with a form up to 384 units wide. Below that breakpoint the wordmark moves beside the server picker. Keep all account actions inside the scrollable form so a short window or a translated message can add height.
- For email, password and server address fields, use `FormFeedback.TrackFieldFocus` to highlight the rounded `AuthField` outline. Keep the border thickness and editor padding fixed so the placeholder, text and caret stay in place.
- On [Guest Home](../src/Nuvio.Desktop/Home/HomeView.xaml), place the actions beside one another when the area beyond the sidebar is at least 820 units wide. For a narrower area, stack the actions and move the horizon up. Use `WelcomeShade` for text at the leading edge, `WelcomeCaptionShade` for a caption along the bottom and `WelcomeCompactShade` when there is less room for artwork. The template uses its bottom padding to reserve space under the image and paints `BackdropScrim` last for contrast themes.
- [Navigation](../src/Nuvio.Desktop/Home/HomeView.Navigation.cs) measures all three translated destinations at the current Windows text scale. On Home at 800 units or wider, the utility group can host Search, Settings and Profile alongside the window and available party controls. Search opens Discover and focuses the caption editor. A release notice, large text or a narrower window moves controls back into the caption. The three tabs switch to icons together when labels no longer fit.
- The [shell](../src/Nuvio.Desktop/Integration/MainWindow.TitleBar.cs) keeps one editor across browsing destinations. Only controls inside the native caption need passthrough rectangles. Ctrl+F focuses search, and the shortcut hint yields to the caret and native Clear button. A modal uses its own editor so the browsing query survives a Settings search.
- The side rail requires 768 units of width and 240 units of height after reserving the caption and the full search editor. Measure that space even if the current Home header displays a search shortcut. Settings and fullscreen sit below the three destinations. Profile offers Settings only on pages or window sizes without a visible gear.
- Both layouts mark the current destination with a filled icon and a solid selected pill. Hover and press brighten the fill. Keep the system focus ring for keyboard navigation and use `ChoiceButton.SetSelection` to expose selection to assistive technology. Fullscreen uses a pair of arrows that point outward to expand and inward to restore.
- Give each filter a marker and an accessible label with its current value. The compact Library toolbar summarizes the active filters and sort order with a clear action that keeps the media type. [Settings](../src/Nuvio.Desktop/Settings/SettingsDialog.xaml) reuses one localized icon and label template for the sidebar and compact picker.

<details>
<summary>Welcome artwork generation prompt</summary>

Generated [Dusk.png](../src/Nuvio.Desktop/Assets/Dusk.png) with the built-in imagegen tool. The original image is 1536 × 1024. WinUI crops it with `UniformToFill` and applies the shading at runtime.

> An original premium cinematic landscape illustration for a desktop cinema app welcome background, landscape 3:2, full bleed. Dusk in a vast tranquil alpine valley with a glassy winding lake, deep layers of jagged mountains and dark silhouetted pine forests. A distinct oversized pale apricot disk of the setting sun nestled behind the distant mountains at 68 percent from the left and 55 percent from the top, its long, delicate luminous reflection ripples on the water below. A few tiny birds in flight cut across the bright sky. A sweep of lightly textured violet and rose clouds glows above the horizon. Upper third dissolves to rich midnight blue with delicate scattered pinprick stars. Subtle cyan blue rim light on closer ridges. Dark near-black framing ridge at the left, with pines, passes down to the bottom edge. Keep the left third and lower left very dark and quiet, to leave room for typography that will be laid over it in the app. Gorgeous atmospheric perspective and refined, clean, layered shapes of a sophisticated hand-painted animated film background, fine painterly textures and subtle soft edges, dramatic scale, understated, evocative. Deep navy shadows, cool indigo, periwinkle, sharply focused coral and honey light. No text of any kind, no logo, no mockup, no typography, no border, no people, no buildings, no artificial lights.

</details>

### Library and Continue Watching

Use an outlined bookmark with a plus for **Add to library** and a filled bookmark for a saved title. Use an outlined eye for unwatched titles and episodes and a filled eye for watched ones. The tooltip and accessible name describe the available action. Announce the saved state separately.

On Continue Watching cards, hover zooms the artwork inside a stationary frame. Keep labels and progress in place. Wide cards show the time left below the progress bar, or **Resume** when the duration is unknown. At larger text sizes, measure the title, two episode lines and remaining time once per width range and text scale. Reserve that height before the episode metadata arrives. Render the existing progress immediately and animate only a new checkpoint for the same video. With reduced motion, use a static hover tint and update progress immediately.

### Dropdowns

Use a compact list for pickers and commands. Apply `DialogChoice` to a native ComboBox. Its item container reserves room for a trailing check and a leading selection bar, so custom content such as theme swatches, avatars and typefaces stays aligned. [ChoicePopup](../src/Nuvio.Desktop/Design/ChoicePopup.cs) rounds the popup after WinUI positions it.

For commands, set `MenuFlyoutPresenterStyle` to `CompactMenu`. Apply `CompactMenuItem` to each command, `CompactMenuChoice` to checked options, `CompactSubMenu` to submenu triggers and `CompactMenuSeparator` between groups. Keep the same styles when creating items in code.

Use Poster preview for [Library sorting](reference/winui/library-sort-menu.png), [watch status and genres](reference/winui/library-filter-menu.png) and the compact media type menu. Each option shows up to three covers from its results. Hovering or moving keyboard focus previews that choice over the current shelf. Dismissing the menu restores the original scroll position. Only choosing a row applies its change. Library commands such as Downloads and Calendar use Compact list.

### Artwork gradients

[ArtworkGlow](../src/Nuvio.Desktop/Artwork/ArtworkGlow.cs) adds soft radial gradients behind the text and controls. Sign-in and Guest Home use fixed indigo, rose and blue tones picked for the bundled Dusk illustration. On a wide sign-in screen, `SignInEdge` blends the landscape into the form background.

Featured Home samples the displayed banner, fallback poster or local thumbnail once it is visible. [ArtworkPalette](../src/Nuvio.Windows/Artwork/ArtworkPalette.cs) groups similar hues and selects a dominant color and a second tint. Compare the gold and plum in [The Last Eclipse](reference/winui/featured-eclipse.png) with the teal and blue in [A Blue Horizon](reference/winui/featured-lagoon.png). The selected navigation tab, Play or Resume, the saved bookmark button and the active pager use the sampled color. Their foreground uses the matching `CinematicInk`. Missing, neutral or scrolled-off artwork restores the profile accent. Settings and the player keep their own colors.

The compositor moves each gradient up to 38 units horizontally and 22 vertically over a 16–22 second loop. Gradients crossfade over 400 ms. The sampled control accent changes over 220 ms. Stop the drift when Home is covered or the feature scrolls out of view. Reduced motion keeps the colors still and switches palettes immediately. A Windows contrast theme hides the gradients.

### Color and contrast

| Role | Use |
| --- | --- |
| `Surface`, `ElevatedSurface`, `PosterSurface` | Page canvas, raised panel and artwork placeholder |
| `FieldSurface`, `FineBorder`, `DividerBrush` | Translucent control fill, control outline and quieter row divider |
| `PrimaryText`, `SecondaryText`, `MutedText` | Main label, supporting text and lower-emphasis information |
| `Accent` with `AccentForeground` | Primary action and its label or glyph |
| `SplitGlass` | Denser acrylic for video and other grouped controls. Both glass brushes fall back to the opaque elevated profile color or the system window color in contrast mode. |
| `ArtworkGlass`, `ArtworkRim` | Lighter acrylic and a directional edge over shaded artwork. The edge becomes a solid system foreground in contrast mode. |
| `PlayerTrack`, `PlayerControlsSurface` | Contrast themes pair foreground rails with a window-colored footer and title backing. The played segment is 6 units thick and the remaining track is 2. |
| `CinematicAccent` with `CinematicInk` | Artwork-aware highlight and its contrasting label or glyph |
| `CinematicSurface`, `CinematicStroke` | Translucent backing and rim for search, navigation and controls over artwork |
| `CinematicTint`, `CinematicEdge` | Secondary tint, portrait edges and search focus halo |
| `Selection` with `SelectionForeground` | Selected day, tab or badge |
| `SelectionTint` | Subtle background using the profile accent at 12% opacity. Pair it with a marker, rail or check. |
| `ErrorText` | A readable explanation of the failure. `ErrorMessage` also requests a polite announcement. |
| `ArtworkCaption`, `BackdropScrim` | Backing for a small caption and an opaque contrast-mode backing for copy over a backdrop |
| `PlayerInk`, `PlayerButtonSurface`, `PlayerControlsSurface`, `PlayerTrack` | Transport symbols, buttons, controls and progress track over video |
| `PlayerSelection` with `PlayerSelectionInk` | Selected player menu item |

[ProfileAppearance](../src/Nuvio.Desktop/Settings/ProfileAppearance.cs) captures the XAML defaults before the first change. It applies one of twelve palettes, chooses the more legible black or white foreground and updates each shared brush in place. Pure black changes the page canvas. When Windows contrast is active, system window and highlight colors take priority. Register new semantic brushes in `ContrastRoles` so they participate in both the switch and restoration.

Use `{StaticResource ...}` to retain the live brush. Copying its current color into a new brush would leave an existing control behind on a theme change. Native accent buttons, checkboxes and switches use the profile brushes in the Dark dictionary. Keep WinUI's contrast and disabled states available. Keep brand colors confined to logos and artwork. Check labels against rendered imagery as well as solid surfaces.

### Type and geometry

All sizes are WinUI effective pixels. Windows handles monitor DPI. Use the bundled JetBrains Sans faces through `BodyFace`, `StrongFace` and `DisplayFace`. The fractional media sizes already include the desktop type factor.

| Text style | Size | Behavior |
| --- | ---: | --- |
| `MediaHeading`, `CatalogHeading` | 51.84, 34 | Level 1. Featured titles wrap to three lines. Catalog titles default to one. |
| `WelcomeHeading`, `WelcomeBody` | 44, 17.28 | Wrapping welcome title and explanatory copy. Use the 34-unit catalog size for the compact Guest heading. |
| `DialogHeading`, `PageHeading` | 28, 24 | Level 1. PageHeader drops to 21 below 390 available units and keeps the full title as a tooltip. |
| `SectionHeading`, `GroupHeading` | 20, 16 | Level 2 with wrapping |
| `ItemTitle`, `MediaTitle` | 17, 15 | A two-line row title or one-line poster label |
| `MediaSynopsis`, `MediaMetadata` | 17.28, 15.12 | Four lines of description or concise metadata |
| `FieldLabel`, `SupportingText` | 15 | Semibold label or regular secondary explanation |
| `BodyText`, `SecondaryBody`, `CaptionText` | 14, 14, 13 | Wrapping copy with progressively less emphasis |

- Use `SpaceXS`, `SpaceS`, `SpaceM`, `SpaceL`, `SpaceXL` and `SpaceXXL` for 4, 8, 12, 16, 20 and 24 units. `PagePadding` is 20 horizontally and 12 vertically. `CardPadding` is 16 and 12.
- Media page gutters start at 16 and increase to 24, 28 and 32 when width reaches 768, 1024 and 1440. Use `DesignMetrics.PageGutter(width)`. The shell owns caption insets.
- Use half the target height for pills. Pair `SplitPillCorner` (20) with 40-unit tabs, `HeroCorner` (24) with 48-unit actions and `SplitGroupCorner` (26) with 52-unit groups. Oversized WinUI radii can turn a wide control into an ellipse. Use `UtilityCorner` (10) for fields, `UtilityOverlayCorner` (12) for small overlays, `MediaCorner` (16) for artwork and `PanelCorner` (20) for menus, dialogs and cards.
- Follow [DesktopMotion](../src/Nuvio.Desktop/DesktopMotion.cs) for transitions. Fast, normal and slow are 150, 220 and 400 ms. Lay out the final state first. Use `Reveal` for incoming groups. For custom animations, check `EffectsEnabled` and use `WatchEffects` to settle the view if motion is disabled or the view unloads. See the [motion checks](motion.md).

### Actions and states

Build local button styles on `CinematicButton` or `SubtleAction`. The hit target and focus outline stay fixed while the face compresses on press. The hover layer uses the button's own foreground, preserving the distinction between primary and secondary actions. With reduced motion, [MotionStateManager](../src/Nuvio.Desktop/Design/MotionStateManager.cs) applies states immediately and uses a static press tint.

`DialogCheck` wraps long labels and supports checked, unchecked, indeterminate and disabled states. `SettingsSwitch` displays a 48 × 28 track within a 40-unit target. Use `CinematicSwitch` when a native header and localized on/off text belong inside the control.

Use [DialogPresentation.Prompt](../src/Nuvio.Desktop/DialogPresentation.cs) for short messages and forms. [ProfileDialogLayout](../src/Nuvio.Desktop/Home/ProfileDialogLayout.cs) caps single-column editors at 520 effective pixels of content, with 440 for Collections and server setup and 380 for watch parties. Let the content determine the height. Keep actions visible as longer forms scroll. The two-column Settings editor has its own size and shrinks for pending changes.

| Pattern | When to use it |
| --- | --- |
| `ArtworkHeroButton`, `HeroButton`, `HeroSecondaryButton` | Home playback, standard primary and secondary actions, each 48 high. Give Play or Resume priority when available. |
| `PrimaryButton`, `NuvioButton` | Full-width 56-unit commands |
| `AuthPrimaryAction`, `AuthAction` | Account actions with a 48-unit minimum height, pill corners and wrapping labels |
| `SectionIcon` | A decorative 16-unit glyph next to a label. Set the accessible name on the parent control. |
| `SystemSettingsDialog` | A native dialog with matched 40-unit `DialogPrimaryAction` and `DialogAction` footers |
| `WrappedDialogAction`, `WrappedDialogPrimaryAction`, `DialogCommand` | Translated string actions that can grow beyond a 40 or 56 minimum |
| `DialogTextBox`, `DialogPasswordBox`, `DialogChoice`, `DialogCheck` | Standard fields with native editing, focus and disabled states |
| `IconButton`, `RoundIconButton`, `LineIcon` | A 40-unit hit target with a transparent or filled background. Supply a localized name and tooltip. Use a 24-unit canvas and a 1.5-unit rounded stroke for line paths. |
| `MediaTile`, `MediaRow`, `MediaPlaceholder` | Artwork grids and list rows. Show `ArtworkProgress` over imagery and `MediaProgress` on an ordinary surface. |
| `EmptyPanel`, `EmptyIcon`, `EmptyHeading`, `EmptyDescription` | Centered empty state with a concise explanation and a next action when available |
| `PlayerButton`, `PlayerPrimaryButton` | 40-unit secondary targets and a 52-unit primary play button. Keep video time and directional playback controls in their established order. |

## Verify a change

Run `./tools/Show-DesignSystem.ps1 -Check -Screens` to check the gallery and render the reference views. Both switches can be used independently. The results are written to `artifacts/native-player-checks-design/bin/Nuvio.Desktop/release_win-x64/`.

- `-Check` captures Featured at up to 1120 and at 420 units wide, plus Playback at desktop width. The palette controls move under the title and the swatches reflow into four or two columns as the window narrows.
- `-Screens` uses an isolated guest and the [offline catalog](../tests/VisualFixtures/films.json). It captures sign-in, Guest Home, Settings, populated Home, a filtered Library and movie and series Details at 1200 × 780 and 420 × 700 in `design-screens/`. Compare `home-1200.png` and `home-lagoon-1200.png` to check the change in color. The host checks the gradient states and verifies that the welcome controls fit at the reference text size. The images show the WinUI content without the window frame or title bar. Review them at the current display scale before updating references.

The additional `navigation-top-1200.png` and `navigation-side-1200.png` captures include the production search and profile controls with space reserved for the window caption. Compare them on the same artwork to check alignment and accent colors.

The `settings-themes-1200.png` capture shows the profile theme picker. The `library-sort-menu-1200.png` and `library-filter-menu-1200.png` captures show the open native menus. The checks verify the selected rows and decoded poster stacks.

Run `dotnet test tests/Nuvio.Tests -c Release` for the regression suite. Use the [native interaction checks](design-checks.md#native-checks) and [dialog matrix](design-checks.md#repeat-the-dialog-checks) for navigation, long labels and right-to-left layouts. Check keyboard focus, Narrator, actual Windows contrast switching, text scaling and mixed-DPI displays on the target machine.
