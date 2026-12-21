using Android.Graphics;
using Android.OS;
using Android.Views;
using Microsoft.Maui.ApplicationModel;
using static Launcher21.AppLayout;

namespace Launcher21;

public class AppStyle
{
    /// <summary>
    /// Pre-warning proximity factor: how close (in %) a sensor value must be to its
    /// warning threshold before the orange "ToCheck" color is shown. Default = 10%.
    /// </summary>
    public const float ToCheckProximityFactor = 0.10f;

    // Constants for magic numbers
    private const float BrightnessDecreaseFactor = -0.3f;
    private const float BrightnessIncreaseFactor = 0.3f;
    private const float AccentBrightnessAdjustment = 0.5f;
    private const float AccentSecondaryAdjustment = 0.4f;
    private const float SubTextBrightnessDecrease = -0.3f;
    private const float SubTextBrightnessIncrease = 0.5f;
    
    private const int BaseMultiplierTwo = 2;
    private const int BaseMultiplierThree = 3;
    private const int BaseMultiplierFour = 4;
    private const int BaseMultiplierSix = 6;
    private const int BaseMultiplierEight = 8;
    private const int ModulePaddingMultiplier = 2;
    private const int CornerDivisor = 5;
    private const int CardMarginDivisor = 8;
    private const int ModuleMarginDivisor = 8;
    private const int AppsBorderDp = 5;
    private const int MinimalMarginBaseSize = 1;
    private const int MultiWindowMarginMultiplier = 2;
    private const int FallbackDpValue = 3;
    
    // Setting key constants
    private const string LayoutStyleLightKey = "LayoutStyleLight";
    private const string LayoutStyleDarkKey = "LayoutStyleDark";
    private const string LayoutBackgroundStyleLightKey = "LayoutBackgroundStyleLight";
    private const string LayoutBackgroundStyleDarkKey = "LayoutBackgroundStyleDark";
    private const string LayoutAccentColorLightKey = "LayoutAccentColorLight";
    private const string LayoutAccentColorDarkKey = "LayoutAccentColorDark";
    private const string LayoutFontColorLightKey = "LayoutFontColorLight";
    private const string LayoutFontColorDarkKey = "LayoutFontColorDark";
    private const string LayoutFontLightKey = "LayoutFontLight";
    private const string LayoutFontDarkKey = "LayoutFontDark";
    private const string LayoutMenuButtonShowLightKey = "LayoutMenuButtonShowLight";
    private const string LayoutMenuButtonShowDarkKey = "LayoutMenuButtonShowDark";
    private const string LayoutSystembarsHideLightKey = "LayoutSystembarsHideLight";
    private const string LayoutSystembarsHideDarkKey = "LayoutSystembarsHideDark";
    private const string LayoutSystembarsOverlayLightKey = "LayoutSystembarsOverlayLight";
    private const string LayoutSystembarsOverlayDarkKey = "LayoutSystembarsOverlayDark";
    private const string LayoutOuterMarginLightKey = "LayoutOuterMarginLight";
    private const string LayoutOuterMarginDarkKey = "LayoutOuterMarginDark";
    private const string LayoutCardShade3DLightKey = "LayoutCardShade3DLight";
    private const string LayoutCardShade3DDarkKey = "LayoutCardShade3DDark";
    private const string LayoutModuleShadowLightKey = "LayoutModuleShadowLight";
    private const string LayoutModuleShadowDarkKey = "LayoutModuleShadowDark";
    private const string LayoutRoundingLightKey = "LayoutRoundingLight";
    private const string LayoutRoundingDarkKey = "LayoutRoundingDark";
    private const string LayoutCardMarginLightKey = "LayoutCardMarginLight";
    private const string LayoutCardMarginDarkKey = "LayoutCardMarginDark";
    private const string LayoutModuleMarginLightKey = "LayoutModuleMarginLight";
    private const string LayoutModuleMarginDarkKey = "LayoutModuleMarginDark";
    private const string LayoutCardOpacityLightKey = "LayoutCardOpacityLight";
    private const string LayoutCardElevationLightKey = "LayoutCardElevationLight";
    private const string LayoutCardElevationDarkKey = "LayoutCardElevationDark";
    private const string LayoutCardBorderLightKey = "LayoutCardBorderLight";
    private const string LayoutCardBorderDarkKey = "LayoutCardBorderDark";
    private const string LayoutCardOpacityDarkKey = "LayoutCardOpacityDark";
    public const int DefaultCardOpacity = 10;
        
