using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;

namespace Launcher21.Helpers;

/// <summary>
/// Rasterizes app/launcher icons (typically <c>AdaptiveIconDrawable</c>) into a
/// small, fixed-size <see cref="BitmapDrawable"/> so we can hand the result to
/// <c>ImageView.SetImageDrawable(...)</c> without Android allocating a large
/// internal <c>mLayersBitmap</c> backing buffer on every draw.
///
/// Background:
/// Heap dumps showed multiple multi-MB bitmaps whose strongest reference was
/// <c>mLayersBitmap in AdaptiveIconDrawable</c>. The native size of that buffer
/// scales with the drawable's bounds, so a single 666x666 ARGB_8888 layer
/// bitmap already takes ~1.7 MB. A few launcher icons drawn in big tiles can
/// therefore dominate the process memory.
///
/// By rasterizing the icon once into a small bitmap and storing the resulting
/// <see cref="BitmapDrawable"/> instead of the original <c>AdaptiveIconDrawable</c>,
/// the system never has to materialize the layer buffer, and every consumer of
/// the cached drawable just blits a small bitmap.
/// </summary>
internal static class IconRasterizer
{
    private static int _targetSize = -1;

    /// <summary>
    /// Pixel size used for cached icon bitmaps. Defaults to
    /// <see cref="ActivityManager.LauncherLargeIconSize"/> (≈ 144–192 px on
    /// most devices) and falls back to 192 if the system value is unavailable.
    /// </summary>
    public static int TargetSize
    {
        get
        {
            if (_targetSize > 0) return _targetSize;
            try
            {
                var ctx = Android.App.Application.Context;
                if (ctx?.GetSystemService(Context.ActivityService) is ActivityManager am)
                {
                    int s = am.LauncherLargeIconSize;
                    if (s > 0) { _targetSize = s; return s; }
                }
            }
            catch (System.Exception) { }
            _targetSize = 192;
            return _targetSize;
        }
    }

    private const int MinAppIconSize = 96;
    private const string AppIconCacheFolder = "appicons";

    /// <summary>
    /// Pixel size for app grid icons, derived from the displayed icon area of a
    /// "large" app tile (icon = 7/12 of the tile height) and capped at <see cref="TargetSize"/>.
    /// </summary>
    public static int AppIconSize
    {
        get
        {
            try
            {
                if (AppLayout.AppSize is null || AppLayout.AppStyle is null) return TargetSize;
                var reference = AppDimension.GetReferenceRecyclerViewSize();
                var card = new CardSize(new Android.Util.Size(reference.Width, reference.Height), 50, 4);
                int estimate = (System.Math.Min(card.CardWidth, card.CardHeight) * 7) / 12;
                return System.Math.Clamp(estimate, MinAppIconSize, TargetSize);
            }
            catch (System.Exception)
            {
                return TargetSize;
            }
        }
    }

    private static string AppIconCachePath =>
        System.IO.Path.Combine(Android.App.Application.Context.CacheDir!.AbsolutePath, AppIconCacheFolder);

    private static string AppIconCacheFile(string packageName, long stamp, int size) =>
        System.IO.Path.Combine(AppIconCachePath, $"{packageName}_{stamp}_{size}.png");

    /// <summary>
    /// Returns the app icon from the disk cache (keyed by package, update time and size).
    /// On a cache miss the icon is loaded via <paramref name="loader"/>, rasterized and stored.
    /// </summary>
    public static Drawable? GetCachedAppIcon(string packageName, long stamp, int size, System.Func<Drawable?> loader)
    {
        string file = AppIconCacheFile(packageName, stamp, size);
        try
        {
            if (System.IO.File.Exists(file) && BitmapFactory.DecodeFile(file) is { } cached)
                return new BitmapDrawable(Android.App.Application.Context.Resources, cached);
        }
        catch (System.Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

        var raw = loader();
        if (raw is null) return null;
        var icon = Rasterize(raw, size);

        try
        {
            if (icon is BitmapDrawable bd && bd.Bitmap is { IsRecycled: false } bmp)
            {
                System.IO.Directory.CreateDirectory(AppIconCachePath);
                string tmp = file + ".tmp";
                using (var stream = new System.IO.FileStream(tmp, System.IO.FileMode.Create, System.IO.FileAccess.Write))
                    bmp.Compress(Bitmap.CompressFormat.Png!, 100, stream);
                System.IO.File.Move(tmp, file, true);
            }
        }
        catch (System.Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

        return icon;
    }

    /// <summary>
    /// Deletes cached icon files that do not belong to the given set of valid file names
    /// (uninstalled/updated apps or a changed icon size).
    /// </summary>
    public static void CleanupAppIconCache(System.Collections.Generic.IEnumerable<(string PackageName, long Stamp)> valid, int size)
    {
        try
        {
            if (!System.IO.Directory.Exists(AppIconCachePath)) return;
            var keep = new System.Collections.Generic.HashSet<string>(System.StringComparer.Ordinal);
            foreach (var (pkg, stamp) in valid)
                keep.Add(AppIconCacheFile(pkg, stamp, size));
            foreach (var f in System.IO.Directory.GetFiles(AppIconCachePath))
                if (!keep.Contains(f)) System.IO.File.Delete(f);
        }
        catch (System.Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Returns a small, draw-ready <see cref="Drawable"/> for the given icon.
    /// If <paramref name="source"/> is already a sufficiently small
    /// <see cref="BitmapDrawable"/> it is returned unchanged.
    /// </summary>
    /// <param name="source">Original drawable, e.g. from <c>PackageManager</c>.</param>
    /// <param name="sizeOverride">Optional override for the target edge size in px.</param>
    public static Drawable Rasterize(Drawable source, int? sizeOverride = null)
    {
        if (source is null) throw new System.ArgumentNullException(nameof(source));

        int target = sizeOverride is > 0 ? sizeOverride.Value : TargetSize;

        // Already a small bitmap? Keep it - rasterizing again would only add
        // a copy without saving any memory.
        if (source is BitmapDrawable bd && bd.Bitmap is { } existing && !existing.IsRecycled
            && existing.Width <= target && existing.Height <= target)
        {
            return source;
        }

        int w = source.IntrinsicWidth > 0 ? source.IntrinsicWidth : target;
        int h = source.IntrinsicHeight > 0 ? source.IntrinsicHeight : target;

        if (w > target || h > target)
        {
            float scale = (float)target / System.Math.Max(w, h);
            w = System.Math.Max(1, (int)(w * scale));
            h = System.Math.Max(1, (int)(h * scale));
        }

        Bitmap? bmp = null;
        try
        {
            bmp = Bitmap.CreateBitmap(w, h, Bitmap.Config.Argb8888!);
            if (bmp is null) return source;

            using var canvas = new Canvas(bmp);
            source.SetBounds(0, 0, w, h);
            source.Draw(canvas);

            var resources = Android.App.Application.Context?.Resources;
            return new BitmapDrawable(resources, bmp);
        }
        catch (System.Exception)
        {
            try { bmp?.Recycle(); } catch (System.Exception) { }
            return source;
        }
    }
}
