using Android.Graphics;
using Android.OS;
using Android.Provider;
using IOPath = System.IO.Path;
using SysEnvironment = System.Environment;

namespace Launcher21;

/// <summary>
/// Provides utility functions for bitmap and color manipulation in Android.
/// </summary>
internal static class GraphicFunctions
{
    private const string BitmapPoolFolderName = "bitmappool";
    private const int DefaultThumbnailSize = 500;
    private const int DefaultCompressionQuality = 100;
    private const int ColorLimit = 15;
    private const int MaxColorValue = 255;
    private const float ColorInterpolationFactor = 0.5f;
    private const string BitmapFileExtension = ".bmp";
    private const int HttpClientTimeoutSeconds = 30;
    private const int MaxPoolBitmapSize = 512;

    // Singleton HttpClient for efficient socket management.
    // A descriptive User-Agent is required by some image hosts (e.g. Wikimedia answers generic agents with 429).
    private static readonly HttpClient _httpClient = CreateHttpClient();

    internal const string ImageUserAgent = "Launcher21/1.0 (https://github.com/launcher21/21Launcher)";

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(HttpClientTimeoutSeconds) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", ImageUserAgent);
        return client;
    }

    /// <summary>
    /// Loads a bitmap from a content URI with optional thumbnail and scaling.
    /// </summary>
    public static Bitmap? GetBitmapFromFile(int imageId, Android.Net.Uri? contentUri, bool thumbnail = false, bool doScale = false, Android.Util.Size? size = null)
    {
        if (contentUri is null)
            return null;

        try
        {
            Android.Util.Size? target = doScale && size is not null && size.Width > 0 && size.Height > 0 ? size : null;

            Bitmap? bitmap = thumbnail 
                ? LoadThumbnail(imageId, contentUri, target) 
                : (target is not null ? LoadSampledBitmap(contentUri, target) : null) ?? LoadFullBitmap(contentUri);

            if (bitmap is not null && target is not null)
            {
                var scaled = BitmapScale(bitmap, target);
                if (scaled is not null && !ReferenceEquals(scaled, bitmap) && scaled.Handle != bitmap.Handle)
                {
                    bitmap.Recycle();
                    bitmap.Dispose();
                }
                return scaled;
            }

            return bitmap;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Downloads a bitmap from a URL with optional caching to bitmap pool.
    /// Synchronous wrapper for backward compatibility.
    /// </summary>
    public static Bitmap? GetBitmapFromUrl(string url, string fileName, bool doStore = true)
    {
        return GetBitmapFromUrlAsync(url, fileName, doStore).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Downloads a bitmap from a URL with optional caching to bitmap pool.
    /// </summary>
    public static async Task<Bitmap?> GetBitmapFromUrlAsync(string url, string fileName, bool doStore = true, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(fileName))
            return null;

        try
        {
            // Check cache first
            Bitmap? imageBitmap = LoadBitmapFromPool(fileName);
            if (imageBitmap is not null)
                return imageBitmap;

            // Download image using singleton HttpClient
            byte[] imageBytes = await _httpClient.GetByteArrayAsync(url, cancellationToken).ConfigureAwait(false);

            if (imageBytes is null || imageBytes.Length == 0)
                return null;

            imageBitmap = BitmapFactory.DecodeByteArray(imageBytes, 0, imageBytes.Length);

            // Fallback: try to extract PNG from ICO format (BitmapFactory doesn't support ICO)
            if (imageBitmap is null && imageBytes.Length > 6 &&
                imageBytes[0] == 0x00 && imageBytes[1] == 0x00 &&
                imageBytes[2] == 0x01 && imageBytes[3] == 0x00)
            {
                imageBitmap = TryDecodIco(imageBytes);
            }

            if (imageBitmap is not null && (imageBitmap.Width > MaxPoolBitmapSize || imageBitmap.Height > MaxPoolBitmapSize))
            {
                var scaled = BitmapScale(imageBitmap, new Android.Util.Size(MaxPoolBitmapSize, MaxPoolBitmapSize));
                if (scaled is not null && !ReferenceEquals(scaled, imageBitmap) && scaled.Handle != imageBitmap.Handle)
                {
                    imageBitmap.Recycle();
                    imageBitmap.Dispose();
                    imageBitmap = scaled;
                }
            }

            if (imageBitmap is not null && doStore)
            {
                SaveBitmapToPool(imageBitmap, fileName);
            }

            return imageBitmap;
        }
        catch (System.OperationCanceledException)
        {
            return null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Tries to extract the largest image from an ICO file.
    /// ICO files contain embedded PNG or BMP images that BitmapFactory can decode.
    /// </summary>
    private static Bitmap? TryDecodIco(byte[] icoBytes)
    {
        try
        {
            int imageCount = BitConverter.ToUInt16(icoBytes, 4);
            if (imageCount == 0 || icoBytes.Length < 6 + imageCount * 16)
                return null;

            // Find the largest image entry
            int bestIndex = -1;
            int bestSize = 0;
            for (int i = 0; i < imageCount; i++)
            {
                int offset = 6 + i * 16;
                int dataSize = BitConverter.ToInt32(icoBytes, offset + 8);
                if (dataSize > bestSize)
                {
                    bestSize = dataSize;
                    bestIndex = i;
                }
            }

            if (bestIndex < 0)
                return null;

            int entryOffset = 6 + bestIndex * 16;
            int imageDataSize = BitConverter.ToInt32(icoBytes, entryOffset + 8);
            int imageDataOffset = BitConverter.ToInt32(icoBytes, entryOffset + 12);

            if (imageDataOffset + imageDataSize > icoBytes.Length)
                return null;

            return BitmapFactory.DecodeByteArray(icoBytes, imageDataOffset, imageDataSize);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Scales a bitmap to fit within the specified size while maintaining aspect ratio.
    /// </summary>
    public static Bitmap? BitmapScale(Bitmap? bitmap, Android.Util.Size? size = null)
    {
        if (bitmap is null)
            return null;

        try
        {
            size ??= new Android.Util.Size(AppLayout.AppSize!.Width, AppLayout.AppSize.Height);

            if (size.Height <= 0 || size.Width <= 0)
                return bitmap;

            var (finalWidth, finalHeight) = CalculateScaledDimensions(
                bitmap.Width, 
                bitmap.Height, 
                size.Width, 
                size.Height);

            return Bitmap.CreateScaledBitmap(bitmap, finalWidth, finalHeight, true);
        }
        catch (Exception)
        {
            return bitmap;
        }
    }

    /// <summary>
    /// Returns the logo with weak colors lightened or darkened for the given background (see <see cref="Helpers.LogoContrast"/>),
    /// or the unchanged bitmap if it is readable already.
    /// </summary>
    public static Bitmap AdjustLogoContrast(Bitmap bitmap, int background)
    {
        try
        {
            if (!bitmap.HasAlpha) return bitmap;

            int width = bitmap.Width;
            int height = bitmap.Height;
            var pixels = new int[width * height];
            bitmap.GetPixels(pixels, 0, width, 0, 0, width, height);

            return Helpers.LogoContrast.Adjust(pixels, width, height, background)
                ? Bitmap.CreateBitmap(pixels, width, height, Bitmap.Config.Argb8888!) ?? bitmap
                : bitmap;
        }
        catch (Exception exSwallowed)
        {
            global::Launcher21.AppLog.Swallowed(exSwallowed);
            return bitmap;
        }
    }

    /// <summary>
    /// Sanitizes a filename by removing invalid characters.
    /// </summary>
    public static string GetSaveFileName(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return fileName;

        try
        {
            fileName = fileName.Trim().ToLowerInvariant();
            
            foreach (char c in IOPath.GetInvalidFileNameChars())
            {
                fileName = fileName.Replace(c, '-');
            }
            
            return fileName.Replace(' ', '_');
        }
        catch (Exception)
        {
            return fileName;
        }
    }

    /// <summary>
    /// Saves a bitmap to the application's bitmap pool directory.
    /// </summary>
    public static void SaveBitmapToPool(Bitmap? bitmap, string fileNameWithoutExtension)
    {
        if (bitmap is null || string.IsNullOrWhiteSpace(fileNameWithoutExtension))
            return;

        try
        {
            string poolPath = GetBitmapPoolPath();
            Directory.CreateDirectory(poolPath);

            string filePath = IOPath.Combine(poolPath, fileNameWithoutExtension + BitmapFileExtension);
            
            using var stream = new FileStream(filePath, FileMode.Create, FileAccess.Write);
            bitmap.Compress(Bitmap.CompressFormat.Png!, DefaultCompressionQuality, stream);
            stream.Flush();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Loads a bitmap from the application's bitmap pool directory.
    /// </summary>
    public static Bitmap? LoadBitmapFromPool(string fileNameWithoutExtension, int maxSize = 0)
    {
        if (string.IsNullOrWhiteSpace(fileNameWithoutExtension))
            return null;

        try
        {
            string poolPath = GetBitmapPoolPath();
            if (!Directory.Exists(poolPath))
                return null;

            string filePath = IOPath.Combine(poolPath, fileNameWithoutExtension + BitmapFileExtension);
            
            if (!File.Exists(filePath))
                return null;

            if (maxSize <= 0)
                return BitmapFactory.DecodeFile(filePath);

            var opts = new BitmapFactory.Options { InJustDecodeBounds = true };
            BitmapFactory.DecodeFile(filePath, opts);
            int sample = 1;
            while (opts.OutWidth / (sample * 2) >= maxSize && opts.OutHeight / (sample * 2) >= maxSize)
                sample *= 2;
            opts.InJustDecodeBounds = false;
            opts.InSampleSize = sample;
            return BitmapFactory.DecodeFile(filePath, opts);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Checks whether a bitmap exists in the application's bitmap pool directory.
    /// </summary>
    public static bool BitmapPoolContains(string fileNameWithoutExtension)
    {
        if (string.IsNullOrWhiteSpace(fileNameWithoutExtension))
            return false;
        try
        {
            return File.Exists(IOPath.Combine(GetBitmapPoolPath(), fileNameWithoutExtension + BitmapFileExtension));
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static void RemoveBitmapFromPool(string fileNameWithoutExtension)
    {
        if (string.IsNullOrWhiteSpace(fileNameWithoutExtension))
            return;

        try
        {
            string filePath = IOPath.Combine(GetBitmapPoolPath(), fileNameWithoutExtension + BitmapFileExtension);
            if (File.Exists(filePath))
                File.Delete(filePath);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Clears all cached bitmaps from the bitmap pool directory.
    /// </summary>
    public static void ClearBitmapPool()
    {
        try
        {
            string poolPath = GetBitmapPoolPath();
            if (!Directory.Exists(poolPath))
                return;

            var directory = new DirectoryInfo(poolPath);
            foreach (FileInfo file in directory.GetFiles())
            {
                file.Delete();
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Adjusts the brightness of a color by a correction factor.
    /// </summary>
    public static Color ChangeColorBrightness(Color color, float correctionFactor, bool ignoreLimit = true)
    {
        try
        {
            float red = color.R;
            float green = color.G;
            float blue = color.B;

            if (!ignoreLimit)
            {
                correctionFactor = AdjustCorrectionFactorForLimits(red, green, blue, correctionFactor);
            }

            (red, green, blue) = correctionFactor < 0
                ? ApplyDarkeningFactor(red, green, blue, correctionFactor)
                : ApplyBrighteningFactor(red, green, blue, correctionFactor);

            return new Color((int)red, (int)green, (int)blue, color.A);
        }
        catch (Exception)
        {
            return color;
        }
    }

    /// <summary>
    /// Interpolates between two colors.
    /// </summary>
    public static Color GetColorInterpolated(Color color1, Color color2)
    {
        try
        {
            var interpolator = new ColorInterpolator();
            var systemColor1 = System.Drawing.Color.FromArgb(color1.R, color1.G, color1.B);
            var systemColor2 = System.Drawing.Color.FromArgb(color2.R, color2.G, color2.B);
            
            System.Drawing.Color interpolated = interpolator.InterpolateBetween(
                systemColor1, 
                systemColor2, 
                ColorInterpolationFactor);

            return new Color(interpolated.R, interpolated.G, interpolated.B);
        }
        catch (Exception)
        {
            return color1;
        }
    }

    // Private helper methods

    private static Bitmap? LoadSampledBitmap(Android.Net.Uri contentUri, Android.Util.Size target)
    {
        try
        {
            var resolver = Android.App.Application.Context.ContentResolver!;
            var opts = new BitmapFactory.Options { InJustDecodeBounds = true };
            using (var s = resolver.OpenInputStream(contentUri))
                BitmapFactory.DecodeStream(s, null, opts);
            if (opts.OutWidth <= 0 || opts.OutHeight <= 0)
                return null;

            int sample = 1;
            while (opts.OutWidth / (sample * 2) >= target.Width && opts.OutHeight / (sample * 2) >= target.Height)
                sample *= 2;

            opts.InJustDecodeBounds = false;
            opts.InSampleSize = sample;
            Bitmap? bm;
            using (var s2 = resolver.OpenInputStream(contentUri))
                bm = BitmapFactory.DecodeStream(s2, null, opts);
            return ApplyExifOrientation(bm, contentUri);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Rotates/mirrors a bitmap decoded via BitmapFactory according to the EXIF orientation of the source.
    /// BitmapFactory ignores EXIF, ImageDecoder/ImageView.SetImageURI do not.
    /// </summary>
    public static Bitmap? ApplyExifOrientation(Bitmap? bitmap, Android.Net.Uri contentUri)
    {
        if (bitmap is null)
            return null;

        try
        {
            int orientation;
            using (var s = Android.App.Application.Context.ContentResolver!.OpenInputStream(contentUri))
            {
                if (s is null) return bitmap;
                using var exif = new Android.Media.ExifInterface(s);
                orientation = exif.GetAttributeInt(Android.Media.ExifInterface.TagOrientation, (int)Android.Media.Orientation.Normal);
            }

            using var matrix = new Matrix();
            switch ((Android.Media.Orientation)orientation)
            {
                case Android.Media.Orientation.Rotate90: matrix.PostRotate(90); break;
                case Android.Media.Orientation.Rotate180: matrix.PostRotate(180); break;
                case Android.Media.Orientation.Rotate270: matrix.PostRotate(270); break;
                case Android.Media.Orientation.FlipHorizontal: matrix.PostScale(-1, 1); break;
                case Android.Media.Orientation.FlipVertical: matrix.PostScale(1, -1); break;
                case Android.Media.Orientation.Transpose: matrix.PostRotate(90); matrix.PostScale(-1, 1); break;
                case Android.Media.Orientation.Transverse: matrix.PostRotate(270); matrix.PostScale(-1, 1); break;
                default: return bitmap;
            }

            var rotated = Bitmap.CreateBitmap(bitmap, 0, 0, bitmap.Width, bitmap.Height, matrix, true);
            if (rotated is not null && rotated.Handle != bitmap.Handle)
            {
                bitmap.Recycle();
                bitmap.Dispose();
                return rotated;
            }
            return bitmap;
        }
        catch (Exception)
        {
            return bitmap;
        }
    }

    private static Bitmap? LoadThumbnail(int imageId, Android.Net.Uri contentUri, Android.Util.Size? target = null)
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.Q)
        {
#pragma warning disable CA1422
            return MediaStore.Images.Thumbnails.GetThumbnail(
                Android.App.Application.Context.ContentResolver, 
                imageId, 
                ThumbnailKind.MiniKind, 
                null);
#pragma warning restore CA1422
        }

        var thumbnailSize = target ?? new Android.Util.Size(DefaultThumbnailSize, DefaultThumbnailSize);
        using var cancellationSignal = new CancellationSignal();
        return Android.App.Application.Context.ContentResolver!.LoadThumbnail(
            contentUri, 
            thumbnailSize, 
            cancellationSignal);
    }

    private static Bitmap? LoadFullBitmap(Android.Net.Uri contentUri)
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.Q)
        {
#pragma warning disable CA1422
            return MediaStore.Images.Media.GetBitmap(
                Android.App.Application.Context.ContentResolver, 
                contentUri);
#pragma warning restore CA1422
        }

        ImageDecoder.Source source = ImageDecoder.CreateSource(
            Android.App.Application.Context.ContentResolver!, 
            contentUri);
        return ImageDecoder.DecodeBitmap(source);
    }

    private static (int width, int height) CalculateScaledDimensions(
        int originalWidth, 
        int originalHeight, 
        int targetWidth, 
        int targetHeight)
    {
        float aspectRatio = (float)originalWidth / originalHeight;
        float targetRatio = (float)targetWidth / targetHeight;

        return targetRatio > aspectRatio
            ? ((int)(targetHeight * aspectRatio), targetHeight)
            : (targetWidth, (int)(targetWidth / aspectRatio));
    }

    private static float AdjustCorrectionFactorForLimits(float red, float green, float blue, float correctionFactor)
    {
        bool isTooLight = correctionFactor > 0 && 
                         red > MaxColorValue - ColorLimit && 
                         green > MaxColorValue - ColorLimit && 
                         blue > MaxColorValue - ColorLimit;

        bool isTooDark = correctionFactor < 0 && 
                        red < ColorLimit && 
                        green < ColorLimit && 
                        blue < ColorLimit;

        return (isTooLight || isTooDark) ? -correctionFactor : correctionFactor;
    }

    private static (float red, float green, float blue) ApplyDarkeningFactor(
        float red, 
        float green, 
        float blue, 
        float correctionFactor)
    {
        float factor = 1 + correctionFactor;
        return (red * factor, green * factor, blue * factor);
    }

    private static (float red, float green, float blue) ApplyBrighteningFactor(
        float red, 
        float green, 
        float blue, 
        float correctionFactor)
    {
        return (
            (MaxColorValue - red) * correctionFactor + red,
            (MaxColorValue - green) * correctionFactor + green,
            (MaxColorValue - blue) * correctionFactor + blue
        );
    }

    private static string GetBitmapPoolPath() =>
        IOPath.Combine(SysEnvironment.GetFolderPath(SysEnvironment.SpecialFolder.ApplicationData), BitmapPoolFolderName);
}