    // Default values
    private const string DefaultBackgroundStyleLight = "radialtopleftdark";
    private const string DefaultBackgroundStyleDark = "radialtopleftdark";
    private const string DefaultAccentColorLight = "fuchsia";
    private const string DefaultAccentColorDark = "cyan";
    private const string DefaultFontColorLight = "black80";
    private const string DefaultFontColorDark = "white100";
    private const int DefaultRounding = 5;
    private const int DefaultCardMargin = 5;
    private const int DefaultModuleMargin = 25;
        
    // Color constants
    private const string ColorWarningHex = "#C00000";
    private const string ColorToCheckHex = "#F0980D";
    private const string ColorPerfectHex = "#1EE557";
    private const string ColorWhiteHex = "#ffffff";
    private const string ColorLightButtonHex = "#263d3d3d";
    private const string ColorLightButtonDisabledHex = "#15808080";
    private const string ColorLightSettingsBackgroundHex = "#ced4da";
    private const string ColorDarkButtonHex = "#40e1e1e1";
    private const string ColorDarkButtonDisabledHex = "#40404040";
    private const string ColorDarkSettingsBackgroundHex = "#6c757d";
    private const string ColorLightCardShadowHex = "#10000000";
    private const string ColorDarkCardShadowHex = "#20ffffff";

    // Properties
    public int AppTopTabBarHeight { get; set; }
    public int AppBottomNavBarHeight { get; set; }
    public int AppBarsSideMargin { get; set; }
    public int StyleID { get; set; }
    public string StyleName { get; set; } = string.Empty;
    public AppLayout.AppModeValue StyleMode { get; set; }
    public AppBackgroundStyle StyleBackground { get; set; } = AppBackgroundStyle.singlecolor;
    public Color ColorBackground { get; set; }
    public Color ColorBackgroundAlternativ { get; set; }
    public Color ColorAccent { get; set; }
    public Color ColorAccentAlternativ { get; set; }
    public Color ColorAccentAlternativTwo { get; set; }
    public Color ColorAccentText { get; set; }
    public Color ColorText { get; set; }
    public Color ColorSubText { get; set; }
    public Color ColorNewsHeaderText { get; set; }
    public Color ColorAlert { get; set; }
    public Color ColorWarning { get; set; }
    public Color ColorOk { get; set; }
    public Color ColorButton { get; set; }
    public Color ColorStandardButton { get; set; }
    public Color ColorStandardButtonDisabled { get; set; }
    public Color ColorSettingsBackground { get; set; }
    public Color ColorGradient { get; set; }
    public Typeface FontTypeFace { get; set; } = Typeface.Default!;
    private string FontTypeFaceName { get; set; } = string.Empty;
    public bool MenuButtonVisible { get; set; } = true;
    public bool SystembarsHide { get; set; } = true;
    public int AppOuterMargin { get; set; }
    public int PageMarginTop { get; set; }
    public int PageMarginBottom { get; set; }
    public int PageMarginLeft { get; set; }
    public int PageMarginRight { get; set; }
    public enum ModuleFrameStyle { none, single, each }
    public bool ModuleShadow { get; set; }
    public bool ModuleColoredBackground { get; set; } // TODO: Implement in Settings
    public int ModuleMargin { get; set; }
    public int ModuleCorners { get; set; } = DefaultRounding;
    public int ModulePadding { get; set; }
    public bool ModuleFixedSquareFormat { get; set; }
    public int CardMargin { get; set; } = 1;
    public int CardMinPadding { get; set; } = 10;
    public int CardCorners { get; set; }
    public bool CardShadow { get; set; } = true;
    public bool CardShadow3D { get; set; } = true;
    public bool CardElevation { get; set; }
    /// <summary>Thin border around the tiles instead of a shadow (works with any card opacity).</summary>
    public bool CardBorder { get; set; }
    public float CardOpacity { get; set; } = 1f;
    public int CardShadow3DSize { get; set; } = DefaultRounding;
    public Color CardColorBackground { get; set; }
    public Color CardColorBackgroundAlternative { get; set; }
    public int BottomSheetPeekHeight { get; set; } = 40;
    public int BottomSheetExpandedHeight { get; set; } = 200;
    public int ButtomControlHeight { get; set; } = 200;
    public int ButtomControlCompactHeight { get; set; } = 150;
    public int FAButtonSize { get; set; } = 50;
    public int ControllerButtonMaxSize { get; set; } = 160;



