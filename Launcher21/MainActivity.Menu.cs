using Android.Content.Res;
using Android.OS;
using Android.Runtime;
using Android.Views;
using AndroidX.Core.View;
using AndroidX.DrawerLayout.Widget;
using Google.Android.Material.Navigation;

namespace Launcher21;

public partial class MainActivity
{
    /// <summary>
    /// Initializes user settings from storage.
    /// </summary>
    private void SettingsInit()
    {
        try
        {
            if (AppLayout.storageUserSettings is null)
                return;

            SettingDoRotate = AppLayout.storageUserSettings.Get("DoRotate", true);
            SettingHomeToHome = AppLayout.storageUserSettings.Get("HomeToHome", false);
            SettingHomeOnInactivity = AppLayout.storageUserSettings.Get("HomeOnInactivity", false);
            SettingKeepScreenOn = AppLayout.storageUserSettings.Get("KeepScreenOn", false);
            SettingKeepScreenOnFrom = AppLayout.storageUserSettings.Get("KeepScreenOnFrom", 0);
            SettingKeepScreenOnTo = AppLayout.storageUserSettings.Get("KeepScreenOnTo", 0);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Shows or hides the navigation menu drawer.
    /// </summary>
    /// <param name="closeAnyway">Force close the drawer regardless of current state.</param>
    /// <param name="immediately">Whether to animate the transition.</param>
    private void ShowHideMenu(bool closeAnyway = false, bool immediately = false)
    {
        try
        {
            RunOnUiThread(() =>
            {
                try
                {
                    DrawerLayout? drawer = FindViewById<DrawerLayout>(Resource.Id.drawerLayoutMain);
                    if (drawer is null)
                        return;

                    if (closeAnyway || drawer.IsDrawerOpen(GravityCompat.Start))
                    {
                        if (immediately)
                        {
                            try
                            {
                                drawer.CloseDrawer(GravityCompat.Start, false);
                                drawer.RequestLayout();
                            }
                            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        }
                        else if (Looper.MainLooper is { } looper1)
                        {
                        (_mainHandler ?? new Handler(looper1)).PostDelayed(() =>
                        {
                            try
                            {
                                drawer.CloseDrawer(GravityCompat.Start, true);
                                drawer.RequestLayout();
                            }
                            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        }, 250);
                        }
                    }
                    else
                    {
                        NavigationView? navigationView = drawer.FindViewById<NavigationView>(Resource.Id.nav_view);
                        if (navigationView is not null)
                        {
                        AppLayout.MenuLayoutApply(navigationView);
                        }
                        MenuUpdateQuickSettingsVisibility();
                        var constraintLayout = FindViewById<AndroidX.ConstraintLayout.Widget.ConstraintLayout>(Resource.Id.constraintLayoutMainMenu);
                        if (constraintLayout is not null && AppLayout.AppStyle is not null)
                        {
                            constraintLayout.BackgroundTintList = ColorStateList.ValueOf(AppLayout.AppStyle.ColorAccent);
                        }

                        if (Looper.MainLooper is { } looper2)
                        {
                        (_mainHandler ?? new Handler(looper2)).PostDelayed(() =>
                        {
                            try
                            {
                                drawer.OpenDrawer(GravityCompat.Start, !immediately);
                                drawer.RequestLayout();
                            }
                            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        }, 250);
                        }
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Shows settings dialog for modules on the specified page.
    /// </summary>
    /// <param name="PagePosition">The page position to show module settings for.</param>
    private async void ShowModuleSettings(int PagePosition)
    {
        try
        {
            var containerInfo = myPageContainers?.Find(x => x.ViewPagerPosition == PagePosition);
            if (containerInfo?.Container is null)
                return;

            List<ModuleInfo>? myModuleList = containerInfo.Container.ModuleList;

            if (myModuleList is null || myModuleList.Count == 0)
                return;

            int myModuleListItem = await SelectModuleFromList(myModuleList);

            // Guard: Activity may have been destroyed while the dialog was open
            if (myModuleListItem >= 0 && !IsDestroyed && !IsFinishing)
            {
                AppLayout.PopUpShowing = true;
                ShowSettingsDialogForModuleType(myModuleList[myModuleListItem]);
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Prompts user to select a module from the list if multiple modules exist.
    /// </summary>
    /// <param name="moduleList">The list of modules to choose from.</param>
    /// <returns>The selected module index, or -1 if cancelled.</returns>
    private async Task<int> SelectModuleFromList(List<ModuleInfo> moduleList)
    {
        if (moduleList.Count == 1)
            return 0;

        List<IDictionary<string, object>> displayList = [];
        int modCount = 0;

        foreach (ModuleInfo module in moduleList)
        {
            modCount++;
            var listItem = new JavaDictionary<string, object>();
            var (nameResource, imageResource) = GetModuleDisplayResources(module.Type);
            
            listItem.Add("name", $"{modCount}. {Resources?.GetText(nameResource)}");
            listItem.Add("image", $"{imageResource}");
            displayList.Add(listItem);
        }

        if (displayList.Count == 0)
            return -1;

        AppLayout.PopUpShowing = true;
        Dialogs myDialogs = new(this);

        string[] from = ["name", "image"];
        int[] to = [Resource.Id.textViewSimpleSelectionBoxListExtendedItem, Resource.Id.imageViewSimpleSelectionBoxListExtendedItem];

        SimpleAdapter simpleAdapter = new(this, displayList, Resource.Layout.SimpleSelectionBoxListExtendedItem, from, to);
        int result = await myDialogs.SelectionBoxExtended(
            Resources?.GetString(Resource.String.ModuleSettingsQuestion) ?? string.Empty,
            Resources?.GetString(Resource.String.Cancel) ?? string.Empty,
            simpleAdapter);
        
        AppLayout.PopUpShowing = false;
        return result;
    }

    private List<ModuleInfo> GetPageModules(int pagePosition) =>
        myPageContainers?.Find(x => x.ViewPagerPosition == pagePosition)?.Container?.ModuleList ?? [];

    public (string Name, int Icon) GetModuleDisplay(string moduleType)
    {
        var (nameResource, imageResource) = GetModuleDisplayResources(moduleType);
        return (nameResource == 0 ? moduleType : Resources?.GetString(nameResource) ?? moduleType, imageResource);
    }

    /// <summary>
    /// Gets the display name and icon resource IDs for a module type.
    /// </summary>
    /// <param name="moduleType">The module type string.</param>
    /// <returns>A tuple containing the name resource ID and image resource ID.</returns>
    private (int nameResource, int imageResource) GetModuleDisplayResources(string moduleType)
    {
        return moduleType switch
        {
            "home" => (Resource.String.ModuleHome, Resource.Drawable.FABHome),
            "info" => (Resource.String.ModuleInfo, Resource.Drawable.FABNews),
            "media" => (Resource.String.ModuleMedia, Resource.Drawable.FABMedia),
            "navigation" => (Resource.String.ModuleNavigation, Resource.Drawable.FABNavigation),
            "application" => (Resource.String.ModuleApplications, Resource.Drawable.FABApps),
            "devices" => (Resource.String.ModuleDevices, Resource.Drawable.FABDeviceSwitch),
            _ => (0, 0)
        };
    }

    /// <summary>
    /// Creates and shows the appropriate settings dialog for the given module.
    /// </summary>
    /// <param name="module">The module to show settings for.</param>
    private void ShowSettingsDialogForModuleType(ModuleInfo module)
    {
        object? dialog = module.Type switch
        {
            "home" => new HomeSettingsDialog(this, module.ID),
            "info" => new InfoSettingsDialog(this, module.ID),
            "media" => new MediaSettingsDialog(this, module.ID),
            "navigation" => new NavigationSettingsDialog(this, module.ID, _activityResultLauncher),
            "application" => new ApplicationSettingsDialog(this, module.ID),
            "devices" => new DevicesSettingsDialog(this, module.ID),
            _ => null
        };

        if (dialog is not null)
        {
            RegisterSettingsDialogEvents(dialog);
            
            // Call ShowDialog via reflection or type-specific handling
            (dialog as dynamic)?.ShowDialog();
        }
    }

    /// <summary>
    /// Registers common event handlers for settings dialogs.
    /// </summary>
    /// <param name="dialog">The settings dialog to register events for.</param>
    private void RegisterSettingsDialogEvents(object dialog)
    {
        switch (dialog)
        {
            case HomeSettingsDialog homeDialog:
                homeDialog.Closed -= ModuleSettingsClosed;
                homeDialog.Closed += ModuleSettingsClosed;
                homeDialog.RemoveRequest -= ModuleRemoveRequest;
                homeDialog.RemoveRequest += ModuleRemoveRequest;
                break;
            case InfoSettingsDialog infoDialog:
                infoDialog.Closed -= ModuleSettingsClosed;
                infoDialog.Closed += ModuleSettingsClosed;
                infoDialog.RemoveRequest -= ModuleRemoveRequest;
                infoDialog.RemoveRequest += ModuleRemoveRequest;
                break;
            case MediaSettingsDialog mediaDialog:
                mediaDialog.Closed -= ModuleSettingsClosed;
                mediaDialog.Closed += ModuleSettingsClosed;
                mediaDialog.RemoveRequest -= ModuleRemoveRequest;
                mediaDialog.RemoveRequest += ModuleRemoveRequest;
                break;
            case NavigationSettingsDialog navDialog:
                navDialog.Closed -= ModuleSettingsClosed;
                navDialog.Closed += ModuleSettingsClosed;
                navDialog.RemoveRequest -= ModuleRemoveRequest;
                navDialog.RemoveRequest += ModuleRemoveRequest;
                if (_activityResultCallback is not null) _activityResultCallback.OnActivityResultCalled += navDialog.NavTargetsDestinationSet;
                break;
            case ApplicationSettingsDialog appDialog:
                appDialog.Closed -= ModuleSettingsClosed;
                appDialog.Closed += ModuleSettingsClosed;
                appDialog.RemoveRequest -= ModuleRemoveRequest;
                appDialog.RemoveRequest += ModuleRemoveRequest;
                break;
            case DevicesSettingsDialog devDialog:
                devDialog.Closed -= ModuleSettingsClosed;
                devDialog.Closed += ModuleSettingsClosed;
                devDialog.RemoveRequest -= ModuleRemoveRequest;
                devDialog.RemoveRequest += ModuleRemoveRequest;
                break;
        }
    }

    /// <summary>
    /// Initializes the menu buttons and their click events.
    /// </summary>
    private void InitMenuButtons()
    {
        try
        {
            NavigationView? navigationView = FindViewById<NavigationView>(Resource.Id.nav_view);
            navigationView?.BringToFront();

            MenuSetKeepScreenOn(false);
            MenuUpdateQuickSettingsVisibility();

            ImageButton? menuButton = FindViewById<ImageButton>(Resource.Id.imageButtonMenu);
            if (menuButton is not null)
            {
                RegisterClickEvent(menuButton, ButtonMenuClickedEvent);
                if (AppLayout.AppStyle is not null)
                {
                    menuButton.Visibility = AppLayout.AppStyle.MenuButtonVisible ? ViewStates.Visible : ViewStates.Gone;
                }
            }

            // Register menu item click handlers
            RegisterMenuItemPair(Resource.Id.imageViewMainMenuModeSwitch, Resource.Id.textViewMainMenuModeSwitch);
            RegisterMenuItemPair(Resource.Id.imageViewMainMenuKeepScreenOn, Resource.Id.textViewMainMenuKeepScreenOn);
            RegisterMenuItemPair(Resource.Id.imageViewMainMenuScreenOff, Resource.Id.textViewMainMenuScreenOff);
            RegisterMenuItemPair(Resource.Id.imageViewMainMenuGeneral, Resource.Id.textViewMainMenuGeneral);
            RegisterMenuItemPair(Resource.Id.imageViewMainMenuWidget, Resource.Id.textViewMainMenuWidget);
            RegisterMenuItemPair(Resource.Id.imageViewMainMenuDonate, Resource.Id.textViewMainMenuDonate);
            RegisterMenuItemPair(Resource.Id.imageViewMainMenuAbout, Resource.Id.textViewMainMenuAbout);
            RegisterMenuItemPair(Resource.Id.imageViewMainMenuQuickSettings, Resource.Id.textViewMainMenuQuickSettings);

            if (FindViewById<TextView>(Resource.Id.textViewMainMenuAbout) is { } aboutText)
                aboutText.Text = string.Format(GetString(Resource.String.AboutTitle), GetString(Resource.String.ApplicationName));
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Registers click event handlers for a menu item image/text pair.
    /// </summary>
    private void RegisterMenuItemPair(int imageViewId, int textViewId)
    {
        ImageView? imageView = FindViewById<ImageView>(imageViewId);
        TextView? textView = FindViewById<TextView>(textViewId);

        if (imageView is not null)
        {
        RegisterClickEvent(imageView, MenuItemSelected);
        }
        if (textView is not null)
        {
        RegisterClickEvent(textView, MenuItemSelected);
        }
    }

    /// <summary>
    /// Safely registers a click event handler by removing and re-adding it.
    /// </summary>
    private static void RegisterClickEvent(View view, EventHandler handler
)
    {
        if (view is null)
            return;

        view.Click -= handler;
        view.Click += handler;
    }

    /// <summary>
    /// Updates the menu's keep screen on checkbox and display text.
    /// </summary>
    /// <param name="doSwitch">Whether to toggle the setting before updating the display.</param>
    private void MenuSetKeepScreenOn(bool doSwitch = false)
    {
        try
        {
            if (AppLayout.storageUserSettings is null)
                return;

            bool curSetting = AppLayout.storageUserSettings.Get("KeepScreenOn", false);

            if (doSwitch)
            {
                curSetting = !curSetting;
                AppLayout.storageUserSettings.Put("KeepScreenOn", curSetting);
                SettingKeepScreenOn = curSetting;
                SettingKeepScreenOnFrom = AppLayout.storageUserSettings.Get("KeepScreenOnFrom", 0);
                SettingKeepScreenOnTo = AppLayout.storageUserSettings.Get("KeepScreenOnTo", 0);
                // Reset hour trackers so the new times take effect immediately
                _lastScheduledScreenWakeHour     = -1;
                _lastScheduledScreenOffHour      = -1;
                _scheduledScreenStartupCheckDone = false;
                CheckKeepScreenOn();
                Launcher21.Helpers.ScreenTimeScheduler.Reschedule(this);
                if (curSetting && !SettingsGeneral.IsDeviceAdminActive(this))
                    SettingsGeneral.OpenDeviceAdminSettings(this);
            }

            int iconResource = curSetting ? Resource.Drawable.FABCheckbox : Resource.Drawable.FABCheckboxUnchecked;
            var iconView = FindViewById<ImageView>(Resource.Id.imageViewMainMenuKeepScreenOn);
            iconView?.SetImageResource(iconResource);

            int fromHour = AppLayout.storageUserSettings.Get("KeepScreenOnFrom", 0);
            int toHour = AppLayout.storageUserSettings.Get("KeepScreenOnTo", 0);
            string timeRange = (fromHour == 0 && toHour == 0) ? string.Empty : $" ({fromHour:D2}:00-{toHour:D2}:00)";

            var textView = FindViewById<TextView>(Resource.Id.textViewMainMenuKeepScreenOn);
            if (textView is not null && Resources is not null)
            {
                textView.Text = Resources.GetString(Resource.String.KeepScreenOn) + timeRange;
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Handles the menu button click event.
    /// </summary>
    private void ButtonMenuClickedEvent(object? sender, EventArgs args)
    {
        try
        {
            ShowHideMenu();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Handles menu item selection events.
    /// </summary>
    public void MenuItemSelected(object? sender, EventArgs args)
    {
        try
        {
            if (sender is not View view)
                return;

            AppLayout.AnimateClickedView(view);

            switch (view.Id)
            {
                case Resource.Id.textViewMainMenuModeSwitch:
                case Resource.Id.imageViewMainMenuModeSwitch:
                    // Immediate visual feedback: show the cover overlay in the CURRENT
                    // mode's background color BEFORE closing the drawer. Otherwise the
                    // user sees ~2s of nothing happening while ShowHideMenu, the 100ms
                    // handler delay and SwitchMode's setup run before the cover
                    // eventually appears.
                    ShowModeSwitchCover();

                    // Close the drawer immediately (no animation) before switching modes.
                    // Using a delayed ShowHideMenu here would race with SwitchMode's drawer handling
                    // and cause NavigationMenuView crashes.
                    ShowHideMenu(closeAnyway: true, immediately: true);
                    if (Looper.MainLooper is { } modeLooper)
                    {
                        (_mainHandler ?? new Handler(modeLooper)).PostDelayed(() =>
                        {
                            try { ToggleDarkLightMode(); }
                            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        }, 100);
                    }
                    break;

                case Resource.Id.textViewMainMenuKeepScreenOn:
                case Resource.Id.imageViewMainMenuKeepScreenOn:
                    ShowHideMenu(closeAnyway: true, immediately: false);
                    MenuSetKeepScreenOn(true);
                    break;

                case Resource.Id.textViewMainMenuScreenOff:
                case Resource.Id.imageViewMainMenuScreenOff:
                    ShowHideMenu(closeAnyway: true, immediately: false);
                    TurnOffScreen();
                    break;

                case Resource.Id.textViewMainMenuGeneral:
                case Resource.Id.imageViewMainMenuGeneral:
                    ShowHideMenu(closeAnyway: true, immediately: false);
                    ShowMainSettings();
                    break;

                case Resource.Id.textViewMainMenuWidget:
                case Resource.Id.imageViewMainMenuWidget:
                    ShowHideMenu(closeAnyway: true, immediately: false);
                    ShowModuleSettings(currentViewPagerPage);
                    break;

                case Resource.Id.textViewMainMenuDonate:
                case Resource.Id.imageViewMainMenuDonate:
                    ShowHideMenu(closeAnyway: true, immediately: false);
                    ShowAboutDialog(openSupportTab: true);
                    break;

                case Resource.Id.textViewMainMenuAbout:
                case Resource.Id.imageViewMainMenuAbout:
                    ShowHideMenu(closeAnyway: true, immediately: false);
                    ShowAboutDialog();
                    break;

                case Resource.Id.textViewMainMenuQuickSettings:
                case Resource.Id.imageViewMainMenuQuickSettings:
                    ShowHideMenu(closeAnyway: true, immediately: true);
                    OpenQuickSettingsPanel();
                    break;
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Shows or hides the quick settings menu entry depending on the general setting.
    /// </summary>
    private void MenuUpdateQuickSettingsVisibility()
    {
        ViewStates state = TabSettings.MenuQuickSettings ? ViewStates.Visible : ViewStates.Gone;
        if (FindViewById<View>(Resource.Id.linearLayoutMainMenuQuickSettings) is { } layout)
            layout.Visibility = state;
        if (FindViewById<View>(Resource.Id.spaceMainMenuQuickSettings) is { } space)
            space.Visibility = state;
    }

    /// <summary>
    /// Opens the Android quick settings panel (status bar pulled down).
    /// </summary>
    private void OpenQuickSettingsPanel()
    {
        try
        {
            Java.Lang.Object? service = GetSystemService("statusbar");
            if (service is null)
                return;
            Java.Lang.Class.ForName("android.app.StatusBarManager")
                .GetMethod("expandSettingsPanel")
                ?.Invoke(service);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Toggles between dark and light mode.
    /// </summary>
    private void ToggleDarkLightMode()
    {
        AppLayout.AppModeValue targetMode = AppLayout.AppModeCurrent == AppLayout.AppModeValue.dark
            ? AppLayout.AppModeValue.light
            : AppLayout.AppModeValue.dark;
        
        SwitchMode(targetMode, true, true);
    }

    /// <summary>
    /// Handles request to open module settings dialog.
    /// </summary>
    private void OpenModuleSettingsDialog(object? sender, int PagePosition)
    {
        try
        {
            ShowModuleSettings(PagePosition);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Prompts user to reset settings and optionally restart the app.
    /// </summary>
    private async void SettingsDoReset()
    {
        try
        {
            if (Resources is null)
                return;

            Dialogs myDialogs = new(this);
            string response = await myDialogs.QuestionBox(
                Resources.GetString(Resource.String.Settings),
                Resources.GetString(Resource.String.SettingsAskReset),
                Resources.GetString(Resource.String.SettingsAskResetOption2),
                Resources.GetString(Resource.String.SettingsAskResetOption1),
                Resources.GetString(Resource.String.Cancel)) ?? string.Empty;

            bool doRestart = false;

            if (response?.Equals(Resources?.GetString(Resource.String.SettingsAskResetOption2), StringComparison.OrdinalIgnoreCase) == true)
            {
                SettingFunctions mySettingFunctions = new();
                mySettingFunctions.DeleteAllSettings();
                doRestart = true;
            }
            else if (response?.Equals(Resources?.GetString(Resource.String.SettingsAskResetOption1), StringComparison.OrdinalIgnoreCase) == true)
            {
                doRestart = true;
            }

            if (doRestart)
            {
                SoftRestart(currentViewPagerPage);
                if (Resources is not null)
                {
                Toast.MakeText(Android.App.Application.Context, 
                    Resources.GetString(Resource.String.SettingsRestartMessage), 
                    ToastLength.Short)?.Show();
                }
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Shows the main settings dialog.
    /// </summary>
    private void ShowMainSettings()
    {
        try
        {
            if (_activityResultLauncher is null)
                return;

            AppLayout.PopUpShowing = true;

            SettingsMain mySettingsPopUp = new(this, _activityResultLauncher);
            
            mySettingsPopUp.ShowModuleSettings -= OpenModuleSettingsDialog;
            mySettingsPopUp.ShowModuleSettings += OpenModuleSettingsDialog;
            mySettingsPopUp.ModuleProvider = GetPageModules;
            mySettingsPopUp.ShowSingleModuleSettings += (_, module) =>
            {
                if (IsDestroyed || IsFinishing) return;
                AppLayout.PopUpShowing = true;
                ShowSettingsDialogForModuleType(module);
            };

            mySettingsPopUp.Closed -= SettingsClosed;
            mySettingsPopUp.Closed += SettingsClosed;

            mySettingsPopUp.LayoutReloadRequest -= LayoutReloadRequest;
            mySettingsPopUp.LayoutReloadRequest += LayoutReloadRequest;

            mySettingsPopUp.KeepScreenOnTimesChanged -= KeepScreenOnTimesChangedHandler;
            mySettingsPopUp.KeepScreenOnTimesChanged += KeepScreenOnTimesChangedHandler;

            mySettingsPopUp.ShowDialog();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Shows the About dialog.
    /// </summary>
    private void ShowAboutDialog(bool openSupportTab = false)
    {
        try
        {
            var aboutDialog = new AboutDialog(this);
            aboutDialog.ShowDialog(openSupportTab);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Handles the main settings dialog closed event.
    /// </summary>
    private void SettingsClosed(object? sender, SettingResult result)
    {
        try
        {
            AppLayout.PopUpShowing = false;

            if (result.ResetRequired)
            {
                SoftRestart();
            }
            else if (result.NeedsLayoutRefresh)
            {
                SettingsInit();
                AppLayout.ClearStyleCache();
                if (result.NeedsPageInit)
                    InitializePages();
                if (result.NeedsModuleRefresh)
                    RefreshPageContainers(true);
                InitQuickLaunchApps();
                SetAppLayoutSmooth(true, SettingsChange: true);
            }
            else if (result.Changed)
            {
                SettingsInit();
                CheckKeepScreenOn();
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Handles keep screen on times changed event from settings.
    /// Updates the menu display to reflect the new time range.
    /// </summary>
    private void KeepScreenOnTimesChangedHandler(object? sender, EventArgs args)
    {
        try
        {
            // Reset hour trackers so the new Von/Bis times take effect immediately
            _lastScheduledScreenWakeHour = -1;
            _lastScheduledScreenOffHour  = -1;
            _scheduledScreenStartupCheckDone = false; // Re-run startup check with new values
#pragma warning disable CS8602
            SettingKeepScreenOn     = AppLayout.storageUserSettings?.Get("KeepScreenOn", false) ?? false;
            SettingKeepScreenOnFrom = AppLayout.storageUserSettings?.Get("KeepScreenOnFrom", 0) ?? 0;
            SettingKeepScreenOnTo   = AppLayout.storageUserSettings?.Get("KeepScreenOnTo",   0) ?? 0;
#pragma warning restore CS8602
            MenuSetKeepScreenOn(false);
            CheckKeepScreenOn();
            Launcher21.Helpers.ScreenTimeScheduler.Reschedule(this);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Handles layout reload requests.
    /// </summary>
    private void LayoutReloadRequest(object? sender, EventArgs args)
    {
        try
        {
            SetAppLayout(true, true);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Handles the module settings dialog closed event.
    /// </summary>
    private void ModuleSettingsClosed(object? sender, SettingResult result)
    {
        try
        {
            AppLayout.PopUpShowing = false;

            if (sender is NavigationSettingsDialog navSDialog && _activityResultCallback is not null)
                _activityResultCallback.OnActivityResultCalled -= navSDialog.NavTargetsDestinationSet;

            if (result.ResetRequired)
            {
                SoftRestart();
            }
            else if (result.Changed)
            {
                SettingsInit();

                // Determine the module type from the dialog sender to refresh only affected modules
                string? moduleType = sender switch
                {
                    HomeSettingsDialog => "home",
                    InfoSettingsDialog => "info",
                    MediaSettingsDialog => "media",
                    NavigationSettingsDialog => "navigation",
                    ApplicationSettingsDialog => "application",
                    DevicesSettingsDialog => "devices",
                    _ => null
                };

                if (moduleType is not null)
                {
                    // Lightweight refresh: only redraw modules of the changed type
                    RunOnUiThread(() => RefreshModuleType(moduleType));
                }
                else
                {
                    // Fallback: full layout refresh for unknown dialog types
                    SetAppLayoutSmooth(isReset: true, SettingsChange: true);
                }
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Handles module removal requests.
    /// </summary>
    private void ModuleRemoveRequest(object? sender, int module)
    {
        try
        {
            if (myPageContainers is not null && currentViewPagerPage >= 0 && currentViewPagerPage < myPageContainers.Count)
            {
                var pageContainer = myPageContainers[currentViewPagerPage];
                pageContainer?.Container?.RemoveModule(module);
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Handles navigation item selection from the navigation view.
    /// Required by IOnNavigationItemSelectedListener interface.
    /// </summary>
    public bool OnNavigationItemSelected(IMenuItem item)
    {
        try
        {
            // Currently not using NavigationView menu items directly
            // All menu actions are handled through MenuItemSelected
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
