namespace Launcher21.Helpers;

/// <summary>
/// Makes logos readable on the tile color: areas that hardly stand out are lightened or darkened until they do,
/// keeping their hue. Works on ARGB pixels without Android types, so that it can be unit tested.
/// </summary>
internal static class LogoContrast
{
    /// <summary>Contrast ratio at which a color stands out by its brightness alone.</summary>
    private const double TargetContrast = 4.0;

    /// <summary>Visual distance (brightness and color) every logo color should have from the background.</summary>
    private const double TargetDistance = 0.32;

    /// <summary>Logos with fewer transparent pixels bring their own background (e.g. covers).</summary>
    private const double MinTransparentShare = 0.02;

    /// <summary>
    /// Areas with at least this share of their outline next to readable logo colors are left alone,
    /// e.g. dark text on a light label or a dark badge with white text.
    /// </summary>
    private const double MaxReadableNeighborShare = 0.35;

    private const int MinVisibleAlpha = 16;
    private const int SearchSteps = 12;

    private const byte Outside = 0;
    private const byte Readable = 1;
    private const byte Weak = 2;
    private const byte Visited = 3;

    private static readonly double[] LinearChannel = CreateLinearChannel();

    /// <summary>
    /// Adjusts the pixels in place.
    /// </summary>
    /// <param name="pixels">Non-premultiplied ARGB pixels, row by row.</param>
    /// <param name="width">Width of the image.</param>
    /// <param name="height">Height of the image.</param>
    /// <param name="background">Color behind the logo, its alpha is ignored.</param>
    /// <returns>True if at least one pixel was changed.</returns>
    public static bool Adjust(int[] pixels, int width, int height, int background)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        if (width <= 0 || height <= 0 || pixels.Length < width * height) return false;

        int count = width * height;
        var back = LogoColor.FromRgb(background);
        var classes = new byte[count];
        var isWeakColor = new Dictionary<int, bool>();
        int transparent = 0;
        bool hasWeak = false;

        for (int i = 0; i < count; i++)
        {
            if (Alpha(pixels[i]) <= MinVisibleAlpha)
            {
                transparent++;
                continue;
            }

            int rgb = pixels[i] & 0xFFFFFF;
            if (!isWeakColor.TryGetValue(rgb, out bool weak))
                isWeakColor[rgb] = weak = LogoColor.FromRgb(rgb).DistanceTo(back) < TargetDistance;

            classes[i] = weak ? Weak : Readable;
            hasWeak |= weak;
        }

        if (!hasWeak || transparent < count * MinTransparentShare) return false;

        bool canLighten = ContrastRatio(1.0, back.Luminance) >= TargetContrast;
        bool canDarken = ContrastRatio(0.0, back.Luminance) >= TargetContrast;
        var lightened = new Dictionary<int, int>();
        var darkened = new Dictionary<int, int>();
        var area = new List<int>();
        bool changed = false;

        for (int start = 0; start < count; start++)
        {
            if (classes[start] != Weak) continue;

            double readableShare = CollectArea(classes, width, height, start, area);
            if (readableShare >= MaxReadableNeighborShare) continue;

            // Where both directions are possible, the area keeps its character (darker or lighter than the background)
            bool lighten = canLighten && (!canDarken || AverageLuminance(pixels, area) >= back.Luminance);
            var cache = lighten ? lightened : darkened;

            foreach (int i in area)
            {
                int rgb = pixels[i] & 0xFFFFFF;
                if (!cache.TryGetValue(rgb, out int adjusted))
                    cache[rgb] = adjusted = Shift(rgb, back, lighten);
                pixels[i] = (pixels[i] & unchecked((int)0xFF000000)) | adjusted;
            }
            changed = true;
        }

