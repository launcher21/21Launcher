namespace Launcher21;

/// <summary>
/// Global display settings for the tab captions of all modules (General settings → Display).
/// </summary>
public static class TabSettings
{
    public const string ShowKey = "TabsShow";
    public const string HideSingleKey = "TabsHideSingle";

    public static bool Show => AppLayout.storageUserSettings?.Get(ShowKey, true) ?? true;
    public static bool HideSingle => AppLayout.storageUserSettings?.Get(HideSingleKey, true) ?? true;

    public const string HintKey = "TabsShowHint";

    public static bool Hint => AppLayout.storageUserSettings?.Get(HintKey, true) ?? true;

    public const string MenuQuickSettingsKey = "MenuQuickSettings";

    public static bool MenuQuickSettings => AppLayout.storageUserSettings?.Get(MenuQuickSettingsKey, false) ?? false;

    public static bool ShowTabs(int tabCount) => Show && !(HideSingle && tabCount <= 1);

    public static bool ShouldShowHint(int tabCount) => tabCount > 1 && Hint && !ShowTabs(tabCount);
}
