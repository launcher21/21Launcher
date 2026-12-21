using Android.Graphics;
using Android.OS;
using Android.Views;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Devices;

namespace Launcher21;

public class AppDimension
{
    public int Height { get; init; } = 2340;
    public int Width { get; init; } = 1024;
    public Android.Content.Res.Orientation Orientation { get; init; } = Android.Content.Res.Orientation.Portrait;
    public int ScreenHeight { get; init; } = 2340;
    public int ScreenWidth { get; init; } = 1024;
    public int Diagonal { get; init; } = 2554;
    public int LayoutBaseSize { get; init; } = 5;
    public bool IsFullScreen { get; init; } = true;
    public bool IsMultiWindowMode { get; init; }
    public bool IsDesktopMode { get; init; }
    public Rect AppsLaunchRect { get; set; } = new(0, 0, 300, 300);
    public bool IsTablet { get; init; }

    public enum PopUpDialogSize { NoSize, Small, SmallSquare, Medium, MediumSquare, Large }

    public AppDimension(bool appIsInMultiWindowMode = false)
    {
        try
        {
            IsMultiWindowMode = appIsInMultiWindowMode;

            // Get current window metrics
            if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
            {
                var metrics = Platform.CurrentActivity?.Window?.WindowManager?.CurrentWindowMetrics;
                if (metrics is not null)
                {
                    Height = metrics.Bounds.Height();
                    Width = metrics.Bounds.Width();
                }
            }
            else
            {
                // Legacy: Use DisplayMetrics for Android < 30
                var display = Platform.CurrentActivity?.WindowManager?.DefaultDisplay;
                var displayMetrics = new Android.Util.DisplayMetrics();
                display?.GetRealMetrics(displayMetrics);
                Height = displayMetrics?.HeightPixels ?? 0;
                Width = displayMetrics?.WidthPixels ?? 0;
            }

            ScreenHeight = (int)DeviceDisplay.MainDisplayInfo.Height;
            ScreenWidth = (int)DeviceDisplay.MainDisplayInfo.Width;

            Orientation = Height > Width 
                ? Android.Content.Res.Orientation.Portrait 
                : Android.Content.Res.Orientation.Landscape;

            IsDesktopMode = appIsInMultiWindowMode && GetIsDesktopMode();
            Diagonal = CalculateDiagonal(appIsInMultiWindowMode);
            LayoutBaseSize = Diagonal / 100;

            IsFullScreen = !appIsInMultiWindowMode && !IsDesktopMode && Height >= ScreenHeight && Width >= ScreenWidth;
            IsTablet = GetIsTablet();
        }
        catch (Exception)
        {
            // Consider logging the exception
        }
    }

    private int CalculateDiagonal(bool isMultiWindow)
    {
        // In desktop/freeform mode the window has an arbitrary size independent of the screen,
        // so use the actual window dimensions directly.
        // In split-screen multi-window mode the window is typically a fixed fraction of the screen,
        // so use a scaled screen diagonal as approximation.
        if (isMultiWindow && !IsDesktopMode)
        {
            var diagonal = Math.Sqrt(Math.Pow(ScreenHeight, 2) + Math.Pow(ScreenWidth, 2));
            return (int)(diagonal * 0.9);
        }

        return (int)Math.Sqrt(Math.Pow(Height, 2) + Math.Pow(Width, 2));
    }

    public static bool GetIsDesktopMode()
    {
        try
        {
            var uiModeManager = Android.App.Application.Context
                ?.GetSystemService(Android.Content.Context.UiModeService)
                as Android.App.UiModeManager;
            return uiModeManager?.CurrentModeType == Android.Content.Res.UiMode.TypeDesk;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static bool GetIsTablet()
    {
        try
        {
            var displayMetrics = Android.App.Application.Context?.Resources?.DisplayMetrics;
            if (displayMetrics is null)
                return false;

            var screenWidth = displayMetrics.WidthPixels / displayMetrics.Xdpi;
            var screenHeight = displayMetrics.HeightPixels / displayMetrics.Ydpi;
            var diagonalInches = Math.Sqrt(Math.Pow(screenWidth, 2) + Math.Pow(screenHeight, 2));

            // Tablet devices have a screen size greater than or equal to 7 inches
            return diagonalInches >= 7;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public System.Drawing.Size PopUpWindowGetSize(PopUpDialogSize popUpSize = PopUpDialogSize.Large)
    {
        try
        {
            var size = GetBaseSizeForPopUp(popUpSize);

            if (AppLayout.AppsLaunchMode == AppLayout.AppsLaunchModes.Inside)
            {
                size = Orientation == Android.Content.Res.Orientation.Portrait
                    ? size with { Height = size.Height / 2 }
                    : size with { Width = size.Width / 2 };
            }

            return size;
        }
        catch (Exception)
        {
            return GetDefaultPopUpSize();
        }
    }

    private System.Drawing.Size GetBaseSizeForPopUp(PopUpDialogSize popUpSize)
    {
        var isPortrait = Orientation == Android.Content.Res.Orientation.Portrait;

        return (popUpSize, isPortrait) switch
        {
            (PopUpDialogSize.Small, true) => new System.Drawing.Size(Width * 8 / 10, Height * 5 / 10),
            (PopUpDialogSize.Medium, true) => new System.Drawing.Size(Width * 9 / 10, Height * 7 / 10),
            (PopUpDialogSize.Large, true) => IsTablet ? new System.Drawing.Size(Width * 9 / 10, Height * 9 / 10) : new System.Drawing.Size(Width * 95 / 100, Height * 95 / 100),

            (PopUpDialogSize.Small, false) => new System.Drawing.Size(Width * 5 / 10, Height * 6 / 10),
            (PopUpDialogSize.Medium, false) => new System.Drawing.Size(Width * 7 / 10, Height * 7 / 10),
            (PopUpDialogSize.Large, false) => IsTablet ? new System.Drawing.Size(Width * 9 / 10, Height * 9 / 10) : new System.Drawing.Size(Width * 95 / 100, Height * 95 / 100),

            (PopUpDialogSize.SmallSquare, _) => new System.Drawing.Size(Math.Min(Width, Height) * 8 / 10, Math.Min(Width, Height) * 8 / 10),
            (PopUpDialogSize.MediumSquare, _) => new System.Drawing.Size(Math.Min(Width, Height) * 9 / 10, Math.Min(Width, Height) * 9 / 10),

            _ => GetDefaultPopUpSize()
        };
    }

    private System.Drawing.Size GetDefaultPopUpSize() => new(Width * 9 / 10, Height * 9 / 10);

    public static GravityFlags PopUpWindowGetGravity()
    {
        try
        {
            if (AppLayout.AppsLaunchMode == AppLayout.AppsLaunchModes.Inside)
            {
                return GravityFlags.CenterHorizontal | GravityFlags.CenterVertical;
            }

            return GravityFlags.Center;
        }
        catch (Exception)
        {
            return GravityFlags.Center;
        }
    }

    public static System.Drawing.Size GetReferenceRecyclerViewSize()
    {
        try
        {
            if (AppLayout.AppSize is null || AppLayout.AppStyle is null)
                return new System.Drawing.Size(900, 1600);

            int margins = (2 * AppLayout.GetOuterMargin()) + (2 * AppLayout.AppStyle.ModuleMargin);
            int refWidth = AppLayout.AppSize.Width - margins;
            int refHeight = AppLayout.AppSize.Height - margins;

            return new System.Drawing.Size(
                Math.Max(refWidth, 100),
                Math.Max(refHeight, 100));
        }
        catch (Exception)
        {
            return new System.Drawing.Size(900, 1600);
        }
    }
}
