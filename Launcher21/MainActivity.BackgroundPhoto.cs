using Android.Graphics;
using Android.Views;
using Android.Widget;

namespace Launcher21;

public partial class MainActivity
{
    private ImageView? backgroundPhotoView;
    private string? backgroundPhotoPath;
    private string? backgroundPhotoLoadingKey;

    // Copy of the background photo shown directly below the startup cover screen, because
    // the cover is opaque (it hides the background animation) and would hide backgroundPhotoView.
    private ImageView? coverPhotoView;

    private void ShowPhotoBehindCover(Bitmap bitmap, float alpha)
    {
        try
        {
            if (!coverScreenVisible || AppLayout.AppStyle is null) return;
            var drawer = FindViewById<ViewGroup>(Resource.Id.drawerLayoutMain);
            var coverView = FindViewById<LinearLayout>(Resource.Id.LayoutMainLayoutCover);
            if (drawer is null || coverView is null) return;

            if (coverPhotoView is null)
            {
                coverPhotoView = new ImageView(this)
                {
                    LayoutParameters = new ViewGroup.LayoutParams(
                        ViewGroup.LayoutParams.MatchParent,
                        ViewGroup.LayoutParams.MatchParent)
                };
                coverPhotoView.SetScaleType(ImageView.ScaleType.CenterCrop);
                drawer.AddView(coverPhotoView, drawer.IndexOfChild(coverView));
            }

            coverPhotoView.SetBackgroundColor(AppLayout.AppStyle.ColorBackground);
            coverPhotoView.SetImageBitmap(bitmap);
            int targetAlpha = (int)Math.Round(Math.Clamp(alpha, 0f, 1f) * 255);
            coverPhotoView.ImageAlpha = 0;
            coverView.SetBackgroundColor(Android.Graphics.Color.Transparent);

            // Fade the photo in up to its configured transparency
            var fade = Android.Animation.ObjectAnimator.OfInt(coverPhotoView, "imageAlpha", 0, targetAlpha);
            if (fade is not null)
            {
                fade.SetDuration(600);
                fade.SetInterpolator(new Android.Views.Animations.DecelerateInterpolator());
                fade.Start();
            }
            else
            {
                coverPhotoView.ImageAlpha = targetAlpha;
            }
        }
        catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
    }

    private void RemovePhotoBehindCover()
    {
        try
        {
            if (coverPhotoView is null) return;
            coverPhotoView.SetImageDrawable(null); // bitmap is shared with backgroundPhotoView
            (coverPhotoView.Parent as ViewGroup)?.RemoveView(coverPhotoView);
            coverPhotoView.Dispose();
            coverPhotoView = null;
        }
        catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
    }

    // Completed once the background photo is shown (or none is configured) so the
    // startup cover can reveal the first page together with its background.
    private readonly TaskCompletionSource _backgroundPhotoReady = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Shows the configured background photo behind the main UI (or removes it).
    /// </summary>
    public void ApplyBackgroundPhoto()
    {
        try
        {
            var storage = AppLayout.storageUserSettings;
            var drawer = FindViewById<ViewGroup>(Resource.Id.drawerLayoutMain);
            if (storage is null || drawer is null)
                return;

            bool light = AppLayout.AppModeCurrent == AppLayout.AppModeValue.light;
            string suffix = light ? "Light" : "Dark";
            string path = BackgroundPhoto.GetPath(storage, light);
            float alpha = storage.Get(BackgroundPhoto.KeyAlpha + suffix, BackgroundPhoto.DefaultAlphaStep(light)) / 10f;

            if (!BackgroundPhoto.Exists(path))
            {
                if (backgroundPhotoView is not null)
                {
                    var oldBitmap = GetBitmap(backgroundPhotoView);
                    backgroundPhotoView.SetImageDrawable(null);
                    drawer.RemoveView(backgroundPhotoView);
                    backgroundPhotoView = null;
                    backgroundPhotoPath = null;
                    ReleaseBitmap(oldBitmap);
                }
                _backgroundPhotoReady.TrySetResult();
                return;
            }

            int widthPx = AppLayout.AppSize?.Width ?? Resources?.DisplayMetrics?.WidthPixels ?? 1080;
            int heightPx = AppLayout.AppSize?.Height ?? Resources?.DisplayMetrics?.HeightPixels ?? 1920;
            bool deviceLandscape = AppLayout.AppSize is { } appSize
                ? appSize.Orientation == Android.Content.Res.Orientation.Landscape
                : widthPx > heightPx;
            string cacheKey = path + (deviceLandscape ? "|L" : "|P");

            if (backgroundPhotoView is not null && backgroundPhotoPath == cacheKey)
            {
                backgroundPhotoView.Alpha = alpha;
                _backgroundPhotoReady.TrySetResult();
                return;
            }

            // Same photo is already being decoded (early start call + SetAppLayout)
            if (backgroundPhotoLoadingKey == cacheKey)
                return;
            backgroundPhotoLoadingKey = cacheKey;

            int size = Math.Max(widthPx, heightPx);
            Task.Run(() =>
            {
                var bitmap = BackgroundPhoto.Load(path, size, deviceLandscape);
                if (bitmap is null)
                {
                    RunOnUiThread(() => { if (backgroundPhotoLoadingKey == cacheKey) backgroundPhotoLoadingKey = null; });
                    _backgroundPhotoReady.TrySetResult();
                    return;
                }

                RunOnUiThread(() =>
                {
                    if (backgroundPhotoLoadingKey == cacheKey)
                        backgroundPhotoLoadingKey = null;

                    if (backgroundPhotoView is null)
                    {
                        backgroundPhotoView = new ImageView(this)
                        {
                            LayoutParameters = new ViewGroup.LayoutParams(
                                ViewGroup.LayoutParams.MatchParent,
                                ViewGroup.LayoutParams.MatchParent)
                        };
                        backgroundPhotoView.SetScaleType(ImageView.ScaleType.CenterCrop);
                        drawer.AddView(backgroundPhotoView, 0);
                    }
                    var oldBitmap = GetBitmap(backgroundPhotoView);
                    backgroundPhotoView.SetImageBitmap(bitmap);
                    backgroundPhotoView.Alpha = alpha;
                    backgroundPhotoPath = cacheKey;
                    if (oldBitmap is not null && oldBitmap.Handle != bitmap.Handle)
                        ReleaseBitmap(oldBitmap);
                    ShowPhotoBehindCover(bitmap, alpha);
                    _backgroundPhotoReady.TrySetResult();
                });
            });
        }
        catch (Exception ex)
        {
            _backgroundPhotoReady.TrySetResult();
            global::Launcher21.AppLog.Swallowed(ex);
        }
    }

    private static Bitmap? GetBitmap(ImageView view) =>
        (view.Drawable as Android.Graphics.Drawables.BitmapDrawable)?.Bitmap;

    private static void ReleaseBitmap(Bitmap? bitmap)
    {
        if (bitmap is null) return;
        try
        {
            if (!bitmap.IsRecycled) bitmap.Recycle();
            bitmap.Dispose();
        }
        catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
    }
}
