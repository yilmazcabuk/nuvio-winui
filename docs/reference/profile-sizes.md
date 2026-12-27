# Profile picker and Home at three XAML scales

The WinUI controls passed 60 render checks on a private Windows desktop. The host display remained at 150% throughout. The checks cover the XAML content. Physical monitor changes, window chrome and input across monitors remain untested.

| Logical size | 100% pixels | 150% pixels | 200% pixels | Views tested | Wide card in logical pixels |
| --- | --- | --- | --- | --- | --- |
| 540 × 800 | 540 × 800 | 810 × 1200 | 1080 × 1600 | Picker, Home | 280 × 120 |
| 840 × 700 | 840 × 700 | 1260 × 1050 | 1680 × 1400 | Home | 320 × 130 |
| 1280 × 820 | 1280 × 820 | 1920 × 1230 | 2560 × 1640 | Picker, Home | 350 × 140 |
| 1440 × 900 | 1440 × 900 | 2160 × 1350 | 2880 × 1800 | Home | 400 × 160 |

The 12 **picker** captures at `a27dec9` used Alex and River from the [Kotlin fixture](kotlin-stage3.md). Both modes kept “Who's watching?” and the two profiles stayed together. In management, **Add Profile** occupied its own row at 540 and joined the profiles at 1280.

The 48 **Home** captures at `e2b9bbd` used the [four movie checkpoints](README.md#reproduce-the-continue-watching-fixture) in a fresh offline guest with featured rotation off. Each size and scale covered **The Last Eclipse** at the top and Continue Watching scrolled into view in Card, Wide and Poster. The four movies retained their fixture order. The first item in each row fit entirely inside the scrolled viewport. Card measured 346 logical pixels across and Poster measured 176. Wide changed size at each tested width.

At 840 × 700, scrolling down about 362 logical pixels in Wide exposed an overlap at `920fb84`. The last carousel dots passed behind the fullscreen button. With the fix, all three scales showed the dots at a scroll offset of 331–332, hid them at 337–338 and restored them on scrolling back to 331–332. At 540 pixels wide the dots stayed hidden throughout.

## Repeating the measurement

1. Build the Release controls in an isolated WinUI host. Set `DesktopWindowXamlSource.Content` to the view and use the [site bridge](https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.hosting.desktopwindowxamlsource.sitebridge) to set [OverrideScale](https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.ui.content.desktopsitebridge.overridescale) to 1, 1.5 or 2.
2. Size the client and bridge to the physical dimensions above. After layout and artwork settle, verify the view’s `ActualWidth`, `ActualHeight` and `XamlRoot.RasterizationScale`.
3. Capture with `RenderTargetBitmap.RenderAsync(view)` without specifying a target size. Compare the pixel dimensions with the table and check the first realized card’s bounds relative to Home. Fractional layout rounding at 150% can move an edge by a physical pixel.
