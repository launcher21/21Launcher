using Android.Content;
using Android.Content.Res;
using Microsoft.Maui.ApplicationModel;

namespace Launcher21;

public static partial class AppLayout
{
    public const int DefaultStyleIDLight = 13;
    public const int DefaultStyleIDDark = 100;

    public enum AppApperenceValues { pages, collage }
    public enum AppModeValue { light, dark }
    public enum AppModeSettingsValue { light, dark, autosystem, autolight }
    public enum AppModuleFrameStyle { none, single, each }
    public enum AppBackgroundStyle 
    { 
        undefined, 
        singlecolor, 
        linearcenterlight, 
        linearcenteroutlight, 
        lineartopbottomlight, 
        linearbottomtoplight, 
        radialcenterlight, 
        radialcenteroutlight, 
        radialtopbottomlight, 
        radialbottomtoplight, 
        radialtopleftlight, 
        linearcenterdark, 
        linearcenteroutdark, 
        lineartopbottomdark, 
        linearbottomtopdark, 
        radialcenterdark, 
        radialcenteroutdark, 
        radialtopbottomdark, 
        radialbottomtopdark, 
        radialtopleftdark 
    }
    public enum AppNavigationBarPosition { invisible, bottom, side }
    public enum AppsLaunchModes { Normal, Inside, SideBySide }

    public static AppApperenceValues ApplicationApperence { get; set; } = AppApperenceValues.pages;
    public static AppModeValue AppModeCurrent { get; private set; } = AppModeValue.light;
    public static AppModeSettingsValue AppModeSettings { get; private set; } = AppModeSettingsValue.light;
    public static AppsLaunchModes AppsLaunchMode { get; private set; } = AppsLaunchModes.Normal;
    public static int AppModeBrightnessSensitivity { get; private set; } = 50;
    public static bool AppIsLauncher { get; private set; }
    public static AppStyle? AppStyle { get; private set; }
    public static AppDimension? AppSize { get; private set; }
    public static SimpleStorage? storageUserSettings { get; private set; }
    public static bool PopUpShowing { get; set; }
    public static bool VideoShowingFullScreen { get; set; }
    public static DateTime UserLastAction { get; set; } = DateTime.Now;
    public static int SwitchSpeed { get; private set; } = 30;

    // OPTIMIZATION: Cache AppStyle instances for quick mode switching
    private static AppStyle? _cachedLightStyle;
    private static AppStyle? _cachedDarkStyle;
    private static DateTime _styleCacheTimestamp = DateTime.MinValue;
    private static readonly TimeSpan _styleCacheMaxAge = TimeSpan.FromMinutes(5);

    private static int NextColorNumber = 0;

