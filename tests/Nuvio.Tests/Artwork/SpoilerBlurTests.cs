using Nuvio.Windows.Artwork;

namespace Nuvio.Tests.Artwork;

public sealed class SpoilerBlurTests
{
    [Theory]
    [InlineData(96, 54)]
    [InlineData(54, 96)]
    [InlineData(1, 1)]
    public void SolidColorsAndPremultipliedAlphaSurviveEdgeReplication(int width, int height)
    {
        var pixels = Enumerable.Range(0, width * height).SelectMany(_ => new byte[] { 14, 77, 0, 135 }).ToArray();
        var expected = pixels.ToArray();
        SpoilerBlur.Apply(pixels, width, height);
        Assert.Equal(expected, pixels);
    }

    [Fact]
    public void PreviewRemovesFineDetailWithoutMixingColorChannels()
    {
        var pixels = new byte[96 * 54 * 4];
        for (var y = 0; y < 54; y++)
        for (var x = 0; x < 96; x++)
        {
            var i = (y * 96 + x) * 4;
            pixels[i] = (byte)((x + y) % 2 * 255);
            pixels[i + 3] = 255;
        }
        SpoilerBlur.Apply(pixels, 96, 54);
        for (var y = 16; y < 38; y++)
        for (var x = 16; x < 80; x++)
        {
            var i = (y * 96 + x) * 4;
            Assert.InRange(pixels[i], (byte)126, (byte)129);
            Assert.Equal(0, pixels[i + 1]);
            Assert.Equal(0, pixels[i + 2]);
            Assert.Equal(255, pixels[i + 3]);
        }
    }

    [Fact]
    public void RejectsFullSizeOrTruncatedInput()
    {
        Assert.Throws<ArgumentException>(() => SpoilerBlur.Apply(new byte[400], 100, 1));
        Assert.Throws<ArgumentException>(() => SpoilerBlur.Apply(new byte[3], 1, 1));
    }
}
