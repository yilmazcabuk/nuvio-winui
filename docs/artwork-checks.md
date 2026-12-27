# Episode artwork and launch recovery

The published Windows x64 app at `142ff3b` loaded an HTTPS episode thumbnail on both a partial episode and its neighbor in Next Up. The blur and thumbnail switches changed both cards. Accepting the launch prompt selected the correct episode, including the released successor of a completed episode.

## Test setup

The Release files ran from a separate copy on a private Windows desktop. Each launch used an isolated synthetic guest workspace. The harness checked the desktop of the target window before using Windows UI Automation or capturing the app. It used a loopback catalog with two fictional series and two episodes each. The catalog exposed a 150-second synthetic clip and the same [public libpng test image](https://raw.githubusercontent.com/pnggroup/libpng/libpng16/pngtest.png) for each episode. The image came over HTTPS through the normal [cover loader](../src/Nuvio.Windows/Artwork/CoverSource.cs). No trust settings changed.

Signal One had a 35-second checkpoint in S1 E1. Signal Two had completed S1 E1 and had a released S1 E2. Neither title supplied fallback artwork. This isolated the episode image from the series poster.

## Artwork

The harness opened Settings, changed **Blur unwatched episodes** and **Prefer episode thumbnails**, chose **Done**, and checked each persisted value. It scrolled the Continue Watching row to the same position before capturing each state. Both cards showed the expected season, episode and title.

| Card layout state | S1 E1 in progress | S1 E2 Next Up |
| --- | ---: | ---: |
| Episode thumbnails enabled | 0.8180 | 0.8180 |
| Blur enabled | 0.1632 | 0.1632 |
| Episode thumbnails disabled | 0.0000 | 0.0000 |
| Thumbnails restored, blur disabled | 0.8180 | 0.8180 |

Each number is the mean absolute difference between horizontally adjacent RGB channel values on a 0–255 scale. The samples covered 370 × 90 pixels starting at (180, 690) and (726, 690) in 1920 × 1230 window captures. A visual check confirmed that the artwork softened with blur enabled. The values describe this image and layout only.

## Resume prompt

- Opening Settings dismissed the prompt and left Home usable. The next launch did not repeat it. A targeted synthetic Escape did not establish keyboard dismissal on the private desktop, so this check covers navigation away from the prompt.
- Accepting Signal Two opened the source picker for S1 E2. The provider received a fresh metadata request and a request for that episode’s streams.
- Accepting Signal One opened S1 E1. With HTTP byte ranges enabled, the clip resumed from 35 seconds. Pausing and closing the window saved 38 seconds and an identity-only launch hint.
- The next launch offered that hint. The prompt expired after the 15-second display interval. Disabling the preference suppressed a newly seeded hint. Re-enabling it did not resurrect the consumed hint.

The same clip on a server that ignored byte ranges exposed a recovery problem in `142ff3b`. It played from the beginning, then closing the window replaced 35 seconds with 2.5 seconds.

These checks used controlled metadata, a public synthetic PNG and local video. Commercial provider feeds, authentication, physical keyboard input and touch gestures remain unverified here.