    public static void Init(bool appIsInMultiWindowMode = false)
    {
        try
        {
            UserLastAction = DateTime.Now;
            AppIsLauncher = isThisTheLauncher();

            // OPTIMIZATION: Only create storage if not already initialized
            if (storageUserSettings == null)
            {
                storageUserSettings = new SimpleStorage("UserSettings");
            }

            AppsLaunchMode = GetAppsLaunchMode();
            SwitchSpeed = storageUserSettings.Get("LayoutSwitchSpeed", 30);
            AppModeBrightnessSensitivity = storageUserSettings.Get("LayoutBrightnessSensitivity", 50);

            InitializeAppMode();
            InitAppSize(appIsInMultiWindowMode);
            AppStyle = GetOrCreateAppStyle(AppModeCurrent);
            AppStyle.UpdateAppsLaunchRect();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// OPTIMIZATION: Get or create AppStyle with caching for faster mode switching
    /// </summary>
    private static AppStyle GetOrCreateAppStyle(AppModeValue mode)
    {
        // Check if cache is still valid
        bool cacheExpired = DateTime.Now - _styleCacheTimestamp > _styleCacheMaxAge;
        
        if (mode == AppModeValue.light)
        {
            if (_cachedLightStyle != null && !cacheExpired)
                return _cachedLightStyle;

            _cachedLightStyle = new AppStyle(AppModeValue.light);
            _styleCacheTimestamp = DateTime.Now;
            return _cachedLightStyle;
        }
        else
        {
            if (_cachedDarkStyle != null && !cacheExpired)
                return _cachedDarkStyle;

            _cachedDarkStyle = new AppStyle(AppModeValue.dark);
            _styleCacheTimestamp = DateTime.Now;
            return _cachedDarkStyle;
        }
    }

    /// <summary>
    /// OPTIMIZATION: Clear style cache when settings change
    /// </summary>
    public static void ClearStyleCache()
    {
        _cachedLightStyle = null;
        _cachedDarkStyle = null;
        _styleCacheTimestamp = DateTime.MinValue;
        StyleData.ClearTypefaceCache();
    }

    private static void InitializeAppMode()
    {
        if (storageUserSettings is null)
            return;

        var layoutMode = storageUserSettings.Get("LayoutMode", "dark").ToLowerInvariant();
        
        (AppModeSettings, AppModeCurrent) = layoutMode switch
        {
            "light" => (AppModeSettingsValue.light, AppModeValue.light),
            "dark" => (AppModeSettingsValue.dark, AppModeValue.dark),
            "autosystem" => (AppModeSettingsValue.autosystem, GetSystemAppMode()),
            "autolight" => (AppModeSettingsValue.autolight, AppModeValue.light),
            _ => (AppModeSettingsValue.light, AppModeValue.light)
        };
    }

    private static AppModeValue GetSystemAppMode()
    {
        var uiModeFlags = Platform.CurrentActivity?.Resources?.Configuration?.UiMode & UiMode.NightMask;
        return uiModeFlags switch
        {
            UiMode.NightYes => AppModeValue.dark,
            UiMode.NightNo => AppModeValue.light,
            _ => AppModeValue.light
        };
    }

    public static void InitAppSize(bool appIsInMultiWindowMode = false)
    {
        try
        {
            AppSize = new AppDimension(appIsInMultiWindowMode);
        }
        catch (Exception)
        {
            // Consider logging the exception
        }
    }

    public static bool isThisTheLauncher()
    {
        try
        {
            var intent = new Intent(Intent.ActionMain);
            intent.AddCategory(Intent.CategoryHome);
            
            var packageManager = Android.App.Application.Context?.PackageManager;
            if (packageManager is null)
                return false;

            var resolveInfo = packageManager.ResolveActivity(intent, 0);
            return resolveInfo?.ActivityInfo?.PackageName == Android.App.Application.Context?.PackageName;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static AppsLaunchModes GetAppsLaunchMode()
    {
        try
        {
            if (storageUserSettings is null)
                return AppsLaunchModes.Normal;

            var launchMode = storageUserSettings.Get("AppsLaunchMode", "normal").ToLowerInvariant();
            var mode = launchMode switch
            {
                "inside" => AppsLaunchModes.Inside,
                "sidebyside" => AppsLaunchModes.SideBySide,
                _ => AppsLaunchModes.Normal
            };

            // Side by side mode cannot be used when app is the launcher
            if (mode == AppsLaunchModes.SideBySide && isThisTheLauncher())
            {
                return AppsLaunchModes.Inside;
            }

            return mode;
        }
        catch (Exception)
        {
            return AppsLaunchModes.Normal;
        }
    }

    public static void SetAppModeCurrent(AppModeValue newMode, bool saveToSettings = false)
    {
        try
        {
            var oldMode = AppModeCurrent;
            AppModeCurrent = newMode;
            
            // ? CRITICAL: Clear style cache when mode changes to force new style loading
            if (oldMode != newMode)
            {
                ClearStyleCache();
            }
            
            if (saveToSettings && storageUserSettings is not null)
            {
                var modeValue = newMode == AppModeValue.light ? "light" : "dark";
                storageUserSettings.Put("LayoutMode", modeValue);
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }
}