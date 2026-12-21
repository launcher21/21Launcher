using Android.Animation;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Views;
using AndroidX.RecyclerView.Widget;
using Microsoft.Maui.ApplicationModel;

namespace Launcher21;

public static partial class AppLayout
{
    public static int DpToPixel(double dp)
    {
        try
        {
            return (int)(dp * Android.App.Application.Context?.Resources?.DisplayMetrics?.Density ?? 0);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    public static Android.Content.Res.Orientation GetCurrentAppOrientation()
    {
        try
        {
            int curHeight = 0;
            int curWidth = 0;

            if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
            {
                var metrics = Platform.CurrentActivity?.Window?.WindowManager?.CurrentWindowMetrics;
                if (metrics is not null)
                {
                    curHeight = metrics.Bounds.Height();
                    curWidth = metrics.Bounds.Width();
                }
            }
            else
            {
                // Legacy: Use DisplayMetrics for Android < 30
                var display = Platform.CurrentActivity?.WindowManager?.DefaultDisplay;
                var displayMetrics = new Android.Util.DisplayMetrics();
                display?.GetRealMetrics(displayMetrics);
                curHeight = displayMetrics?.HeightPixels ?? 0;
                curWidth = displayMetrics?.WidthPixels ?? 0;
            }

            if (curHeight == 0 || curWidth == 0)
                return Android.Content.Res.Orientation.Portrait;

            return curHeight > curWidth 
                ? Android.Content.Res.Orientation.Portrait 
                : Android.Content.Res.Orientation.Landscape;
        }
        catch (Exception)
        {
            return Android.Content.Res.Orientation.Portrait;
        }
    }

    public static bool IsViewNearlySquare(double viewWidth, double viewHeight)
    {
        try
        {
            const double squareThreshold = 0.9;
            double aspectRatio = viewWidth / viewHeight;
            
            return Math.Abs(aspectRatio) >= squareThreshold && 
                   Math.Abs(aspectRatio) < (2 - squareThreshold);
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static Bitmap? GetBitmapFromVectorDrawable(Drawable drawable, int maxSize = 512)
    {
        try
        {
            int w = drawable.IntrinsicWidth > 0 ? drawable.IntrinsicWidth : maxSize;
            int h = drawable.IntrinsicHeight > 0 ? drawable.IntrinsicHeight : maxSize;
            if (maxSize > 0 && (w > maxSize || h > maxSize))
            {
                float scale = (float)maxSize / Math.Max(w, h);
                w = Math.Max(1, (int)(w * scale));
                h = Math.Max(1, (int)(h * scale));
            }

            var bitmap = Bitmap.CreateBitmap(w, h, Bitmap.Config.Argb8888!);

            using var canvas = new Canvas(bitmap);
            drawable.SetBounds(0, 0, canvas.Width, canvas.Height);
            drawable.Draw(canvas);

            return bitmap;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static System.Drawing.Size GetCardMatrix(
        Android.Content.Res.Orientation orientation, 
        int matrixNumber, 
        bool squareMatrix = false)
    {
        try
        {
            if (orientation == Android.Content.Res.Orientation.Undefined)
            {
                orientation = Android.App.Application.Context?.Resources?.Configuration?.Orientation 
                    ?? Android.Content.Res.Orientation.Portrait;
            }

            if (squareMatrix)
            {
                return GetSquareMatrix(matrixNumber);
            }

            return orientation == Android.Content.Res.Orientation.Portrait
                ? GetPortraitMatrix(matrixNumber)
                : GetLandscapeMatrix(matrixNumber);
        }
        catch (Exception)
        {
            return new System.Drawing.Size(matrixNumber, matrixNumber);
        }
    }

    private static System.Drawing.Size GetSquareMatrix(int matrixNumber) => matrixNumber switch
    {
        1 => new(1, 1),
        2 => GetCurrentAppOrientation() == Android.Content.Res.Orientation.Portrait 
            ? new(1, 2) 
            : new(2, 1),
        3 => new(2, 2),
        4 => new(3, 3),
        5 => new(4, 4),
        6 => new(5, 5),
        7 => new(6, 6),
        8 => new(7, 7),
        9 => new(8, 8),
        _ => new(matrixNumber, matrixNumber)
    };

    private static System.Drawing.Size GetPortraitMatrix(int matrixNumber) => matrixNumber switch
    {
        1 => new(1, 1),
        2 => new(1, 2),
        3 => new(2, 4),
        4 => new(3, 6),
        5 => new(4, 8),
        6 => new(5, 10),
        7 => new(6, 12),
        8 => new(7, 14),
        9 => new(8, 16),
        _ => new(matrixNumber, matrixNumber * 2)
    };

    private static System.Drawing.Size GetLandscapeMatrix(int matrixNumber) => matrixNumber switch
    {
        1 => new(1, 1),
        2 => new(2, 1),
        3 => new(4, 2),
        4 => new(6, 3),
        5 => new(8, 4),
        6 => new(10, 5),
        7 => new(12, 6),
        8 => new(14, 7),
        9 => new(16, 8),
        _ => new(matrixNumber * 2, matrixNumber)
    };

    public static int GetStatusBarHeight()
    {
        try
        {
            var context = Android.App.Application.Context;
            if (context?.Resources is null)
                return DpToPixel(38);

            int statusBarResId = context.Resources.GetIdentifier("status_bar_height", "dimen", "android");
            return statusBarResId > 0 
                ? context.Resources.GetDimensionPixelSize(statusBarResId) 
                : DpToPixel(38);
        }
        catch (Exception)
        {
            return DpToPixel(38);
        }
    }

    public static int GetNavigationBarHeight()
    {
        try
        {
            var context = Android.App.Application.Context;
            if (context?.Resources is null)
                return 0;

            int configId = context.Resources.GetIdentifier("config_showNavigationBar", "bool", "android");
            if (configId <= 0 || !context.Resources.GetBoolean(configId))
                return 0;

            int navBarResId = context.Resources.GetIdentifier("navigation_bar_height", "dimen", "android");
            return navBarResId > 0 
                ? context.Resources.GetDimensionPixelSize(navBarResId) 
                : 0;
        }
        catch (Exception)
        {
            return DpToPixel(42);
        }
    }

    public static AppNavigationBarPosition GetNavigationBarPosition()
    {
        try
        {
            var context = Android.App.Application.Context;
            if (context?.Resources is null)
                return AppNavigationBarPosition.bottom;

            var visibleFrame = new Rect();
            var displayMetrics = context.Resources!.DisplayMetrics;

            int configId = context.Resources.GetIdentifier("config_showNavigationBar", "bool", "android");
            if (configId <= 0 || !context.Resources.GetBoolean(configId))
                return AppNavigationBarPosition.invisible;

            if (displayMetrics!.WidthPixels == visibleFrame.Right)
                return AppNavigationBarPosition.bottom;
            
            if (displayMetrics.HeightPixels == visibleFrame.Bottom)
                return AppNavigationBarPosition.side;

            return AppNavigationBarPosition.bottom;
        }
        catch (Exception)
        {
            return AppNavigationBarPosition.bottom;
        }
    }

    public static void RecyclerViewRemoveItemDecorations(RecyclerView recyclerView)
    {
        try
        {
            if (recyclerView is null)
                return;

            for (int i = recyclerView.ItemDecorationCount - 1; i >= 0; i--)
            {
                recyclerView.RemoveItemDecorationAt(i);
            }
        }
        catch (Exception)
        {
            // Consider logging the exception
        }
    }

    public static void AnimateClickedView(View clickedObject)
    {
        try
        {
            if (clickedObject is null)
                return;

            var scaleDownAnimation = new AnimatorSet();
            var scaleYDown = ObjectAnimator.OfFloat(clickedObject, "scaleY", 1f, 0.75f);
            var scaleXDown = ObjectAnimator.OfFloat(clickedObject, "scaleX", 1f, 0.75f);

            scaleDownAnimation.PlayTogether(scaleXDown!, scaleYDown!);
            scaleDownAnimation.SetDuration(100);

            scaleDownAnimation.AnimationEnd += (sender, e) =>
            {
                scaleDownAnimation.Dispose();

                var scaleUpAnimation = new AnimatorSet();
                var scaleYUp = ObjectAnimator.OfFloat(clickedObject, "scaleY", 0.75f, 1f);
                var scaleXUp = ObjectAnimator.OfFloat(clickedObject, "scaleX", 0.75f, 1f);

                scaleUpAnimation.PlayTogether(scaleXUp!, scaleYUp!);
                scaleUpAnimation.SetDuration(100);
                scaleUpAnimation.AnimationEnd += (s2, e2) => scaleUpAnimation.Dispose();
                scaleUpAnimation.Start();
            };

            scaleDownAnimation.Start();
        }
        catch (Exception)
        {
            // Consider logging the exception
        }
    }

    private static bool IsNumeric(string? sValue) => 
        !string.IsNullOrEmpty(sValue) && float.TryParse(sValue, out _);

    private static string NullToString(object? value) => value?.ToString() ?? string.Empty;
}
