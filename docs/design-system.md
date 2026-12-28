# Liquid Glass in Nuvio WinUI

Keep the film visible behind navigation and playback controls. Give reading, editing and settings a stable surface. The [original concept](concepts/liquid-glass/README.md) shows the visual targets. The screenshots below come from the WinUI controls with offline sample content.

Use the gallery to try the same XAML styles that ship in Nuvio. On Windows x64, follow the [build prerequisites](../README.md#build-on-windows-x64) and run this command from the repository root.

```powershell
./tools/Show-DesignSystem.ps1
```

Choose a profile theme, toggle pure black, edit the sample title or open the details dialog. Select a hex value to copy it. Play switches the example between playing and paused states. The reset button restores the defaults. The [gallery](../tests/PlayerControls.Native/DesignGallery.xaml) runs in an isolated host with no account, video source or saved preferences.

![Native Nuvio gallery showing the White profile, media actions, color roles, type scale and settings controls](reference/winui/design-system.png)

| Preview | Desktop | Compact |
| --- | --- | --- |
| Gallery | [1120 units](reference/winui/design-system.png) | [420 units](reference/winui/design-system-compact.png) |
| Sign-in | [Split view](reference/winui/welcome-sign-in.png) | [Single column](reference/winui/welcome-sign-in-compact.png) |
| Guest Home | [Inline actions](reference/winui/welcome-home.png) | [Stacked actions](reference/winui/welcome-home-compact.png) |
| Featured Home | [Warm](reference/winui/featured-eclipse.png) · [Cool](reference/winui/featured-lagoon.png) | [Compact pager](reference/winui/featured-eclipse-compact.png) |
| Settings | [Sidebar](reference/winui/settings-sections.png) | [Section picker](reference/winui/settings-sections-compact.png) |
| Library | [Filter labels](reference/winui/library-filters.png) | [Filter markers](reference/winui/library-filters-compact.png) |
| Player | [Full transport](reference/winui/player-glass.png) | [Compact controls](reference/winui/player-glass-compact.png) |

## Find a resource

[App.xaml](../src/Nuvio.Desktop/App.xaml) loads WinUI resources first, then the Nuvio dictionaries in dependency order. Use explicit styles so a specialized control can keep its native behavior.

| File | Responsibility |
| --- | --- |
| [Theme.xaml](../src/Nuvio.Desktop/Theme.xaml) | Default brushes, font families and fallbacks, sizing, spacing, padding and corners |
| [Glass.xaml](../src/Nuvio.Desktop/Design/Glass.xaml) | Acrylic materials, edge highlights, floating buttons, toolbars and shared flyout styles |
| [Typography.xaml](../src/Nuvio.Desktop/Design/Typography.xaml) | Text hierarchy, line limits, heading levels and validation messages |
| [Controls.xaml](../src/Nuvio.Desktop/Design/Controls.xaml) | Native interaction states, actions, icons, editors, checkboxes, switches and list items |
| [Surfaces.xaml](../src/Nuvio.Desktop/Design/Surfaces.xaml) | Pages, dialogs, cards, settings rows, separators and empty states |
| [Media.xaml](../src/Nuvio.Desktop/Design/Media.xaml) | Welcome scenes, featured titles, synopsis, metadata, cover art, progress and playback controls |
| [AuthFields.xaml](../src/Nuvio.Desktop/Accounts/AuthFields.xaml) | Account actions, sign-in and server address editors with native editing and placeholder parts |
| [DesignMetrics.cs](../src/Nuvio.Desktop/Design/DesignMetrics.cs) | Access to the shared styles and sizes from C# and the responsive media gutter |

## Choose a material

Use one [WinUI acrylic](https://learn.microsoft.com/en-us/windows/apps/design/style/acrylic) background per floating group. Windows controls backdrop blur. The four brushes share a dark blue tint (`#0C1422`) and vary the amount of light and detail visible beneath the controls.

| Brush | Tint | Use |
| --- | ---: | --- |
| `GlassRegular` | 49% | Top navigation, compact pager and shelf arrows |
| `GlassQuiet` | 32% | Sidebar and resting title-bar search |
| `GlassClear` | 24% | Wide pager, secondary actions over artwork and the player transport over a shaded backing |
| `GlassDense` | 68% | Menus, flyouts and player panels over busy content |

Give the group a one-unit `GlassRim`. Add `GlassSheen` inside the edge for the navigation and player controls. Individual buttons in a group change their fill on hover and press. Use the solid profile accent for the main action. Search switches to a solid surface while editing.

Each brush falls back to the profile’s raised surface when acrylic is unavailable. Windows contrast themes force opaque system colors, replace the rim with the window text color and suppress the sheen and pointer washes. Keep keyboard focus independent of selection.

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
- On [Guest Home](../src/Nuvio.Desktop/Home/HomeView.xaml), place the actions beside one another when the area beyond the sidebar is at least 820 units wide. For a narrower area, stack the actions and move the horizon up. Use `WelcomeShade` for text at the leading edge, `WelcomeCaptionShade` for a caption along the bottom and `WelcomeCompactShade` when there is less room for artwork. The template uses its bottom padding to reserve space under the image and paints `BackdropScrim` last for contrast themes.
- [Navigation](../src/Nuvio.Desktop/Home/HomeView.Navigation.cs) centers Home, Discover and Library between the wordmark and fullscreen. Reserve equal space at both ends. Measure all three localized labels at the current Windows text scale and switch to icons together if the longest label cannot fit. The mark stays left-to-right in mirrored layouts. On Home, a gradient keeps the tabs readable over artwork. As the feed scrolls, the header and title bar become opaque together.
- The sidebar preference applies at 768 units wide and 240 units tall or larger. In smaller windows, the same buttons move into the top row and Settings stays available from Profile. A filled icon and a moving pill identify the current tab. The sidebar uses a short accent marker beside the selected icon. Use `ChoiceButton.SetSelection` to expose that selection to assistive technology.
- Give each filter a marker and an accessible label with its current value even when the toolbar has room for icons alone. [Settings](../src/Nuvio.Desktop/Settings/SettingsDialog.xaml) reuses one localized icon and label template for the sidebar and compact picker.

<details>
<summary>Welcome artwork generation prompt</summary>

Generated [Dusk.png](../src/Nuvio.Desktop/Assets/Dusk.png) with the built-in imagegen tool. The original image is 1536 × 1024. WinUI crops it with `UniformToFill` and applies the shading at runtime.

> An original premium cinematic landscape illustration for a desktop cinema app welcome background, landscape 3:2, full bleed. Dusk in a vast tranquil alpine valley with a glassy winding lake, deep layers of jagged mountains and dark silhouetted pine forests. A distinct oversized pale apricot disk of the setting sun nestled behind the distant mountains at 68 percent from the left and 55 percent from the top, its long, delicate luminous reflection ripples on the water below. A few tiny birds in flight cut across the bright sky. A sweep of lightly textured violet and rose clouds glows above the horizon. Upper third dissolves to rich midnight blue with delicate scattered pinprick stars. Subtle cyan blue rim light on closer ridges. Dark near-black framing ridge at the left, with pines, passes down to the bottom edge. Keep the left third and lower left very dark and quiet, to leave room for typography that will be laid over it in the app. Gorgeous atmospheric perspective and refined, clean, layered shapes of a sophisticated hand-painted animated film background, fine painterly textures and subtle soft edges, dramatic scale, understated, evocative. Deep navy shadows, cool indigo, periwinkle, sharply focused coral and honey light. No text of any kind, no logo, no mockup, no typography, no border, no people, no buildings, no artificial lights.

</details>

### Artwork gradients

[ArtworkGlow](../src/Nuvio.Desktop/Artwork/ArtworkGlow.cs) adds soft radial gradients behind the text and controls. Sign-in and Guest Home use fixed indigo, rose and blue tones picked for the bundled Dusk illustration. On a wide sign-in screen, `SignInEdge` blends the landscape into the form background.

Featured Home samples the displayed banner, fallback poster or local thumbnail once it is visible. [ArtworkPalette](../src/Nuvio.Windows/Artwork/ArtworkPalette.cs) groups similar hues and selects a dominant color and a second tint. Compare the gold and plum in [The Last Eclipse](reference/winui/featured-eclipse.png) with the teal and blue in [A Blue Horizon](reference/winui/featured-lagoon.png). Missing and neutral images keep the regular shading. The sample comes from the decoded image, so it requires no extra download. Keep the profile accent on controls and keep the tint off playing trailers.

The compositor moves each gradient up to 38 units horizontally and 22 vertically over a 16–22 second loop. Featured colors fade over 400 ms. Stop the drift when Home is covered or the feature scrolls out of view. Reduced motion keeps the colors still and switches palettes immediately. A Windows contrast theme hides the gradients.

### Color and contrast

| Role | Use |
| --- | --- |
| `Surface`, `ElevatedSurface`, `PosterSurface` | Page canvas, raised panel and artwork placeholder |
| `FieldSurface`, `FineBorder`, `DividerBrush` | Translucent control fill, control outline and quieter row divider |
| `PrimaryText`, `SecondaryText`, `MutedText` | Main label, supporting text and lower-emphasis information |
| `Accent` with `AccentForeground` | Primary action and its label or glyph |
| `Selection` with `SelectionForeground` | Selected day, tab or badge |
| `SelectionTint` | Subtle background using the profile accent at 12% opacity. Pair it with a marker, rail or check. |
| `ErrorText` | A readable explanation of the failure. `ErrorMessage` also requests a polite announcement. |
| `ArtworkCaption`, `BackdropScrim` | Backing for a small caption and an opaque contrast-mode backing for copy over a backdrop |
| `PlayerInk`, `PlayerButtonSurface`, `PlayerTrack` | Transport symbols, shaded backing and progress track over video |
| `GlassSelection` with `PlayerSelectionInk` | Selected player menu item |

[ProfileAppearance](../src/Nuvio.Desktop/Settings/ProfileAppearance.cs) captures the XAML defaults before the first change. It applies one of twelve palettes, chooses the more legible black or white foreground and updates each shared brush in place. Pure black changes the page canvas. When Windows contrast is active, system window and highlight colors take priority. Register new semantic brushes in `ContrastRoles` so they participate in both the switch and restoration.

Use `{StaticResource ...}` to retain the live brush. Copying its current color into a new brush would leave an existing control behind on a theme change. Native accent buttons, checkboxes and switches use the profile brushes in the Dark dictionary. Keep WinUI's contrast and disabled states available. Keep brand colors confined to logos and artwork. Check labels against rendered imagery as well as solid surfaces.

### Type and geometry

Use installed SF Pro Text for `BodyFace` and `StrongFace`, and SF Pro Display for `DisplayFace`. Reserve New York Extra Large (`FilmFace`) and New York Large (`CompactFilmFace`) for the film in focus. The app references these faces by family name and ships no Apple font files. The sans-serif fallback list includes the bundled JetBrains Sans faces and Segoe UI. Film titles fall back to Georgia and Segoe UI.

All sizes are WinUI effective pixels at default text scale. Windows handles monitor DPI.

| Text style | Size | Behavior |
| --- | ---: | --- |
| `MediaHeading`, `CatalogHeading` | 44–76, 38 | Level 1. Featured titles wrap to three lines and can shrink further in short windows. Catalog titles default to one. |
| `WelcomeHeading`, `WelcomeBody` | 44, 17 | Wrapping welcome title and explanatory copy. Use the catalog size for the compact Guest heading. |
| `DialogHeading`, `PageHeading` | 28, 24 | Level 1. PageHeader drops to 21 below 390 available units and keeps the full title as a tooltip. |
| `SectionHeading`, `GroupHeading` | 25, 16 | Level 2 with wrapping |
| `ItemTitle`, `MediaTitle` | 17, 15 | A two-line row title or one-line poster label |
| `MediaSynopsis`, `MediaMetadata` | 17, 15 | Four lines of description or concise metadata |
| `FieldLabel`, `SupportingText` | 15 | Semibold label or regular secondary explanation |
| `BodyText`, `SecondaryBody`, `CaptionText` | 14, 14, 13 | Wrapping copy with progressively less emphasis |

- Use `SpaceXS`, `SpaceS`, `SpaceM`, `SpaceL`, `SpaceXL` and `SpaceXXL` for 4, 8, 12, 16, 20 and 24 units. `PagePadding` is 20 horizontally and 12 vertically. `CardPadding` is 16 and 12.
- Media page gutters start at 16 and increase to 24, 28, 32 and 48 when width reaches 768, 1024, 1200 and 1440. Use `DesignMetrics.PageGutter(width)`. The shell owns caption insets.
- Use `UtilityCorner` (10) for controls, `MediaCorner` (12) for cover art, `UtilityOverlayCorner` (16) for cards and `PanelCorner` (22) for menus and dialogs. Pair `RoundCorner` (20) with 40-unit buttons and `HeroCorner` (24) with 48-unit buttons.
- Follow [DesktopMotion](../src/Nuvio.Desktop/DesktopMotion.cs) for transitions. Fast, normal and slow are 150, 220 and 400 ms. Lay out the final state first. Honor both the system and app reduced-motion preferences. Keep the hit target stationary during hover effects.

### Actions and states

| Pattern | When to use it |
| --- | --- |
| `HeroButton`, `HeroSecondaryButton` | The featured action and its alternative, both 48 high. Give Play or Resume priority when available. |
| `GlassButton`, `GlassIconButton` | Individual floating commands with a shared edge, reflection, hover, press and disabled states |
| `GlassToolbar`, `GroupedCommand` | A single surface for related controls. Use transparent commands inside the group. |
| `PrimaryButton`, `NuvioButton` | Full-width 56-unit commands |
| `AuthPrimaryAction`, `AuthAction` | Account actions with a 48-unit minimum height, 24-unit corners and wrapping labels |
| `SectionIcon` | A decorative 16-unit glyph next to a label. Set the accessible name on the parent control. |
| `SystemSettingsDialog` | A native dialog with matched 40-unit `DialogPrimaryAction` and `DialogAction` footers |
| `WrappedDialogAction`, `WrappedDialogPrimaryAction`, `DialogCommand` | Translated string actions that can grow beyond a 40 or 56 minimum |
| `DialogTextBox`, `DialogPasswordBox`, `DialogChoice`, `DialogCheck` | Standard fields with native editing, focus and disabled states |
| `IconButton`, `RoundIconButton`, `LineIcon` | A 40-unit hit target with a transparent or filled background. Supply a localized name and tooltip. Use a 24-unit canvas and a 1.5-unit rounded stroke for line paths. |
| `MediaTile`, `MediaRow`, `MediaPlaceholder` | Artwork grids and list rows. Show `ArtworkProgress` over imagery and `MediaProgress` on an ordinary surface. |
| `EmptyPanel`, `EmptyIcon`, `EmptyHeading`, `EmptyDescription` | Centered empty state with a concise explanation and a next action when available |
| `PlayerButton`, `PlayerPrimaryButton` | Transport targets scale from 40 to 48 units, or 34 in very short windows. Keep video time and directional playback controls in their established order. |

## Verify a change

Run `./tools/Show-DesignSystem.ps1 -Check -Screens` to check the gallery and render the reference views. Both switches can be used independently. The results are written to `artifacts/native-player-checks-design/bin/Nuvio.Desktop/release_win-x64/`.

- `-Check` captures the gallery up to 1120 units wide and at 420. The palette controls move under the title and the swatches reflow into four or two columns as the window narrows.
- `-Screens` uses an isolated guest and the [offline catalog](../tests/VisualFixtures/films.json). It captures sign-in, Guest Home, Settings, populated Home, a filtered Library and the player at 1200 × 780 and 420 × 700 in `design-screens/`. The player shows the bundled Dusk illustration behind the native controls. Compare `home-1200.png` and `home-lagoon-1200.png` to check the change in color. The host checks the gradient states and verifies that the welcome controls fit at the reference text size. The images show the WinUI content without the window frame or title bar. Review them at the current display scale before updating references.

Run `dotnet test tests/Nuvio.Tests -c Release` for the regression suite. Use the [native interaction checks](windows-design-verification.md#repeating-the-checks) and [dialog matrix](design-checks.md#repeat-the-dialog-checks) for navigation, long labels and right-to-left layouts. Check keyboard focus, Narrator, actual Windows contrast switching, text scaling and mixed-DPI displays on the target machine.
