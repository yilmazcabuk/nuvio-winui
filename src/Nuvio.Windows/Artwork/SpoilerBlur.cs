namespace Nuvio.Windows.Artwork;

/// <summary>Three separable box passes on a reduced premultiplied BGRA preview. No full-size blur buffer.</summary>
public static class SpoilerBlur
{
    public const int MaxEdge = 96;

    public static void Apply(byte[] pixels, int width, int height)
    {
        if (width is < 1 or > MaxEdge || height is < 1 or > MaxEdge || pixels.Length != width * height * 4)
            throw new ArgumentException("Expected one small BGRA preview.", nameof(pixels));

        var scratch = new byte[pixels.Length];
        var radius = Math.Max(1, (int)Math.Round(Math.Max(width, height) / 20d));
        for (var pass = 0; pass < 3; pass++)
        {
            Sweep(pixels, scratch, width, height, 4, width * 4, radius);
            Sweep(scratch, pixels, height, width, width * 4, 4, radius);
        }
    }

    private static void Sweep(byte[] input, byte[] output, int length, int lines, int stride, int step, int radius)
    {
        var count = radius * 2 + 1;
        for (var line = 0; line < lines; line++)
        for (var channel = 0; channel < 4; channel++)
        {
            var start = line * step + channel;
            var sum = 0;
            for (var x = -radius; x <= radius; x++)
                sum += input[start + Math.Clamp(x, 0, length - 1) * stride];
            for (var x = 0; x < length; x++)
            {
                output[start + x * stride] = (byte)((sum + radius) / count);
                sum += input[start + Math.Min(x + radius + 1, length - 1) * stride]
                    - input[start + Math.Max(x - radius, 0) * stride];
            }
        }
    }
}
