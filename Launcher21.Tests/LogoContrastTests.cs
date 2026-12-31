using Launcher21.Helpers;

namespace Launcher21.Tests;

public class LogoContrastTests
{
    private const int Size = 40;
    private const int DarkBlueTile = 0x0E3F66;
    private const int LightTile = 0xF2F2F2;
    private const int White = 0xFFFFFF;

    [Theory]
    [InlineData(0x0C2C84)] // NDR
    [InlineData(0x001A4B)] // Das Erste
    [InlineData(0x0A6EB4)] // MDR
    [InlineData(0x000000)] // "sat" of 3sat
    public void WeakColorsAreLightenedOnDarkTile(int color)
    {
        var pixels = Logo((10, 10, 20, 20, color));

        Assert.True(LogoContrast.Adjust(pixels, Size, Size, DarkBlueTile));

        int adjusted = At(pixels, 20, 20);
        Assert.True(Contrast(adjusted, DarkBlueTile) >= 3.0, $"{adjusted:X6}: {Contrast(adjusted, DarkBlueTile):F2}");
        Assert.True(Luminance(adjusted) > Luminance(color));
    }

    [Theory]
    [InlineData(0xFFFFFF)]
    [InlineData(0xFFEB00)] // KiKA
    public void WeakColorsAreDarkenedOnLightTile(int color)
    {
        var pixels = Logo((10, 10, 20, 20, color));

        Assert.True(LogoContrast.Adjust(pixels, Size, Size, LightTile));

        int adjusted = At(pixels, 20, 20);
        Assert.True(Contrast(adjusted, LightTile) >= 2.0, $"{adjusted:X6}: {Contrast(adjusted, LightTile):F2}");
    }

    [Theory]
    [InlineData(0xE2001A)] // 3sat
    [InlineData(0xFFEB00)] // KiKA
    [InlineData(0xFA481C)] // ARTE
    [InlineData(0xFFFFFF)]
    public void ReadableColorsStayUnchanged(int color)
    {
        var pixels = Logo((10, 10, 20, 20, color));
        var original = (int[])pixels.Clone();

        Assert.False(LogoContrast.Adjust(pixels, Size, Size, DarkBlueTile));
        Assert.Equal(original, pixels);
    }

    [Fact]
    public void HueIsKept()
    {
        var pixels = Logo((10, 10, 20, 20, 0x001A4B));

        LogoContrast.Adjust(pixels, Size, Size, DarkBlueTile);

        int adjusted = At(pixels, 20, 20);
        Assert.True((adjusted & 0xFF) > ((adjusted >> 8) & 0xFF) && ((adjusted >> 8) & 0xFF) > ((adjusted >> 16) & 0xFF), $"{adjusted:X6}");
    }

    [Fact]
    public void OnlyTheWeakPartOfALogoChanges()
    {
        var pixels = Logo((4, 10, 14, 20, 0xE2001A), (24, 10, 8, 20, 0x111111));

        Assert.True(LogoContrast.Adjust(pixels, Size, Size, DarkBlueTile));
        Assert.Equal(0xE2001A, At(pixels, 10, 20));
        Assert.NotEqual(0x111111, At(pixels, 28, 20));
    }

    [Fact]
    public void DarkTextOnOwnLightLabelStaysUnchanged()
    {
        var pixels = Logo((5, 5, 30, 30, White), (12, 12, 4, 16, 0x001A4B), (22, 12, 4, 16, 0x001A4B));

        Assert.False(LogoContrast.Adjust(pixels, Size, Size, DarkBlueTile));
    }

    [Fact]
    public void WeakBadgeWithReadableTextStaysUnchanged()
    {
        var pixels = Logo((5, 5, 30, 30, 0x103A70),
            (9, 10, 4, 20, White), (17, 10, 4, 20, White), (25, 10, 4, 20, White));

        Assert.False(LogoContrast.Adjust(pixels, Size, Size, DarkBlueTile));
    }

    [Fact]
    public void ImageWithoutTransparencyStaysUnchanged()
    {
        var pixels = Logo((0, 0, Size, Size, 0x103A70));

        Assert.False(LogoContrast.Adjust(pixels, Size, Size, DarkBlueTile));
    }

    [Fact]
    public void AlphaIsKept()
    {
        var pixels = Logo((10, 10, 20, 20, 0x001A4B));
        pixels[10 * Size + 10] = (0x60 << 24) | 0x001A4B;
        var original = (int[])pixels.Clone();

        LogoContrast.Adjust(pixels, Size, Size, DarkBlueTile);

        for (int i = 0; i < pixels.Length; i++)
            Assert.Equal((original[i] >> 24) & 0xFF, (pixels[i] >> 24) & 0xFF);
        Assert.Equal(At(pixels, 20, 20), At(pixels, 10, 10));
    }

    [Fact]
    public void GradientStaysSmooth()
    {
        var pixels = new int[Size * Size];
        for (int x = 0; x < Size; x++)
        {
            int value = 90 + x * 4;
            for (int y = 10; y < 30; y++) pixels[y * Size + x] = unchecked((int)0xFF000000) | (value << 16) | (value << 8) | value;
        }

        Assert.True(LogoContrast.Adjust(pixels, Size, Size, DarkBlueTile));

        for (int x = 1; x < Size; x++)
        {
            int step = (At(pixels, x, 20) & 0xFF) - (At(pixels, x - 1, 20) & 0xFF);
            Assert.InRange(step, -2, 8);
        }
    }

    [Fact]
    public void EveryGrayTileCanBeHandled()
    {
        for (int gray = 0; gray <= 255; gray++)
        {
            int tile = (gray << 16) | (gray << 8) | gray;
            var pixels = Logo((10, 10, 20, 20, tile));

            Assert.True(LogoContrast.Adjust(pixels, Size, Size, tile));
            Assert.True(Contrast(At(pixels, 20, 20), tile) >= 3.8, $"{gray}");
        }
    }

    private static int[] Logo(params (int X, int Y, int Width, int Height, int Color)[] areas)
    {
        var pixels = new int[Size * Size];
        foreach (var area in areas)
            for (int y = area.Y; y < area.Y + area.Height; y++)
                for (int x = area.X; x < area.X + area.Width; x++)
                    pixels[y * Size + x] = unchecked((int)0xFF000000) | area.Color;
        return pixels;
    }

    private static int At(int[] pixels, int x, int y) => pixels[y * Size + x] & 0xFFFFFF;

    private static double Contrast(int first, int second)
    {
        double a = Luminance(first), b = Luminance(second);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private static double Luminance(int rgb)
    {
        static double Channel(int value)
        {
            double c = value / 255.0;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel((rgb >> 16) & 0xFF) + 0.7152 * Channel((rgb >> 8) & 0xFF) + 0.0722 * Channel(rgb & 0xFF);
    }
}