        return changed;
    }

    /// <summary>
    /// Collects the connected weak pixels and returns how much of their outline touches readable logo colors.
    /// </summary>
    private static double CollectArea(byte[] classes, int width, int height, int start, List<int> area)
    {
        area.Clear();
        area.Add(start);
        classes[start] = Visited;
        int readable = 0;
        int outside = 0;

        for (int next = 0; next < area.Count; next++)
        {
            int index = area[next];
            int x = index % width;
            int y = index / width;

            Check(x > 0, index - 1);
            Check(x < width - 1, index + 1);
            Check(y > 0, index - width);
            Check(y < height - 1, index + width);
        }

        return readable == 0 ? 0 : readable / (double)(readable + outside);

        void Check(bool isInside, int neighbor)
        {
            switch (isInside ? classes[neighbor] : Outside)
            {
                case Outside:
                    outside++;
                    break;
                case Readable:
                    readable++;
                    break;
                case Weak:
                    classes[neighbor] = Visited;
                    area.Add(neighbor);
                    break;
            }
        }
    }

    private static double AverageLuminance(int[] pixels, List<int> area)
    {
        double sum = 0;
        foreach (int i in area) sum += Luminance(pixels[i]);
        return sum / area.Count;
    }

    /// <summary>
    /// Changes the lightness just as far as needed. Colors close to the target change only slightly,
    /// so gradients stay smooth.
    /// </summary>
    private static int Shift(int rgb, LogoColor background, bool lighten)
    {
        var color = LogoColor.FromRgb(rgb);
        double near = lighten ? Math.Max(color.L, background.L) : Math.Min(color.L, background.L);
        double far = lighten ? 1.0 : 0.0;
        int result = lighten ? 0xFFFFFF : 0x000000;

        for (int step = 0; step < SearchSteps; step++)
        {
            double middle = (near + far) / 2;
            int candidate = color.ToRgb(middle);
            if (LogoColor.FromRgb(candidate).DistanceTo(background) >= TargetDistance)
            {
                far = middle;
                result = candidate;
            }
            else
            {
                near = middle;
            }
        }

        return result;
    }

    private static int Alpha(int color) => (color >> 24) & 0xFF;

    private static double Luminance(int rgb) =>
        0.2126 * LinearChannel[(rgb >> 16) & 0xFF] + 0.7152 * LinearChannel[(rgb >> 8) & 0xFF] + 0.0722 * LinearChannel[rgb & 0xFF];

    private static double ContrastRatio(double first, double second) =>
        (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);

    private static double[] CreateLinearChannel()
    {
        var table = new double[256];
        for (int i = 0; i < table.Length; i++)
        {
            double c = i / 255.0;
            table[i] = c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return table;
    }

    /// <summary>Color in the OKLab color space, in which the lightness can be changed without shifting the hue.</summary>
    private readonly record struct LogoColor(double L, double A, double B, double Luminance)
    {
        private const double GamutTolerance = 0.001;

        public static LogoColor FromRgb(int rgb)
        {
            double r = LinearChannel[(rgb >> 16) & 0xFF];
            double g = LinearChannel[(rgb >> 8) & 0xFF];
            double b = LinearChannel[rgb & 0xFF];

            double l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
            double m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
            double s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);

            return new LogoColor(
                0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s,
                1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s,
                0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s,
                LogoContrast.Luminance(rgb));
        }

        /// <summary>Brightness contrast and color difference combined, so red on blue counts as readable.</summary>
        public double DistanceTo(LogoColor other)
        {
            double brightness = Math.Log(ContrastRatio(Luminance, other.Luminance)) / Math.Log(TargetContrast) * TargetDistance;
            double a = A - other.A;
            double b = B - other.B;
            return Math.Sqrt(brightness * brightness + a * a + b * b);
        }

        /// <summary>Returns the color with another lightness, less saturated only if it could not be displayed otherwise.</summary>
        public int ToRgb(double lightness)
        {
            for (int saturation = 20; saturation > 0; saturation--)
            {
                if (TryToRgb(lightness, A * saturation / 20, B * saturation / 20, out int rgb)) return rgb;
            }

            TryToRgb(lightness, 0, 0, out int gray);
            return gray;
        }

        private static bool TryToRgb(double lightness, double a, double b, out int rgb)
        {
            double l = Math.Pow(lightness + 0.3963377774 * a + 0.2158037573 * b, 3);
            double m = Math.Pow(lightness - 0.1055613458 * a - 0.0638541728 * b, 3);
            double s = Math.Pow(lightness - 0.0894841775 * a - 1.2914855480 * b, 3);

            double red = 4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s;
            double green = -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s;
            double blue = -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s;

            rgb = (ToByte(red) << 16) | (ToByte(green) << 8) | ToByte(blue);
            return IsDisplayable(red) && IsDisplayable(green) && IsDisplayable(blue);
        }

        private static bool IsDisplayable(double channel) => channel >= -GamutTolerance && channel <= 1 + GamutTolerance;

        private static int ToByte(double linear)
        {
            double c = Math.Clamp(linear, 0, 1);
            c = c <= 0.0031308 ? c * 12.92 : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055;
            return (int)Math.Round(c * 255);
        }
    }
}
