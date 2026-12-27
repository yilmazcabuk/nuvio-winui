# Nuvio playback libraries

The Windows preview uses Flyleaf and FFmpeg through dynamically loaded libraries. These components are supplied unmodified and carry their own licenses. The licenses permit replacement of the shared libraries and debugging of such changes. Keep the matching architecture and ABI when replacing a DLL.

| Component | License | Corresponding upstream source |
| --- | --- | --- |
| FlyleafLib 3.12.11 | LGPL-3.0-or-later | [Flyleaf](https://github.com/SuRGeoNix/Flyleaf/tree/67849e5cd5e706406a1321da816e0055000b7ea8) |
| FlyleafLib.Plugins.LibAss 1.0.0 | LGPL-3.0-or-later | [LibAss plug-in](https://github.com/SuRGeoNix/Flyleaf/tree/deead693ecea74ddd66935cb4daff580b2aa049f/Plugins/LibAss) |
| FFmpeg shared build | LGPL v3 | [FFmpeg source](https://github.com/FFmpeg/FFmpeg/tree/53b08558ea) and [build distribution](https://github.com/SuRGeoNix/FFmpeg/releases/tag/flyleaf-20261122) |
| Flyleaf.FFmpeg.ABI 9.0.0 | MIT | [Flyleaf.FFmpeg.ABI](https://github.com/SuRGeoNix/Flyleaf.FFmpeg.ABI/tree/764b7ee584695691675038ef67ab28b09cad81a2) |
| Vortice.Windows 3.8.3 | MIT | [Vortice.Windows](https://github.com/amerkoleci/Vortice.Windows/tree/9e609cb9439c9872aa1b339f177e40ec96f77239) |
| Vortice.Mathematics 2.1.1 | MIT | [Vortice.Mathematics](https://github.com/amerkoleci/Vortice.Mathematics/tree/30ddc18a29aba0ae3a4590a3a84cfd6df683cd64) |
| SharpGen.Runtime 2.4.2-beta | MIT | [SharpGenTools](https://github.com/SharpGenTools/SharpGenTools/tree/6990bcafe124a4c22515ad19cee5a081da8db67b) |

See `LICENSE.txt` and `COPYING.GPLv3` in this directory for the LGPL and GPL texts. MIT notices are included in the matching `*-LICENSE.txt` files. Notices for libass, FreeType, FriBidi, HarfBuzz, libpng and zlib are in `Plugins/LibAss/native/win-x64/LICENSES` under the installation directory.

The [shared x64 archive](https://github.com/SuRGeoNix/FFmpeg/releases/download/flyleaf-20261122/ffmpeg-flyleaf-53b08558ea-win64-lgpl-shared.zip) has SHA-256 `1ae79cbe67c969cb0bc8547de2df22de023bc7727a67a176ba1d65b851cde826`. The seven extracted DLL hashes are recorded in `SHA256SUMS`.
