# Competing tracks

`captions.mkv` combines the same audio fixture with two embedded English ASS drawings. The default full translation paints blue. Only the red drawing has the forced disposition. Save the output of `Caption("FF0000")` and `Caption("0000FF")` in the test below as `full.ass` and `forced.ass`. Then run this command.

```powershell
ffmpeg -i languages.mp4 -i full.ass -i forced.ass -map 0 -map 1 -map 2 -c copy `
    -metadata:s:s:0 language=eng -metadata:s:s:1 language=eng `
    -disposition:s:0 default -disposition:s:1 forced captions.mkv
```

## Competing audio tracks

[TrackLanguageTests](../Player/TrackLanguageTests.cs) uses `languages.mp4` to check which audio stream the player selects. It contains four seconds of black frames with silent mono AAC tracks in English (default), Slovak and Czech, in that order. The file has no external content. The tests use the checked-in file and require no encoder.

To regenerate the fixture from this directory with FFmpeg, use PowerShell and a build with libx264.

```powershell
ffmpeg -f lavfi -i 'color=c=black:s=160x90:r=5:d=4' `
    -f lavfi -i 'anullsrc=r=16000:cl=mono:d=4' -map 0:v -map 1:a -map 1:a -map 1:a `
    -metadata:s:a:0 language=eng -metadata:s:a:1 language=slk -metadata:s:a:2 language=ces `
    -disposition:a:0 default -disposition:a:1 0 -disposition:a:2 0 `
    -c:v libx264 -pix_fmt yuv420p -c:a aac -movflags +faststart languages.mp4
```
