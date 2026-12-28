// Offline export of nuvio-desktop's original splash.json (a44d11fc6). The
// generator and Skia are not part of the WinUI build or distribution.
// From nuvio-winui with nuvio-desktop next to it:
// npm install --prefix artifacts/launch-mark-generator --ignore-scripts --no-save --no-package-lock canvaskit-wasm@0.42.0
// node src/Nuvio.Desktop/Launch/RenderMark.cjs
const fs = require("node:fs");
const loadSkia = require(require.resolve("canvaskit-wasm/full", { paths: ["artifacts/launch-mark-generator"] }));
const source = fs.readFileSync("../nuvio-desktop/composeApp/src/commonMain/composeResources/files/splash.json", "utf8");

loadSkia().then(kit => {
    const animation = kit.MakeAnimation(source);
    // LaunchAnimation.kt draws a 220 dp square. Export at 2x, omitting
    // the 52 transparent pixels around every frame to reduce texture size.
    const size = 440, tile = 336, columns = 8, rows = 9;
    const surface = kit.MakeSurface(columns * tile, rows * tile);
    const canvas = surface.getCanvas();
    canvas.clear(kit.TRANSPARENT);
    for (let frame = 0; frame < columns * rows; frame++) {
        const x = (frame % columns) * tile + (tile - size) / 2;
        const y = Math.floor(frame / columns) * tile + (tile - size) / 2;
        animation.seekFrame(frame);
        animation.render(canvas, kit.XYWHRect(x, y, size, size));
    }
    fs.writeFileSync("src/Nuvio.Desktop/Assets/LaunchMark.png", surface.makeImageSnapshot().encodeToBytes());
});
