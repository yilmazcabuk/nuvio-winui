# Nuvio WinUI design system

Use the gallery to try the same XAML styles that ship in Nuvio. On Windows x64, follow the [build prerequisites](../README.md#build-on-windows-x64) and run this command from the repository root.

```powershell
./tools/Show-DesignSystem.ps1
```

Choose a profile theme, toggle pure black, edit the sample title or open the details dialog. Play switches the example between playing and paused states. The reset button restores the defaults. The [gallery](../tests/PlayerControls.Native/DesignGallery.xaml) runs in an isolated host with no account, video source or saved preferences.

![Native Nuvio gallery showing the White profile, media actions, color roles, type scale and settings controls](reference/winui/design-system.png)

## Find a resource

[App.xaml](../src/Nuvio.Desktop/App.xaml) loads WinUI resources first, then the Nuvio dictionaries in dependency order. Use explicit styles so a specialized control can keep its native behavior.

| File | Responsibility |
| --- | --- |
| [Theme.xaml](../src/Nuvio.Desktop/Theme.xaml) | Default brushes, font files, sizing, spacing, padding and corners |
| [Typography.xaml](../src/Nuvio.Desktop/Design/Typography.xaml) | Text hierarchy, line limits, heading levels and validation messages |
| [Controls.xaml](../src/Nuvio.Desktop/Design/Controls.xaml) | Native interaction states, actions, icons, editors, checkboxes, switches and list items |
| [Surfaces.xaml](../src/Nuvio.Desktop/Design/Surfaces.xaml) | Pages, dialogs, cards, settings rows, separators and empty states |
| [Media.xaml](../src/Nuvio.Desktop/Design/Media.xaml) | Featured titles, synopsis, metadata, cover art, progress and playback controls |
| [AuthFields.xaml](../src/Nuvio.Desktop/Accounts/AuthFields.xaml) | Sign-in and server address editors with native editing and placeholder parts |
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

### Color and contrast

| Role | Use |
| --- | --- |
| `Surface`, `ElevatedSurface`, `PosterSurface` | Page canvas, raised panel and artwork placeholder |
| `FieldSurface`, `FineBorder` | Translucent control fill and separator over a solid surface |
| `PrimaryText`, `SecondaryText`, `MutedText` | Main label, supporting text and lower-emphasis information |
| `Accent` with `AccentForeground` | Primary action and its label or glyph |
| `Selection` with `SelectionForeground` | Selected day, tab or badge |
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
| `DialogHeading`, `PageHeading` | 28, 24 | Level 1. PageHeader drops to 21 below 390 available units and keeps the full title as a tooltip. |
| `SectionHeading`, `GroupHeading` | 20, 16 | Level 2 with wrapping |
| `ItemTitle`, `MediaTitle` | 17, 15 | A two-line row title or one-line poster label |
| `MediaSynopsis`, `MediaMetadata` | 17.28, 15.12 | Four lines of description or concise metadata |
| `FieldLabel`, `SupportingText` | 15 | Semibold label or regular secondary explanation |
| `BodyText`, `SecondaryBody`, `CaptionText` | 14, 14, 13 | Wrapping copy with progressively less emphasis |

- Use `SpaceXS`, `SpaceS`, `SpaceM`, `SpaceL`, `SpaceXL` and `SpaceXXL` for 4, 8, 12, 16, 20 and 24 units. `PagePadding` is 20 horizontally and 12 vertically. `CardPadding` is 16 and 12.
- Media page gutters start at 16 and increase to 24, 28 and 32 when width reaches 768, 1024 and 1440. Use `DesignMetrics.PageGutter(width)`. The shell owns caption insets.
- Use `UtilityCorner` (4) for controls, `UtilityOverlayCorner` (8) for dialogs and cards and `MediaCorner` (12) for cover art. Round buttons use a radius that matches half their height.
- Follow [DesktopMotion](../src/Nuvio.Desktop/DesktopMotion.cs) for transitions. Fast, normal and slow are 150, 220 and 400 ms. Lay out the final state first. Honor both the system and app reduced-motion preferences. Keep the hit target stationary during hover effects.

### Actions and states

| Pattern | When to use it |
| --- | --- |
| `HeroButton`, `HeroSecondaryButton` | The featured action and its alternative, both 48 high. Give Play or Resume priority when available. |
| `PrimaryButton`, `NuvioButton` | Full-width 56-unit commands such as sign-in |
| `SystemSettingsDialog` | A native dialog with matched 40-unit `DialogPrimaryAction` and `DialogAction` footers |
| `WrappedDialogAction`, `WrappedDialogPrimaryAction`, `DialogCommand` | Translated string actions that can grow beyond a 40 or 56 minimum |
| `DialogTextBox`, `DialogPasswordBox`, `DialogChoice`, `DialogCheck` | Standard fields with native editing, focus and disabled states |
| `IconButton`, `RoundIconButton`, `LineIcon` | A 40-unit hit target with a transparent or filled background. Supply a localized name and tooltip. Use a 24-unit canvas and a 1.5-unit rounded stroke for line paths. |
| `MediaTile`, `MediaRow`, `MediaPlaceholder` | Artwork grids and list rows. Show `ArtworkProgress` over imagery and `MediaProgress` on an ordinary surface. |
| `EmptyPanel`, `EmptyIcon`, `EmptyHeading`, `EmptyDescription` | Centered empty state with a concise explanation and a next action when available |
| `PlayerButton`, `PlayerPrimaryButton` | 48-unit transport targets. Keep video time and directional playback controls in their established order. |

## Verify a change

Run `./tools/Show-DesignSystem.ps1 -Check` to exercise the gallery and write a fresh `design-system.png` beside the isolated executable. Review it before updating the reference image. The gallery uses a fixed 1120-unit canvas so component sizes can be compared at the current display scale.

Run `dotnet test tests/Nuvio.Tests -c Release` for the regression suite. Use the [native interaction checks](windows-design-verification.md#repeating-the-checks) and [dialog matrix](design-checks.md#repeat-the-dialog-checks) for navigation, long labels and right-to-left layouts. Check keyboard focus, Narrator, actual Windows contrast switching, text scaling and mixed-DPI displays on the target machine.
