# Nuvio WinUI · Liquid Glass concept

**Original design study.** These six boards inspired Nuvio’s Liquid Glass interface. See the [WinUI design system](../../design-system.md) for the implemented materials, typography and native screenshots.

[Home](home.jpg) · [Library](library.jpg) · [Player](player.jpg) · [Materials and type](system.jpg) · [Compact layout](states.jpg) · [Buttons and profiles](actions.jpg)

![The Last Eclipse on Home, with centered glass navigation, a solid Play button and an unobstructed Continue Watching row](home.jpg)

**Let the film fill the window.** New York gives a single featured title the scale of a film poster. SF Pro keeps the menu, synopsis and watch times easy to scan. A shared glass surface brings the three destinations together. The solid Play button remains the first action you see.

The Home board shows a 1440 × 900 content area without the Windows caption. The wider 48-unit margin gives the title room beside the eclipse. Continue Watching keeps a 16-unit gap between images and places each title and remaining time on the page below. Play assumes a playable source. When only metadata is available, View Details takes the primary position.

## Materials and type

![Three material samples on the same landscape, the type scale and the White profile palette](system.jpg)

Following [Apple’s guidance on materials](https://developer.apple.com/design/human-interface-guidelines/materials), glass belongs to controls floating above content. Nuvio’s posters, reading surfaces, edit fields in use and settings rows stay solid. Each group gets one optical edge. Inside the group, a simple fill identifies selection.

These are visual targets for the stills. Dimensions are effective pixels at default text scale. The blur and tint values describe the artwork, with no dependency on a particular renderer.

| Surface | Where it belongs | Visual treatment |
| --- | --- | --- |
| Regular glass | Navigation, sidebar and resting search | Soften the image by about 16 units. Mix in a cool dark tint (`#0C1422`) at 49% for tabs and 32% for the quieter sidebar and search. |
| Regular glass, denser | Sort menu, track menu or search suggestions over busy art | Increase softness to 22 and tint to 68%. Use a 22-unit outer radius with 8 units of padding around a 14-unit selection radius. |
| Clear glass | Secondary actions on the hero, pager and player controls | Allow more detail through with 5 units of softness and 24% tint. Shade bright artwork underneath, starting around 35%. Increase shading or use solid fill if contrast drops. |
| Solid | Reading, editing, primary actions and reduced transparency | Use the profile’s page and raised surfaces. Give the primary action the profile accent and its contrasting foreground. |

Use a 1-unit rim, strongest along the upper edge, and a soft shadow falling about 6 units below a control. Concentrate the change in light near the edge. Keep text and icons sharp. Where two groups would overlap, let the front one become opaque. This keeps the design compatible with [Windows acrylic guidance](https://learn.microsoft.com/en-us/windows/apps/design/style/acrylic).

### Typography

| Role | Face and weight | Size / line height |
| --- | --- | --- |
| Featured film | New York Extra Large Semibold | 76 / 82 |
| Compact film title · player title | New York Large Semibold | 44 / 50 · 29 / 34 |
| Library · shelf heading | SF Pro Display Bold | 38 / 44 · 25 / 30 |
| Synopsis | SF Pro Text Regular | 17 / 25 · compact 16 / 22 |
| Primary action · navigation | SF Pro Text Semibold | 16 / 20 · 15 / 20 |
| Menu · caption | SF Pro Text Regular | 15 / 20 · 13 / 18 |

Reserve the serif for the film in focus. Keep card labels, time, settings and search in SF Pro. Let long titles wrap and move the actions down. Preserve Windows text scaling and use a script-appropriate fallback where glyphs are missing.

The locally installed SF Pro and New York faces were used for these mockups under separately confirmed design rights. SF Mono appears in specimen annotations. The images contain rendered text. No font files are included. Any future Windows distribution would need its own license review against the applicable [Apple font terms](https://developer.apple.com/fonts/).

## Library

![Windowed Library with title bar search, the optional sidebar and a checked Title A–Z sort menu over six posters](library.jpg)

The windowed view keeps Windows caption buttons, drag space, profile access and **Ctrl + F** search. The sidebar uses a 56-unit capsule within the existing 68 × 224 layout. A filled Library icon and a short marker identify the current destination. Settings remains last.

Filters sit on the page. Only the open sort menu needs a denser glass surface over the posters. A check identifies the current order, while a separate outline can move to another choice. Grid and list share the same toolbar. Keep titles, ratings and years below the art, with a 12-unit radius on the images.

## Player

![A Blue Horizon playing above a clear transport bar with a timeline, audio controls and elapsed time](player.jpg)

The 1440 × 810 frame keeps the subject clear of the controls. Group window actions at the upper right. Place the film title, 10-unit timeline and transport controls on one lower surface with a 36-unit radius. Keep the 48-unit targets and the existing playback order. As width falls, remove optional labels before reducing the number of visible commands.

Reserve space above the controls for both subtitle tracks. Keep playback time and seek direction left to right. Reveal the controls immediately on keyboard input and keep them visible while focused. Only the control area gets shaded. When controls hide, the frame returns to its original colors.

## Compact layout and accessibility

![420 by 700 Home, selected Home versus focused Discover, title bar search, opaque controls and a contrast theme](states.jpg)

- **Layout.** Keep the 4, 8, 12, 16, 20 and 24 spacing scale. A 52-unit navigation group surrounds 40-unit targets with a 6-unit inset. The corresponding radii are 26 and 20. The compact Home inset is 16. The 48-unit media buttons use a 24-unit radius.
- **Navigation.** Measure all translated labels together at the current text scale. Switch to three named icons if one label no longer fits. Honor the sidebar preference at 768 × 240 or larger. Below that size, move the same destinations to the top. Mirror layout and directional navigation in right-to-left languages while keeping the wordmark upright.
- **Selection and focus.** A filled icon and inset fill show the current destination. A separate 2-unit outline with a dark gap follows keyboard focus. Moving focus leaves the selected page in place until activation. Search gains a solid surface and a visible caret.
- **Transparency and contrast.** When transparency is off, power saving is active or the effect is unavailable, use the raised profile surface with identical bounds. A Windows contrast theme replaces artwork effects with Window, WindowText, Highlight and HighlightText. The yellow example illustrates one palette.
- **Motion.** Follow [Nuvio’s motion timings](../../motion.md). Allow 150 ms for selection, 220 ms for progress changes and 400 ms for artwork color changes. Over the first 60 units of Home scrolling, bring the header and title bar to solid together. With reduced motion, switch immediately and keep playback deadlines intact.

## Buttons and profile colors

![Play and View Details in five states, an opaque Appearance card and all twelve profile accents](actions.jpg)

The upper row shows the White profile. Pointer over brightens the glass rim. Pressing darkens the interior without moving the target. Keyboard focus adds a two-tone outline. Disabled actions lose the highlight and use muted ink.

The Appearance example uses Ocean with AMOLED Black. Keep [all twelve profile palettes](../../../src/Nuvio.Desktop/Settings/ProfileAppearance.cs) and the [semantic color roles](../../../src/Nuvio.Desktop/Theme.xaml). The user’s accent controls the main action, progress and selection. Artwork can tint the surrounding glass without changing what those colors mean.

### Review notes

The stills were checked before JPEG export by comparing the foreground of sampled text and icons with the composited pixels beneath their strokes. Minimum sampled ratios were 6.33∶1 for ordinary text, 6.44∶1 for large text and 4.91∶1 for icons, rounded down. The reference targets are [4.5∶1 for ordinary text and 3∶1 for large text](https://www.w3.org/WAI/WCAG22/Understanding/contrast-minimum.html) and [3∶1 for meaningful visual cues](https://www.w3.org/WAI/WCAG22/Understanding/non-text-contrast.html).

These checks cover the pictured frames only. The [native verification guide](../../design-system.md#verify-a-change) covers the working app. Use real playback and target hardware to judge bright HDR transitions and rendering cost.

### Artwork

The study uses the project’s [wordmark](../../../src/Nuvio.Desktop/Assets/Wordmark.png), [Dusk illustration](../../../src/Nuvio.Desktop/Assets/Dusk.png), navigation and player icons, and [offline sample catalog](../../../tests/VisualFixtures/films.json). Viewing progress is illustrative. The film images were created with the built-in ImageGen tool for these boards. The prompts are recorded below.

<details>
<summary>The Last Eclipse · Home, Library and material samples</summary>

```text
Use case: stylized-concept
Asset type: ultra-wide photographic film key art for the fictional nature documentary The Last Eclipse, a full-bleed image without graphics. Landscape 2.15:1 aspect ratio.
A lone small expedition photographer in a vivid saffron-orange hooded parka seen from behind on a jagged dark rock spur overlooking a vast glacial fjord in Iceland, watching a spectacular total solar eclipse. A brilliant thin uneven pearl white and pale gold corona and one diamond bead of light around a striking perfectly circular pitch-black disk in a luminous icy blue sky fading into a warm apricot band and molten amber streaks near the horizon. Sharp blue distant rugged snow peaks and dramatic layers of ocean mist, rippling deep ultramarine water reflecting the bright sunlight. Wisps of clouds are lit from inside by pale rose and copper. Grand scale, emotional stillness, a real location, very high-end fine grain 65mm cinema photography with deep blacks and natural textures. Dramatic light.
Composition is essential. Place the eclipse in the upper RIGHT quadrant at x=72% y=34%, diameter about 20% of image height. Place the orange hiker below and just right of the eclipse at x=78%, feet at y=77%, hiker about 15% of image height. Keep the left 45 percent dark and relatively quiet, with atmospheric midnight navy shadows, distant blue mountain slopes and clouds. The luminous area is behind the hiker on the RIGHT. Beautiful horizontal composition. No writing, no words, no logos, no UI or screen, no frame, no black bars, no watermark.
```

</details>

<details>
<summary>Documentary stills · Continue Watching and Library</summary>

```text
Use case: photorealistic-natural
Asset type: a photographic contact sheet of six separate fictional nature documentary film stills. Landscape 2:1 aspect ratio. A precise rectangular grid, THREE equal columns and TWO equal rows. Six borderless photographs, no gaps, no margins, edge-to-edge, razor straight seams. Each still is horizontal 4:3, and has the subject clearly centered so it can also crop vertically.
Top left: Ice Wanderers. One white polar bear walking on a blue iceberg among icy blue glaciers, a crisp and striking wildlife photo. Top middle: After the Fire. Strong silhouette of the head and antlers of a single stag in a smoky glowing burnt orange pine forest, rim-lit by the sun. Top right: A Blue Horizon. A sea turtle gliding over a beautiful tropical reef in luminous clear turquoise ocean, rays of sunlight from above.
Bottom left: Orchid Valley. In closeup, an exquisite small iridescent hummingbird among richly colored magenta orchids in the misty jungle with vivid dark green bokeh. Bottom middle: Snowfall. A haunting single tiny dark wooden cabin with one warmly lit window isolated among layers of frosty pine trees densely covered with snow in a pale winter landscape. Bottom right: Desert Bloom. Vast rippled orange sand dunes with a solitary distant line of three tiny camels on a crest and a pale apricot sky, aerial telephoto shot.
All six images should look like stunningly beautiful high-end cinematic nature documentary key art, dynamic lighting, deep rich color, fine detail. No text of any kind, no posters or graphics, no words, no watermark, no borders, no gutters, no UI. Each photograph completely fills one sixth of the image.
```

</details>

<details>
<summary>A Blue Horizon · Player</summary>

```text
Use case: photorealistic-natural
Asset type: one full-bleed widescreen 16:9 filmed nature documentary frame for A Blue Horizon.
An extraordinarily beautiful close encounter with an adult hawksbill sea turtle gliding calmly in the clear sunlit ocean over a colorful living coral reef. Wide angle underwater side portrait from slightly below and in front, moving right, noble expressive eye in sharp focus. Its mosaic shell catches dappled golden light. Its two long flippers are gracefully outstretched in anatomically natural motion. The turtle is the ONLY main subject, powerfully framed in the center, large, head just to the right of center and clearly visible, no cropping. Upper third is luminous turquoise open ocean with shafts of sunlight filtering down through the rippled surface from upper left, jewel-toned water fades to rich deep cobalt blue on the right. A hazy swirl of tiny distant fish. In the lower quarter of the frame a softly defocused coral garden with patches of persimmon and indigo and dark blue shadows. High-end 8K wildlife cinematography, majestic, very realistic with fine natural detail and restraint. Must look like a real photograph in beautiful natural light. No typography, no interface, no border, no watermark, no letters, no logos, no black bars.
```

</details>
