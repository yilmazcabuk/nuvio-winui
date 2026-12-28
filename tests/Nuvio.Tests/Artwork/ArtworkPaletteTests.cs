using Nuvio.Windows.Artwork;

namespace Nuvio.Tests.Artwork;

public sealed class ArtworkPaletteTests
{
    [Fact]
    public void EmptyTransparentDarkAndNeutralPixelsLeaveTheSurfaceUntinted()
    {
        Assert.Null(ArtworkPalette.FromBgra([]));
        Assert.Null(ArtworkPalette.FromBgra([
            0, 0, 255, 0,  250, 250, 235, 255,  32, 0, 0, 255,  110, 110, 110, 255
        ]));
        var thumbnail = new byte[40 * 26 * 4];
        thumbnail[0] = thumbnail[3] = 255;
        Assert.Null(ArtworkPalette.FromBgra(thumbnail));
    }

    [Fact]
    public void DominantTealAndBlueShadowsStaySeparateRegardlessOfPixelOrder()
    {
        byte[] sea = [96, 104, 28, 255];
        byte[] shadow = [55, 40, 8, 255];
        var colors = ArtworkPalette.FromBgra([.. sea, .. sea, .. shadow]);
        Assert.Equal(colors, ArtworkPalette.FromBgra([.. shadow, .. sea, .. sea]));
        var (teal, blue) = Assert.NotNull(colors);
        Assert.True(Green(teal) > Blue(teal) && Blue(teal) > Red(teal));
        Assert.True(Blue(blue) > Green(blue) && Green(blue) > Red(blue));
    }

    [Fact]
    public void SaturatedHighlightsSurviveLargerAreasOfDimArtwork()
    {
        byte[] sunset = [62, 116, 145, 255];
        byte[] shadow = [57, 35, 60, 255];
        var colors = ArtworkPalette.FromBgra([.. sunset, .. shadow, .. shadow, .. shadow]);
        var (gold, plum) = Assert.NotNull(colors);
        Assert.True(Red(gold) > Green(gold) && Green(gold) > Blue(gold));
        Assert.True(Red(plum) > Blue(plum) && Blue(plum) > Green(plum));
    }

    [Fact]
    public void RedsEitherSideOfZeroBlendIntoOneBoundedHue()
    {
        var colors = ArtworkPalette.FromBgra([0, 10, 255, 255, 10, 0, 255, 255]);
        var (primary, secondary) = Assert.NotNull(colors);
        Assert.Equal(primary, secondary);
        Assert.InRange(Red(primary), 164, 228);
        Assert.Equal(Blue(primary), Green(primary));
        Assert.InRange(Blue(primary), 35, 80);
    }

    [Fact]
    public void IncompletePixelsAreRejected() =>
        Assert.Throws<ArgumentException>(() => ArtworkPalette.FromBgra([1, 2, 3]));

    private static int Red(int rgb) => rgb >> 16;
    private static int Green(int rgb) => rgb >> 8 & 255;
    private static int Blue(int rgb) => rgb & 255;
}
