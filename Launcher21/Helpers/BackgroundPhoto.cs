using Android.Content;
using Android.Graphics;

namespace Launcher21;

/// <summary>
/// Helper for the optional background photo (stored per light/dark mode).
/// </summary>
public static class BackgroundPhoto
{
    public const string KeyPath = "LayoutBackgroundPhoto";
    public const string KeyAlpha = "LayoutBackgroundPhotoAlpha";
    public const int DefaultAlphaStepLight = 4;
    public const int DefaultAlphaStepDark = 3;
    private const string FilePrefix = "backgroundphoto_";
    private const string AssetPrefix = "asset:";

    /// <summary>Default photo opacity step for the given mode.</summary>
    public static int DefaultAlphaStep(bool light) => light ? DefaultAlphaStepLight : DefaultAlphaStepDark;

    /// <summary>Bundled default photo for the given mode (stored in Assets/Backgrounds).</summary>
    public static string DefaultPath(bool light) => AssetPrefix + (light ? "Backgrounds/BackgroundLight.jpg" : "Backgrounds/BackgroundDark.jpg");

    /// <summary>Configured photo path for the given mode; falls back to the bundled default.</summary>
    public static string GetPath(SimpleStorage storage, bool light) => storage.Get(KeyPath + (light ? "Light" : "Dark"), DefaultPath(light));

    public static bool Exists(string? path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        if (!path.StartsWith(AssetPrefix, StringComparison.Ordinal)) return System.IO.File.Exists(path);
        try
        {
            using var stream = Android.App.Application.Context.Assets?.Open(path[AssetPrefix.Length..]);
            return stream is not null;
        }
        catch { return false; }
    }

    private static System.IO.Stream? Open(string path) =>
        path.StartsWith(AssetPrefix, StringComparison.Ordinal)
            ? Android.App.Application.Context.Assets?.Open(path[AssetPrefix.Length..])
            : System.IO.File.OpenRead(path);

    /// <summary>Copies the picked image into the app directory and returns the local path.</summary>
    public static string? CopyFromUri(Context context, Android.Net.Uri source)
    {
        try
        {
            string? dir = context.GetExternalFilesDir(null)?.AbsolutePath ?? context.FilesDir?.AbsolutePath;
            if (dir is null) return null;
            string path = System.IO.Path.Combine(dir, $"{FilePrefix}{DateTime.Now:yyyyMMddHHmmssfff}.jpg");
            using var input = context.ContentResolver?.OpenInputStream(source);
            if (input is null) return null;
            using var output = System.IO.File.Create(path);
            input.CopyTo(output);
            return path;
        }
        catch (Exception ex)
        {
            global::Launcher21.AppLog.Swallowed(ex);
            return null;
        }
    }

    private static readonly HttpClient Http = new();

    /// <summary>Copies a local content URI or downloads an internet URL into the app directory.</summary>
    public static async Task<string?> CopyFromUriAsync(Context context, Android.Net.Uri source)
    {
        string? scheme = source.Scheme;
        if (scheme is not ("http" or "https"))
            return CopyFromUri(context, source);

        try
        {
            string? dir = context.GetExternalFilesDir(null)?.AbsolutePath ?? context.FilesDir?.AbsolutePath;
            if (dir is null) return null;
            string path = System.IO.Path.Combine(dir, $"{FilePrefix}{DateTime.Now:yyyyMMddHHmmssfff}.jpg");
            byte[] data = await Http.GetByteArrayAsync(source.ToString()!).ConfigureAwait(false);
            await System.IO.File.WriteAllBytesAsync(path, data).ConfigureAwait(false);
            return path;
        }
        catch (Exception ex)
        {
            global::Launcher21.AppLog.Swallowed(ex);
            return null;
        }
    }

    /// <summary>Decodes the image downsampled to roughly maxSize pixels on the longer edge.</summary>
    public static Bitmap? Load(string path, int maxSize, bool? deviceLandscape = null)
    {
        try
        {
            if (!Exists(path)) return null;
            bool isAsset = path.StartsWith(AssetPrefix, StringComparison.Ordinal);
            var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
            using (var boundsStream = Open(path))
                BitmapFactory.DecodeStream(boundsStream, null, bounds);
            int sample = 1;
            int longest = Math.Max(bounds.OutWidth, bounds.OutHeight);
            while (longest / (sample * 2) >= maxSize)
                sample *= 2;
            var options = new BitmapFactory.Options { InSampleSize = sample };
            Bitmap? bitmap;
            using (var stream = Open(path))
                bitmap = BitmapFactory.DecodeStream(stream, null, options);
            if (bitmap is null) return null;

            int degrees = 0;
            if (!isAsset)
            {
                try
                {
                    using var exif = new Android.Media.ExifInterface(path);
                    int orientation = exif.GetAttributeInt(Android.Media.ExifInterface.TagOrientation, 1);
                    degrees = orientation switch { 6 => 90, 3 => 180, 8 => 270, _ => 0 };
                }
                catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
            }

            // InSampleSize only reduces in powers of two; scale the rest exactly to maxSize.
            int decodedLongest = Math.Max(bitmap.Width, bitmap.Height);
            float scale = decodedLongest > maxSize ? (float)maxSize / decodedLongest : 1f;

            if (degrees == 0 && scale >= 1f) return bitmap;

            using var matrix = new Matrix();
            if (scale < 1f) matrix.PostScale(scale, scale);
            if (degrees != 0) matrix.PostRotate(degrees);
            var transformed = Bitmap.CreateBitmap(bitmap, 0, 0, bitmap.Width, bitmap.Height, matrix, true);
            if (transformed is not null && transformed.Handle != bitmap.Handle)
            {
                bitmap.Recycle();
                bitmap.Dispose();
                return transformed;
            }
            return bitmap;
        }
        catch (Exception ex)
        {
            global::Launcher21.AppLog.Swallowed(ex);
            return null;
        }
    }

    /// <summary>Deletes stored photos that are no longer referenced by any mode.</summary>
    public static void CleanupOrphans(Context context, SimpleStorage storage)
    {
        try
        {
            string? dir = context.GetExternalFilesDir(null)?.AbsolutePath ?? context.FilesDir?.AbsolutePath;
            if (dir is null || !System.IO.Directory.Exists(dir)) return;
            var used = new HashSet<string>
            {
                storage.Get(KeyPath + "Light", string.Empty),
                storage.Get(KeyPath + "Dark", string.Empty)
            };
            foreach (var file in System.IO.Directory.GetFiles(dir, FilePrefix + "*"))
            {
                if (!used.Contains(file))
                    System.IO.File.Delete(file);
            }
        }
        catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
    }
}
