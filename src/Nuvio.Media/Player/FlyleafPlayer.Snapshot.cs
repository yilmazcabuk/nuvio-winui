using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using FlyleafLib.MediaFramework.MediaDecoder;
using FlyleafLib.Plugins;

namespace Nuvio.Media.Player;

public sealed partial class FlyleafPlayer
{
    private IReadOnlyList<SubtitlesOverlayRect>? lastOverlay;

    // Snapshot consumers request an opaque frame. WinUI renders directly and never enters this path.
    public unsafe bool TryCopyFrame(Span<byte> destination)
    {
        lock (gate)
        {
            // Flyleaf publishes CurTime when it queues a seek, before replacing the retained frame.
            // Never cache pixels from the previous frame under the requested timestamp.
            if (closing || !ready || pendingSeek.HasValue || seeking.HasValue || engine is not { } player)
                return false;
            var stamp = player.CurTime;
            IReadOnlyList<SubtitlesOverlayRect>? overlays = null;
            if (player.Subtitles.SubsRenderer?.Mode == SubtitlesRenderMode.Overlay)
            {
                var request = new SubtitlesRenderRequest(0, Width, Height, player.Video.Width, player.Video.Height,
                    player.Subtitles.RenderStyle) { SurfaceWidth = Width };
                overlays = RenderCaptions(player.SubtitlesDecoder, stamp, in request);
            }
            // A sidecar cue can arrive after a paused seek without advancing the video clock.
            if (stamp == lastFrame && ReferenceEquals(overlays, lastOverlay)) return false;
            var pitch = checked(Width * 4);
            if (destination.Length < checked(pitch * Height)) throw new ArgumentException("Frame buffer too small.", nameof(destination));

            // DXGI flip-discard buffers are undefined after Present. Read the retained decoded frame instead.
            using var picture = player.Renderer.TakeSnapshot((uint)Width, (uint)Height);
            if (picture == null) return false;
            var pixels = picture.LockBits(new(0, 0, Width, Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < Height; y++)
                    new ReadOnlySpan<byte>((byte*)pixels.Scan0 + y * pixels.Stride, pitch)
                        .CopyTo(destination.Slice(y * pitch, pitch));
            }
            finally { picture.UnlockBits(pixels); }

            if (overlays != null)
                foreach (var rect in overlays) Blend(destination, rect);
            lastFrame = stamp;
            lastOverlay = overlays;
            return true;
        }
    }

    // Flyleaf 3.12.11 excludes its subtitle plane from TakeSnapshot. Reuse the decoder's
    // synchronized overlay at the same timestamp, including delay and ASS formatting.
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "RenderSubtitles")]
    private static extern IReadOnlyList<SubtitlesOverlayRect>? RenderCaptions(SubtitlesDecoder decoder, long ticks,
        in SubtitlesRenderRequest request);

    private void Blend(Span<byte> frame, SubtitlesOverlayRect rect)
    {
        var pixels = rect.Pixels.Span;
        for (int y = Math.Max(0, -rect.Y); y < Math.Min(rect.Height, Height - rect.Y); y++)
        for (int x = Math.Max(0, -rect.X); x < Math.Min(rect.Width, Width - rect.X); x++)
        {
            int from = (y * rect.Width + x) * 4;
            int to = ((y + rect.Y) * Width + x + rect.X) * 4;
            int alpha = pixels[from + 3];
            for (int c = 0; c < 3; c++)
                frame[to + c] = (byte)((pixels[from + c] * alpha + frame[to + c] * (255 - alpha) + 127) / 255);
        }
    }
}
