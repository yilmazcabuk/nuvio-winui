namespace Nuvio.Windows.Artwork;

/// <summary>Two tints in 0xRRGGBB order, sampled from a small BGRA preview.</summary>
public readonly record struct ArtworkPalette(int Primary, int Secondary)
{
    public static ArtworkPalette? FromBgra(ReadOnlySpan<byte> pixels)
    {
        if (pixels.Length % 4 != 0) throw new ArgumentException("Incomplete BGRA pixel.", nameof(pixels));

        // Group nearby hues before averaging so warm highlights and cool shadows don't cancel out.
        Span<Hue> hues = stackalloc Hue[12];
        hues.Clear();
        var count = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 3] < 128) continue;
            int b = pixels[i], g = pixels[i + 1], r = pixels[i + 2];
            var peak = Math.Max(r, Math.Max(g, b));
            var chroma = peak - Math.Min(r, Math.Min(g, b));
            if (peak < 40 || chroma < 18 || chroma * 6 < peak) continue;

            // Each 60-degree hue sector covers two buckets. Red wraps through zero.
            var sector = peak == r ? (g - b) / (double)chroma :
                peak == g ? 2 + (b - r) / (double)chroma : 4 + (r - g) / (double)chroma;
            var index = ((int)Math.Round(2 * sector) + hues.Length) % hues.Length;
            hues[index].Add(r, g, b, chroma * chroma);
            count++;
        }

        // Require 0.5% colored coverage so a small logo doesn't tint monochrome art.
        if (count == 0 || count * 200L < pixels.Length / 4) return null;
        var first = 0;
        for (var i = 1; i < hues.Length; i++)
            if (hues[i].Weight > hues[first].Weight) first = i;

        var second = first;
        var best = hues[first].Weight / 40; // Ignore accents below 2.5% of the dominant weight.
        for (var i = 0; i < hues.Length; i++)
        {
            var distance = Math.Abs(i - first);
            // Favor a distinct accent over a neighboring shade of the dominant color.
            var score = distance is 1 or 11 ? hues[i].Weight / 2 : hues[i].Weight;
            if (i == first || score <= best) continue;
            second = i;
            best = score;
        }
        return new(hues[first].Tint(), hues[second].Tint());
    }

    private struct Hue
    {
        public long Weight;
        private long red, green, blue;

        public void Add(int r, int g, int b, long weight)
        {
            Weight += weight;
            red += r * weight;
            green += g * weight;
            blue += b * weight;
        }

        public readonly int Tint()
        {
            var high = Math.Max(red, Math.Max(green, blue)) / (double)Weight;
            var low = Math.Min(red, Math.Min(green, blue)) / (double)Weight;
            // Lift dark artwork and cap saturation without rotating the sampled hue.
            var peak = Math.Clamp(high + 100, 164, 228);
            var scale = peak * Math.Min(1.4 / high, .82 / (high - low));
            var weight = Weight;
            int Channel(long sum) => (int)Math.Round(peak - (high - sum / (double)weight) * scale);
            return Channel(red) << 16 | Channel(green) << 8 | Channel(blue);
        }
    }
}