    public AppStyle(AppLayout.AppModeValue styleMode)
    {
        try
        {
            StyleMode = styleMode;

            // OPTIMIZATION: Load all settings in one batch to reduce storage access
            var settingsCache = LoadSettingsCache();

            InitializeStyle(settingsCache);
            InitializeColors(settingsCache);
            InitializeFont(settingsCache);
            InitializeLayout(settingsCache);
            InitializeCards(settingsCache);
            InitializeModules(settingsCache);
            InitializePageMargins(settingsCache);
            InitializeSizes();

            if (AppsLaunchMode == AppsLaunchModes.Inside && !AppLayout.AppSize!.IsTablet)
            {
                ModuleFixedSquareFormat = true;
            }

            AppLayout.AppSize!.AppsLaunchRect = AppsLaunchInsideRectGet();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// OPTIMIZATION: Load all settings at once to minimize storage access overhead
    /// </summary>
    private Dictionary<string, object> LoadSettingsCache()
    {
        var cache = new Dictionary<string, object>();
        
        try
        {
            var isLight = IsLightMode;
            
            // Style settings
            cache["StyleID"] = AppLayout.storageUserSettings!.Get(
                isLight ? LayoutStyleLightKey : LayoutStyleDarkKey, 
                isLight ? DefaultStyleIDLight : DefaultStyleIDDark);
            
            cache["BackgroundStyle"] = AppLayout.storageUserSettings.Get(
                isLight ? LayoutBackgroundStyleLightKey : LayoutBackgroundStyleDarkKey,
                isLight ? DefaultBackgroundStyleLight : DefaultBackgroundStyleDark);
            
            // Color settings
            cache["AccentColor"] = AppLayout.storageUserSettings.Get(
                isLight ? LayoutAccentColorLightKey : LayoutAccentColorDarkKey,
                isLight ? DefaultAccentColorLight : DefaultAccentColorDark);
            
            cache["FontColor"] = AppLayout.storageUserSettings.Get(
                isLight ? LayoutFontColorLightKey : LayoutFontColorDarkKey,
                isLight ? DefaultFontColorLight : DefaultFontColorDark);
            
            // Font settings
            cache["Font"] = AppLayout.storageUserSettings.Get(
                isLight ? LayoutFontLightKey : LayoutFontDarkKey,
                string.Empty);
            
            // Layout settings
            cache["MenuButtonShow"] = AppLayout.storageUserSettings.Get(
                isLight ? LayoutMenuButtonShowLightKey : LayoutMenuButtonShowDarkKey,
                true);
            
            cache["SystembarsHide"] = AppLayout.storageUserSettings.Get(
                isLight ? LayoutSystembarsHideLightKey : LayoutSystembarsHideDarkKey,
                true);
            
            cache["OuterMargin"] = AppLayout.storageUserSettings.Get(
                isLight ? LayoutOuterMarginLightKey : LayoutOuterMarginDarkKey,
                0);
            
            cache["SystembarsOverlay"] = AppLayout.storageUserSettings.Get(
                isLight ? LayoutSystembarsOverlayLightKey : LayoutSystembarsOverlayDarkKey,
                false);
            
            // Card settings
            cache["CardShade3D"] = AppLayout.storageUserSettings.Get(
                isLight ? LayoutCardShade3DLightKey : LayoutCardShade3DDarkKey,
                true);
            
            cache["Rounding"] = AppLayout.storageUserSettings.Get(
                isLight ? LayoutRoundingLightKey : LayoutRoundingDarkKey,
                DefaultRounding);
            
            cache["CardMargin"] = AppLayout.storageUserSettings.Get(
                isLight ? LayoutCardMarginLightKey : LayoutCardMarginDarkKey,
                DefaultCardMargin);

            cache["CardOpacity"] = AppLayout.storageUserSettings.Get(
                isLight ? LayoutCardOpacityLightKey : LayoutCardOpacityDarkKey,
                DefaultCardOpacity);

            cache["CardElevation"] = AppLayout.storageUserSettings.Get(
                isLight ? LayoutCardElevationLightKey : LayoutCardElevationDarkKey,
                false);

            cache["CardBorder"] = AppLayout.storageUserSettings.Get(
                isLight ? LayoutCardBorderLightKey : LayoutCardBorderDarkKey,
                false);
            
            // Module settings
            cache["ModuleShadow"] = AppLayout.storageUserSettings.Get(
                isLight ? LayoutModuleShadowLightKey : LayoutModuleShadowDarkKey,
                false);
            
            cache["ModuleMargin"] = AppLayout.storageUserSettings.Get(
                isLight ? LayoutModuleMarginLightKey : LayoutModuleMarginDarkKey,
                DefaultModuleMargin);
            
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        
        return cache;
    }

    private void InitializeStyle(Dictionary<string, object> cache)
    {
        StyleID = (int)cache["StyleID"];
        StyleName = StyleData.GetBackgroundColorName(StyleID);
        ColorBackground = StyleData.GetBackgroundColor(StyleID);
        StyleBackground = StyleData.GetBackgroundStyle((string)cache["BackgroundStyle"]);
    }

    private void InitializeColors(Dictionary<string, object> cache)
    {
        // Common colors
        ColorAlert = Color.ParseColor(ColorWarningHex);
        ColorWarning = Color.ParseColor(ColorToCheckHex);
        ColorOk = Color.ParseColor(ColorPerfectHex);
        ColorNewsHeaderText = Color.ParseColor(ColorWhiteHex);
        
        // Mode-specific colors
        var brightnessFactor = IsLightMode ? BrightnessDecreaseFactor : BrightnessIncreaseFactor;
        ColorBackgroundAlternativ = GraphicFunctions.ChangeColorBrightness(ColorBackground, brightnessFactor, false);
        
        var accentColorKey = (string)cache["AccentColor"];
        ColorAccent = StyleData.GetAccentColor(accentColorKey);
        
        var accentBrightness = IsLightMode ? AccentBrightnessAdjustment : -AccentBrightnessAdjustment;
        ColorAccentAlternativ = GraphicFunctions.ChangeColorBrightness(ColorAccent, accentBrightness);
        
        var accentSecondary = IsLightMode ? AccentSecondaryAdjustment : -AccentSecondaryAdjustment;
        ColorAccentAlternativTwo = GraphicFunctions.ChangeColorBrightness(ColorAccentAlternativ, accentSecondary);
        
        ColorAccentText = StyleData.GetAccentTextColor(accentColorKey);
        
        var buttonColorHex = IsLightMode ? ColorLightButtonHex : ColorDarkButtonHex;
        ColorButton = Color.ParseColor(buttonColorHex);
        ColorStandardButton = Color.ParseColor(buttonColorHex);
        
        var buttonDisabledHex = IsLightMode ? ColorLightButtonDisabledHex : ColorDarkButtonDisabledHex;
        ColorStandardButtonDisabled = Color.ParseColor(buttonDisabledHex);
        
        var settingsBackgroundHex = IsLightMode ? ColorLightSettingsBackgroundHex : ColorDarkSettingsBackgroundHex;
        ColorSettingsBackground = Color.ParseColor(settingsBackgroundHex);
        
        ColorGradient = StyleData.GetGradientColor(StyleMode, StyleBackground, ColorBackground);
    }

    private void InitializeFont(Dictionary<string, object> cache)
    {
        ColorText = StyleData.GetFontColor((string)cache["FontColor"]);
        
        ColorSubText = GetSubTextColor(ColorText, ColorBackground);

        FontTypeFaceName = (string)cache["Font"];
        FontTypeFace = StyleData.GetTypeFace(FontTypeFaceName);
    }

    private const float SubTextBlendToBackground = 0.35f;
    private const double SubTextMinContrast = 3.0;

    private static double GetRelativeLuminance(Color color)
    {
        static double Channel(int value)
        {
            double c = value / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }

    private static double GetContrastRatio(Color first, Color second)
    {
        double l1 = GetRelativeLuminance(first);
        double l2 = GetRelativeLuminance(second);
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    /// <summary>
    /// Subtext is the text color slightly blended towards the background.
    /// If that would make it hard to read, the full text color is used.
    /// </summary>
    private static Color GetSubTextColor(Color textColor, Color backgroundColor)
    {
        int red = (int)(textColor.R + (backgroundColor.R - textColor.R) * SubTextBlendToBackground);
        int green = (int)(textColor.G + (backgroundColor.G - textColor.G) * SubTextBlendToBackground);
        int blue = (int)(textColor.B + (backgroundColor.B - textColor.B) * SubTextBlendToBackground);
        var blended = new Color(red, green, blue, textColor.A);

        return GetContrastRatio(blended, backgroundColor) >= SubTextMinContrast ? blended : textColor;
    }

    private void InitializeLayout(Dictionary<string, object> cache)
    {
        MenuButtonVisible = (bool)cache["MenuButtonShow"];
        SystembarsHide = (bool)cache["SystembarsHide"];
        
        if (AppLayout.AppSize!.IsFullScreen)
        {
            AppOuterMargin = (int)cache["OuterMargin"];
        }
        else
        {
            AppOuterMargin = 0;
        }
    }

    private void InitializeCards(Dictionary<string, object> cache)
    {
        CardShadow = (int)cache["CardOpacity"] > 0;
        CardShadow3D = (bool)cache["CardShade3D"];
        CardBorder = !CardShadow3D && (bool)cache["CardBorder"];
        CardElevation = CardShadow && !CardShadow3D && !CardBorder && (bool)cache["CardElevation"];
        
        CardColorBackground = GetCardBackgroundColor();
        CardCorners = GetCardCorners((int)cache["Rounding"]);
        CardMargin = GetCardMargin((int)cache["CardMargin"]);
        CardMinPadding = AppLayout.AppSize!.LayoutBaseSize / 2;
        CardShadow3DSize = GetCardShadow3D();

        var brightnessFactor = IsLightMode ? BrightnessDecreaseFactor : BrightnessIncreaseFactor;
        CardColorBackgroundAlternative = GraphicFunctions.ChangeColorBrightness(CardColorBackground, brightnessFactor, false);

        float opacity = MathF.Pow(Math.Clamp((int)cache["CardOpacity"], 0, 10) / 10f, 2f);
        CardOpacity = opacity;
        CardColorBackground = ApplyOpacity(CardColorBackground, opacity);
        CardColorBackgroundAlternative = ApplyOpacity(CardColorBackgroundAlternative, opacity);
    }

    private Color ApplyOpacity(Color color, float opacity)
    {
        if (color.A == 0)
            return color;

        // Compose semi-transparent card colors over the background to get an opaque base color
        float a = color.A / 255f;
        int r = (int)Math.Round(color.R * a + ColorBackground.R * (1 - a));
        int g = (int)Math.Round(color.G * a + ColorBackground.G * (1 - a));
        int b = (int)Math.Round(color.B * a + ColorBackground.B * (1 - a));
        return Color.Argb((int)Math.Round(255 * opacity), r, g, b);
    }

    private void InitializeModules(Dictionary<string, object> cache)
    {
        ModuleShadow = (bool)cache["ModuleShadow"];
        ModulePadding = ModuleShadow ? AppLayout.AppSize!.LayoutBaseSize * ModulePaddingMultiplier : 0;
        ModuleMargin = GetModuleMargin((int)cache["ModuleMargin"]);
        ModuleCorners = GetModuleCorners((int)cache["Rounding"]);
    }

    private void InitializePageMargins(Dictionary<string, object> cache)
    {
        var useMinimalMargin = (AppsLaunchMode != AppsLaunchModes.Inside && 
                               (bool)cache["SystembarsOverlay"]) || 
                               !AppLayout.AppSize!.IsFullScreen;

        if (useMinimalMargin)
        {
            SetMinimalMargins();
        }
        else
        {
            SetFullMargins();
        }
        
        if (AppSize!.IsMultiWindowMode)
        {
            PageMarginTop = AppLayout.AppSize!.LayoutBaseSize * MultiWindowMarginMultiplier;
        }
    }

    private void SetMinimalMargins()
    {
        PageMarginLeft = 0;
        PageMarginTop = AppLayout.AppSize!.LayoutBaseSize;
        PageMarginRight = 0;
        PageMarginBottom = AppLayout.AppSize.LayoutBaseSize;
    }

    private void SetFullMargins()
    {
        PageMarginLeft = 0;
        PageMarginTop = AppLayout.GetStatusBarHeight();

        if (AppsLaunchMode == AppsLaunchModes.Inside)
        {
            if (AppLayout.AppSize!.Orientation == Android.Content.Res.Orientation.Portrait)
            {
                PageMarginRight = 0;
                PageMarginBottom = AppLayout.AppSize.Height / 2;
            }
            else
            {
                PageMarginRight = AppLayout.AppSize.Width / 2;
                PageMarginBottom = AppLayout.GetNavigationBarHeight();
            }
        }
        else
        {
            PageMarginRight = 0;
            PageMarginBottom = AppLayout.GetNavigationBarHeight();
        }
    }

    private void InitializeSizes()
    {
        AppTopTabBarHeight = (int)(AppLayout.AppSize!.LayoutBaseSize * 2.5f);
        AppBottomNavBarHeight = AppLayout.AppSize.LayoutBaseSize * BaseMultiplierFour;
        AppBarsSideMargin = AppLayout.AppSize.LayoutBaseSize * MinimalMarginBaseSize;
        BottomSheetExpandedHeight = AppLayout.AppSize.LayoutBaseSize * BaseMultiplierEight;
        FAButtonSize = AppLayout.AppSize.LayoutBaseSize * BaseMultiplierFour;
        ButtomControlHeight = AppLayout.AppSize.LayoutBaseSize * BaseMultiplierEight;
        ButtomControlCompactHeight = AppLayout.AppSize.LayoutBaseSize * BaseMultiplierSix;
        ControllerButtonMaxSize = AppLayout.AppSize.LayoutBaseSize * BaseMultiplierSix;
        if (AppLayout.AppSize.IsTablet)
        {
            BottomSheetPeekHeight = AppLayout.AppSize!.LayoutBaseSize * BaseMultiplierThree;
        }
        else
        {
            BottomSheetPeekHeight = AppLayout.AppSize!.LayoutBaseSize * BaseMultiplierFour;
        }
    }

    private Color GetCardBackgroundColor()
    {
        if (CardShadow && CardShadow3D && StyleBackground == AppBackgroundStyle.singlecolor)
        {
            return ColorBackground;
        }
        
        if (CardShadow && CardShadow3D)
        {
            return GraphicFunctions.GetColorInterpolated(ColorBackground, ColorGradient);
        }
        
        if (CardShadow)
        {
            var shadowHex = IsLightMode ? ColorLightCardShadowHex : ColorDarkCardShadowHex;
            return Color.ParseColor(shadowHex);
        }
        
        return Color.Transparent;
    }

    private bool IsLightMode => StyleMode == AppLayout.AppModeValue.light;

    public void UpdateAppsLaunchRect()
    {
        try
        {
            if (AppLayout.AppSize is not null)
                AppLayout.AppSize.AppsLaunchRect = AppsLaunchInsideRectGet();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private Rect AppsLaunchInsideRectGet()
    {
        try
        {
            if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
            {
                WindowMetrics metrics = Platform.CurrentActivity!.Window!.WindowManager!.CurrentWindowMetrics;
                int appsBorder = DpToPixel(AppsBorderDp);

                var (left, top, right, bottom) = AppLayout.AppSize!.Orientation == Android.Content.Res.Orientation.Portrait
                    ? CalculatePortraitBounds(metrics, appsBorder)
                    : CalculateLandscapeBounds(metrics, appsBorder);

                return new Rect(left, top, right, bottom);
            }
            else
            {
                // Legacy: Use DisplayMetrics for Android < 30
                var display = Platform.CurrentActivity?.WindowManager?.DefaultDisplay;
                var displayMetrics = new Android.Util.DisplayMetrics();
                display?.GetRealMetrics(displayMetrics);

                int width = displayMetrics?.WidthPixels ?? 0;
                int height = displayMetrics?.HeightPixels ?? 0;
                int appsBorder = DpToPixel(AppsBorderDp);

                var (left, top, right, bottom) = AppLayout.AppSize!.Orientation == Android.Content.Res.Orientation.Portrait
                    ? (ModuleMargin + appsBorder, 
                       (height / 2) + ModuleMargin + appsBorder, 
                       width - ModuleMargin - appsBorder, 
                       height - AppLayout.GetNavigationBarHeight() - appsBorder)
                    : ((width / 2) + ModuleMargin + appsBorder, 
                       AppLayout.GetStatusBarHeight() + ModuleMargin + appsBorder, 
                       width - ModuleMargin - appsBorder, 
                       height - ModuleMargin - (AppLayout.GetNavigationBarHeight() + AppBottomNavBarHeight) - appsBorder);

                return new Rect(left, top, right, bottom);
            }
        }
        catch (Exception)
        {
            return new Rect(0, 0, 0, 0);
        }
    }

    private (int left, int top, int right, int bottom) CalculatePortraitBounds(WindowMetrics metrics, int border)
    {
        int left = (int)metrics.Bounds.Left + ModuleMargin + border;
        int top = (int)metrics.Bounds.Top + (metrics.Bounds.Height() / 2) + ModuleMargin + border;
        int right = (int)metrics.Bounds.Right - ModuleMargin - border;
        int bottom = (int)metrics.Bounds.Top + metrics.Bounds.Height() - AppLayout.GetNavigationBarHeight() - border;
        
        return (left, top, right, bottom);
    }

    private (int left, int top, int right, int bottom) CalculateLandscapeBounds(WindowMetrics metrics, int border)
    {
        int left = (int)metrics.Bounds.Left + (metrics.Bounds.Width() / 2) + ModuleMargin + border;
        int top = (int)metrics.Bounds.Top + AppLayout.GetStatusBarHeight() + ModuleMargin + border;
        int right = (int)metrics.Bounds.Right - ModuleMargin - border;
        int bottom = (int)metrics.Bounds.Top + metrics.Bounds.Height() - ModuleMargin - (AppLayout.GetNavigationBarHeight() + AppBottomNavBarHeight) - border;

        return (left, top, right, bottom);
    }

    private int GetCardCorners()
    {
        try
        {
            var roundingKey = IsLightMode ? LayoutRoundingLightKey : LayoutRoundingDarkKey;
            return AppLayout.storageUserSettings!.Get(roundingKey, DefaultRounding) * (AppLayout.AppSize!.LayoutBaseSize / CornerDivisor);
        }
        catch (Exception)
        {
            return AppLayout.DpToPixel(FallbackDpValue);
        }
    }

    private int GetCardCorners(int rounding)
    {
        try
        {
            return rounding * (AppLayout.AppSize!.LayoutBaseSize / CornerDivisor);
        }
        catch (Exception)
        {
            return AppLayout.DpToPixel(FallbackDpValue);
        }
    }

    private int GetCardShadow3D()
    {
        try
        {
            return AppLayout.AppSize!.LayoutBaseSize / CornerDivisor;
        }
        catch (Exception)
        {
            return AppLayout.DpToPixel(FallbackDpValue);
        }
    }

    private int GetCardMargin(int margin)
    {
        try
        {
            int result = margin * (AppLayout.AppSize!.LayoutBaseSize / CardMarginDivisor);
            if (CardShadow3D)
                result /= 2;
            return result;
        }
        catch (Exception)
        {
            return AppLayout.DpToPixel(DefaultRounding);
        }
    }

    public int GetModuleMargin(int margin)
    {
        try
        {
            return margin * (AppLayout.AppSize!.LayoutBaseSize / ModuleMarginDivisor);
        }
        catch (Exception)
        {
            return AppLayout.DpToPixel(DefaultRounding);
        }
    }

    private int GetModuleCorners(int rounding)
    {
        try
        {
            return rounding * (AppLayout.AppSize!.LayoutBaseSize / CornerDivisor);
        }
        catch (Exception)
        {
            return AppLayout.DpToPixel(FallbackDpValue);
        }
    }

    public int GetTypeFaceResourceId() => StyleData.GetTypeFaceResourceId(FontTypeFaceName);
}