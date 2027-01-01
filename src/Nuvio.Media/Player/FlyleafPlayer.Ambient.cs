using System.Drawing;
using System.Drawing.Imaging;
using Nuvio.Application.Player;
using EnginePlayer = FlyleafLib.MediaPlayer.Player;

namespace Nuvio.Media.Player;

public sealed partial class FlyleafPlayer : IVideoAmbientSource
{
    private VideoAmbientFrame? ambient;
    private bool ambientPending, ambientUnavailable;
    private long ambientStamp = -1;

    public VideoAmbientFrame? PollAmbient()
    {
        lock (gate)
        {
            if (closing || !ready || ambientUnavailable || layout.Crop || layout.Width == 0) return null;
            if (!ambientPending && !pendingSeek.HasValue && !seeking.HasValue)
            {
                ambientPending = true;
                Post(SampleAmbient);
            }
            return ambient;
        }
    }

    // Flyleaf retains the decoded frame. Sample a small copy on the existing media worker,
    // without consuming TryCopyFrame, reading the presented swap chain or locking UI transport.
    private void SampleAmbient(EnginePlayer player)
    {
        try
        {
            var stream = player.Video.Stream;
            if (stream == null) return;
            var renderer = player.Renderer;
            var rect = renderer.GetVideoViewport(stream);
            if (rect.IsEmpty || rect.Width <= 0 || rect.Height <= 0) return;
            var side = Math.Min(rect.Left, 1 - rect.Right);
            var top = Math.Min(rect.Top, 1 - rect.Bottom);
            var vertical = side > top;
            var stamp = player.CurTime;
            double fraction;
            lock (gate)
            {
                if (closing || layout.Crop || pendingSeek.HasValue || seeking.HasValue ||
                    renderer.ControlWidth != layout.Width || renderer.ControlHeight != layout.Height) return;
                // Round toward the outside and leave a device pixel for rasterization differences.
                var length = vertical ? layout.Width : layout.Height;
                fraction = (Math.Floor(length * Math.Max(side, top)) - 1) / length;
                if (!(fraction > 0 && fraction < .5))
                {
                    ambient = null;
                    return;
                }
                if (ambientStamp == stamp && ambient is { } frame && frame.Fraction == fraction &&
                    frame.Vertical == vertical) return;
            }

            using var picture = renderer.TakeSnapshot(32, 18);
            if (picture == null) return;
            var sample = ReadEdges(picture, vertical, fraction);
            lock (gate)
            {
                if (closing || pendingSeek.HasValue || seeking.HasValue || layout.Crop ||
                    renderer.ControlWidth != layout.Width || renderer.ControlHeight != layout.Height) return;
                ambient = sample;
                ambientStamp = stamp;
            }
        }
        catch (Exception)
        {
            // Hardware readback is optional. A renderer refusing snapshots must not stop playback.
            lock (gate)
            {
                ambientUnavailable = true;
                ambient = null;
            }
        }
        finally { lock (gate) ambientPending = false; }
    }

    private static unsafe VideoAmbientFrame ReadEdges(Bitmap source, bool vertical, double fraction)
    {
        var bits = source.LockBits(new(0, 0, source.Width, source.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            return new(vertical, fraction, new(Zone(0, false), Zone(1, false), Zone(2, false)),
                new(Zone(0, true), Zone(1, true), Zone(2, true)));
        }
        finally { source.UnlockBits(bits); }

        int Zone(int part, bool far)
        {
            int along = vertical ? bits.Height : bits.Width;
            int across = vertical ? bits.Width : bits.Height;
            int depth = Math.Max(1, across / 3);
            int r = 0, g = 0, b = 0, weight = 0;
            for (int i = along * part / 3; i < along * (part + 1) / 3; i++)
            for (int j = 0; j < depth; j++)
            {
                int offset = far ? across - 1 - j : j;
                var pixel = (byte*)bits.Scan0 + (vertical ? i : offset) * bits.Stride + (vertical ? offset : i) * 4;
                // Give bright colors more influence while keeping black frames black.
                int w = 1 + Math.Max(pixel[2], Math.Max(pixel[1], pixel[0]));
                r += w * pixel[2];
                g += w * pixel[1];
                b += w * pixel[0];
                weight += w;
            }
            return r / weight << 16 | g / weight << 8 | b / weight;
        }
    }
}
