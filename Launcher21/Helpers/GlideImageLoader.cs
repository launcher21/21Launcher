using Android.Widget;
using Bumptech.Glide;
using Bumptech.Glide.Load.Resource.Drawable;
using Bumptech.Glide.Request;

namespace Launcher21.Helpers;

/// <summary>
/// Centralized Glide image-loading and cache-trimming helpers.
/// Drop-in replacement for the old FrescoMemory helper.
/// Glide handles downsampling, caching, and GIF decoding natively;
/// no initialization call is required in Application/Activity.
/// </summary>
internal static class GlideImageLoader
{
    /// <summary>
    /// Longest edge a decoded image may have. Cards on large tablets are well over 1300 px high;
    /// decoding photos at that size costs 7-13 MB per bitmap and exhausted the native heap after
    /// a day of feed updates. Above this limit the GPU upscales, which is not visible on a card.
    /// </summary>
    private const int MaxDecodeEdge = 1280;

    private static int _configured;

    /// <summary>Halves Glide's default memory cache and bitmap pool (sized for 2 + 4 screens of ARGB pixels).</summary>
    private static void EnsureConfigured(Android.Content.Context ctx)
    {
        if (Interlocked.Exchange(ref _configured, 1) != 0) return;
        try { Glide.Get(ctx).SetMemoryCategory(MemoryCategory.Low!); }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>Scales the requested decode size down proportionally so the longest edge stays within <see cref="MaxDecodeEdge"/>.</summary>
    private static void ClampTarget(ref int width, ref int height)
    {
        int longest = Math.Max(width, height);
        if (longest <= MaxDecodeEdge) return;
        double scale = (double)MaxDecodeEdge / longest;
        width = Math.Max(1, (int)Math.Round(width * scale));
        height = Math.Max(1, (int)Math.Round(height * scale));
    }

    /// <summary>
    /// Loads a remote image into an <see cref="ImageView"/> using Glide.
    /// targetWidth/targetHeight limit the decoded size (capped to <see cref="MaxDecodeEdge"/>);
    /// without them Glide sizes the bitmap to the view dimensions.
    /// With logoBackground, weak logo colors are adjusted to that color (see <see cref="LogoContrast"/>).
    /// </summary>
    public static void LoadImage(ImageView? view, string? url, int targetWidth = 0, int targetHeight = 0, int fallbackResId = 0, bool preferRgb565 = false, int? logoBackground = null)
    {
        if (view is null) return;

        if (string.IsNullOrWhiteSpace(url))
        {
            if (fallbackResId != 0) view.SetImageResource(fallbackResId);
            return;
        }

        try
        {
            var ctx = view.Context;
            if (ctx is null) return;
            EnsureConfigured(ctx);

            var glideUrl = new Bumptech.Glide.Load.Model.GlideUrl(url,
                new Bumptech.Glide.Load.Model.LazyHeaders.Builder()
                    .AddHeader("User-Agent", global::Launcher21.GraphicFunctions.ImageUserAgent)!
                    .Build());
            var request = Glide.With(view).Load(glideUrl);

            if (targetWidth > 0 && targetHeight > 0)
            {
                ClampTarget(ref targetWidth, ref targetHeight);
                request = request.Override(targetWidth, targetHeight);
            }

            if (fallbackResId != 0)
                request = request.Apply(new RequestOptions().Error(fallbackResId).Fallback(fallbackResId));

            if (preferRgb565)
                request = request.Apply(new RequestOptions().Format(Bumptech.Glide.Load.DecodeFormat.PreferRgb565));

            if (logoBackground is { } background)
                request = request.Apply(new RequestOptions().Transform(new LogoContrastTransformation(background)));

            request
                .Transition(DrawableTransitionOptions.WithCrossFade())
                .Into(view);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Loads a local content:// image (e.g. MediaStore photo) into an <see cref="ImageView"/> using Glide.
    /// Glide downsamples to the target size, applies EXIF orientation and reuses bitmaps via its pool.
    /// </summary>
    public static void LoadLocalImage(ImageView? view, Android.Net.Uri? uri, int targetWidth = 0, int targetHeight = 0, int fallbackResId = 0, Action? onLoadFailed = null, bool preferRgb565 = false)
    {
        if (view is null) return;

        if (uri is null)
        {
            if (fallbackResId != 0) view.SetImageResource(fallbackResId);
            return;
        }

        try
        {
            if (view.Context is { } ctx) EnsureConfigured(ctx);
            var request = Glide.With(view).Load(uri);

            if (targetWidth > 0 && targetHeight > 0)
            {
                ClampTarget(ref targetWidth, ref targetHeight);
                request = request.Override(targetWidth, targetHeight);
            }

            var options = new RequestOptions().CenterCrop();
            if (fallbackResId != 0)
                options = options.Placeholder(fallbackResId).Error(fallbackResId).Fallback(fallbackResId);

            if (preferRgb565)
                options = options.Format(Bumptech.Glide.Load.DecodeFormat.PreferRgb565);

            if (onLoadFailed is not null)
                request = request.Listener(new FailureListener(onLoadFailed));

            request.Apply(options).Into(view);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>Fits the logo into the target size and adjusts its colors to the background.</summary>
    private sealed class LogoContrastTransformation(int background) : Bumptech.Glide.Load.Resource.Bitmap.BitmapTransformation
    {
        private readonly string _key = $"launcher21.LogoContrast.1:{background:X8}";

        protected override Android.Graphics.Bitmap Transform(Bumptech.Glide.Load.Engine.BitmapRecycle.IBitmapPool pool,
            Android.Graphics.Bitmap toTransform, int outWidth, int outHeight)
        {
            var fitted = Bumptech.Glide.Load.Resource.Bitmap.TransformationUtils.FitCenter(pool, toTransform, outWidth, outHeight) ?? toTransform;
            return global::Launcher21.GraphicFunctions.AdjustLogoContrast(fitted, background);
        }

        public override void UpdateDiskCacheKey(Java.Security.MessageDigest messageDigest) =>
            messageDigest.Update(System.Text.Encoding.UTF8.GetBytes(_key));

        public override bool Equals(Java.Lang.Object? obj) => obj is LogoContrastTransformation other && other._key == _key;

        public override int GetHashCode() => background;
    }

    private sealed class FailureListener(Action onFailed) : Java.Lang.Object, IRequestListener
    {
        public bool OnLoadFailed(Bumptech.Glide.Load.Engine.GlideException? e, Java.Lang.Object? model, Bumptech.Glide.Request.Target.ITarget target, bool isFirstResource)
        {
            try { onFailed(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            return false;
        }

        public bool OnResourceReady(Java.Lang.Object resource, Java.Lang.Object model, Bumptech.Glide.Request.Target.ITarget? target, Bumptech.Glide.Load.DataSource dataSource, bool isFirstResource) => false;
    }

    /// <summary>
    /// Clears any pending Glide request and releases the image from the view.
    /// Equivalent to the old FrescoMemory.ClearMemoryCaches() for a single view.
    /// </summary>
    public static void ClearImage(ImageView? view)
    {
        if (view is null) return;
        try { Glide.With(view).Clear(view); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Trims Glide's memory caches. Call from Activity.OnTrimMemory / OnLowMemory.
    /// </summary>
    public static void OnTrimMemory(Android.Content.TrimMemory level)
    {
        try
        {
            var ctx = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity?.ApplicationContext;
            if (ctx is null) return;

            if (level >= Android.Content.TrimMemory.RunningLow ||
                level == Android.Content.TrimMemory.UiHidden ||
                level >= Android.Content.TrimMemory.Background)
            {
                Glide.Get(ctx).TrimMemory((int)level);
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Clears all Glide memory caches. Call from Activity.OnLowMemory.
    /// </summary>
    public static void ClearMemoryCaches()
    {
        try
        {
            var ctx = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity?.ApplicationContext;
            if (ctx is null) return;
            Glide.Get(ctx).ClearMemory();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }
}
