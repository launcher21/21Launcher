using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;
using AndroidX.Fragment.App;
using Launcher21.Models.Apps;

namespace Launcher21
{
    public partial class MainActivity
    {
        // Constants
        private const int MaxQuickLaunchApps = 6;
        private const char QuickLaunchAppsSeparator = ';';
        private const string QuickLaunchAppsKey = "QuickLaunchApps";
        private const string UserSettingsStorageName = "UserSettings";
        private const int RestartDelayMilliseconds = 500;

        private void AddFavoriteAppsToPage()
        {
            try
            {
                var myFragContainer = FindViewById<FragmentContainerView>(Resource.Id.fragmentContainerMainForApps);
                if (myFragContainer is null)
                    return;

                if (AppLayout.AppsLaunchMode == AppLayout.AppsLaunchModes.Inside)
                {
                    myFragContainer.Visibility = ViewStates.Visible;
                    var myParentPage = new ModuleParentPageInfo(0, 0, 2, 2);

                    if (myAppsToLaunchInside is not null) myAppsToLaunchInside.AppStart -= AppStart;
                    myAppsToLaunchInside = new ApplicationApps(myParentPage, true, false, false, AppLayout.AppModuleFrameStyle.none);

                    var launchTx = SupportFragmentManager.BeginTransaction();
                    if (SupportFragmentManager.FindFragmentByTag("myLaunchApps") is { } oldLaunchApps)
                        launchTx.Remove(oldLaunchApps);
                    launchTx.Add(myFragContainer.Id, myAppsToLaunchInside, "myLaunchApps")
                        .Commit();

                    myAppsToLaunchInside.SetVisibleToUser(true);

                    myAppsToLaunchInside.AppStart -= AppStart;
                    myAppsToLaunchInside.AppStart += AppStart;
                }
                else
                {
                    myFragContainer.Visibility = ViewStates.Gone;

                    var existingFragment = SupportFragmentManager.FindFragmentByTag("myLaunchApps");
                    if (existingFragment is not null)
                    {
                        SupportFragmentManager.BeginTransaction()
                            .Remove(existingFragment)
                            .CommitAllowingStateLoss();
                    }

                    if (myAppsToLaunchInside is not null)
                    {
                        myAppsToLaunchInside.AppStart -= AppStart;
                        myAppsToLaunchInside = null;
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void AppStart(object? sender, string packageName) => 
            SafeStartApp(packageName, nameof(AppStart));

        private void StartAppEvent(object? sender, string packageName) => 
            SafeStartApp(packageName, nameof(StartAppEvent));

        private void SafeStartApp(string packageName, string callerName)
        {
            try
            {
                StartApp(packageName);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SetActualQuickLaunchApp(string packageName)
        {
            try
            {
                var mySettings = new SimpleStorage(UserSettingsStorageName);
                var quickStartApps = GetQuickLaunchApps(mySettings);

                int existingIndex = quickStartApps.IndexOf(packageName);

                if (existingIndex >= 0)
                {
                    // Move existing app to front
                    string temp = quickStartApps[existingIndex];
                    quickStartApps.RemoveAt(existingIndex);
                    quickStartApps.Insert(0, temp);
                }
                else
                {
                    // Add new app to front and keep only max recent apps
                    quickStartApps.Insert(0, packageName);
                    if (quickStartApps.Count > MaxQuickLaunchApps)
                    {
                        quickStartApps.RemoveRange(MaxQuickLaunchApps, quickStartApps.Count - MaxQuickLaunchApps);
                    }
                }

                SaveQuickLaunchApps(mySettings, quickStartApps);
                InitQuickLaunchApps();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private List<string> GetQuickLaunchApps(SimpleStorage settings)
        {
            var savedApps = settings.Get(QuickLaunchAppsKey, string.Empty)
                .Split(new[] { QuickLaunchAppsSeparator }, StringSplitOptions.RemoveEmptyEntries)
                .ToList();

            if (savedApps.Count == 0)
            {
                return GetDefaultQuickLaunchApps();
            }

            if (savedApps.Count < MaxQuickLaunchApps)
            {
                var defaults = GetDefaultQuickLaunchApps();
                foreach (var pkg in defaults)
                {
                    if (savedApps.Count >= MaxQuickLaunchApps)
                        break;
                    if (!savedApps.Contains(pkg))
                        savedApps.Add(pkg);
                }
            }

            return savedApps;
        }
        
        /// <summary>
        /// Returns a list of default apps to show in QuickLaunch when no apps have been started yet.
        /// Tries to find common system apps like Phone, Messages, Browser, Camera, and Settings.
        /// </summary>
        private List<string> GetDefaultQuickLaunchApps()
        {
            var defaultApps = new List<string>();
            
            // Check if DataPoolApps is initialized
            if (DataPoolApps.Apps is null || DataPoolApps.Apps.Count == 0)
            {
                return defaultApps;
            }
            
            // Common package names for essential apps (in order of priority)
            var commonPackages = new[]
            {
                // Phone
                "com.google.android.dialer",
                "com.android.dialer",
                "com.samsung.android.dialer",
                "com.oneplus.dialer",
                "com.miui.phone",
                "com.huawei.contacts",
                "com.sonymobile.android.dialer",
                "com.motorola.contacts",
                "com.coloros.contacts",
                "com.bbk.contacts",

                // Messages
                "com.google.android.apps.messaging",
                "com.android.mms",
                "com.samsung.android.messaging",
                "com.oneplus.mms",
                "com.sonymobile.android.messaging",
                "com.oppo.mms",
                "com.coloros.mms",

                // Browser
                "com.android.chrome",
                "com.google.android.chrome",
                "com.samsung.android.app.sbrowser",
                "com.mi.globalbrowser",
                "com.huawei.browser",
                "com.android.browser",
                "com.opera.mini.native",

                // Camera
                "com.google.android.GoogleCamera",
                "com.android.camera2",
                "com.samsung.android.camera",
                "com.oneplus.camera",
                "com.miui.camera",
                "com.android.camera",
                "com.huawei.camera",
                "com.sony.android.camera",
                "com.sonyericsson.android.camera",
                "com.motorola.camera2",
                "com.motorola.camera",
                "com.coloros.camera",
                "com.oppo.camera",

                // Calculator
                "com.google.android.calculator",
                "com.android.calculator2",
                "com.sec.android.app.calculator",
                "com.miui.calculator",
                "com.huawei.calculator",
                "com.oneplus.calculator",
                "com.coloros.calculator",
                "com.vivo.calculator",
                "com.sonymobile.android.calculator",
                "com.motorola.calculator",

                // Gallery/Photos
                "com.google.android.apps.photos",
                "com.samsung.android.gallery3d",
                "com.miui.gallery",
                "com.oneplus.gallery",
                "com.huawei.photos",
                "com.android.gallery3d",
                "com.sonyericsson.album",
                "com.motorola.gallery3d",
                "com.coloros.gallery3d",

                // Email
                "com.google.android.gm",
                "com.samsung.android.email.provider",

                // Play Store
                "com.android.vending",

                // Social Media / Messaging
                "com.whatsapp",
                "org.telegram.messenger",
                "org.thoughtcrime.securesms",
                "com.instagram.android",
                "com.facebook.katana",
                "com.twitter.android",
                "com.snapchat.android",
                "com.google.android.youtube",
                "com.zhiliaoapp.musically",
                "com.linkedin.android",
                "com.pinterest",
                "com.reddit.frontpage",
                "com.discord"
            };
            
            // Find available apps from the common packages list
            foreach (var packageName in commonPackages)
            {
                if (defaultApps.Count >= MaxQuickLaunchApps)
                    break;
                
                var app = DataPoolApps.Apps.Find(x => x.PackageName == packageName);
                if (app is not null && !defaultApps.Contains(packageName))
                {
                    defaultApps.Add(packageName);
                }
            }
            
            // If we still don't have enough apps, add the first available apps
            if (defaultApps.Count < MaxQuickLaunchApps)
            {
                
                foreach (var app in DataPoolApps.Apps.Where(a => !defaultApps.Contains(a.PackageName)))
                {
                    if (defaultApps.Count >= MaxQuickLaunchApps)
                        break;
                    
                    defaultApps.Add(app.PackageName);
                }
            }
            
            return defaultApps;
        }

        private void SaveQuickLaunchApps(SimpleStorage settings, List<string> apps)
        {
            settings.Put(QuickLaunchAppsKey, string.Join(QuickLaunchAppsSeparator.ToString(), apps));
        }

        private void CleanupUninstalledApps(SimpleStorage settings)
        {
            if (DataPoolApps.Apps is null) return;

            var storedApps = settings.Get(QuickLaunchAppsKey, string.Empty)
                .Split(new[] { QuickLaunchAppsSeparator }, StringSplitOptions.RemoveEmptyEntries)
                .ToList();

            var cleanedApps = storedApps
                .Where(pkg => DataPoolApps.Apps.Any(a => a.PackageName == pkg))
                .ToList();

            if (cleanedApps.Count < storedApps.Count)
                SaveQuickLaunchApps(settings, cleanedApps);
        }

        private void InitQuickLaunchApps(bool setVisible = true)
        {
            RunOnUiThread(() =>
            {
                try
                {
                    var buttons = GetQuickLaunchButtons();

                    if (!setVisible)
                    {
                        HideButtons(buttons);
                        return;
                    }

                    // Check if DataPoolApps is initialized and has apps
                    if (DataPoolApps.Apps is null || DataPoolApps.Apps.Count == 0)
                    {
                        HideButtons(buttons);
                        return;
                    }

                    var mySettings = new SimpleStorage(UserSettingsStorageName);
                    CleanupUninstalledApps(mySettings);
                    var quickStartApps = GetQuickLaunchApps(mySettings);
                    bool isLandscape = AppLayout.AppSize!.Orientation != Android.Content.Res.Orientation.Portrait;

                    int visibleButtonCount = SetupButtons(buttons, quickStartApps, isLandscape);

                    // Clear all button backgrounds to avoid stale LineLeft borders from previous state
                    foreach (var btn in buttons)
                        btn?.SetBackgroundColor(Android.Graphics.Color.Transparent);

                    // Set left-border separator on the leftmost visible button
                    if (visibleButtonCount > 0 && visibleButtonCount <= buttons.Length)
                    {
                        var lastButton = buttons[visibleButtonCount - 1];
                        lastButton?.SetBackgroundResource(Resource.Drawable.LineLeft);
                    }

                    // Register click handlers
                    RegisterButtonClickHandlers(buttons);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        private ImageView[] GetQuickLaunchButtons()
        {
            return new ImageView[]
            {
                FindViewById<ImageView>(Resource.Id.AppQuickLaunchButton0)!,
                FindViewById<ImageView>(Resource.Id.AppQuickLaunchButton1)!,
                FindViewById<ImageView>(Resource.Id.AppQuickLaunchButton2)!,
                FindViewById<ImageView>(Resource.Id.AppQuickLaunchButton3)!,
                FindViewById<ImageView>(Resource.Id.AppQuickLaunchButton4)!,
                FindViewById<ImageView>(Resource.Id.AppQuickLaunchButton5)!
            };
        }

        private void HideButtons(ImageView[] buttons)
        {
            foreach (var button in buttons)
            {
                if (button is not null)
                    button.Visibility = ViewStates.Gone;
            }
        }

        private int SetupButtons(ImageView[] buttons, List<string> quickStartApps, bool isLandscape)
        {
            int visibleButtonCount = 0;
            int settingsMax = isLandscape
                ? (AppLayout.storageUserSettings?.Get("QuickLaunchCountLandscape", 6) ?? 6)
                : (AppLayout.storageUserSettings?.Get("QuickLaunchCountPortrait", 2) ?? 2);
            int maxQuickLaunch = Math.Min(settingsMax, buttons.Length);

            for (int i = 0; i < buttons.Length; i++)
            {
                if (buttons[i] is null)
                    continue;

                bool shouldShow = i < quickStartApps.Count &&
                                  !string.IsNullOrEmpty(quickStartApps[i]) &&
                                  i < maxQuickLaunch;

                if (shouldShow)
                {
                    var appItem = DataPoolApps.Apps!.Find(x => x.PackageName == quickStartApps[i]);
                    if (appItem is not null)
                    {
                        buttons[i].SetImageDrawable(DataPoolApps.GetAppIcon(appItem.PackageName));
                        buttons[i].Visibility = ViewStates.Visible;
                        visibleButtonCount++;
                    }
                    else
                    {
                        buttons[i].Visibility = ViewStates.Gone;
                    }
                }
                else
                {
                    buttons[i].Visibility = ViewStates.Gone;
                }
            }

            return visibleButtonCount;
        }

        private void RegisterButtonClickHandlers(ImageView[] buttons)
        {
            foreach (var button in buttons)
            {
                if (button is not null)
                {
                    button.Click -= QuickLaunchAppClick;
                    button.Click += QuickLaunchAppClick;
                    button.LongClick -= QuickLaunchAppLongClick;
                    button.LongClick += QuickLaunchAppLongClick;
                }
            }
        }

        private void QuickLaunchAppClick(object? sender, EventArgs e)
        {
            try
            {
                if (sender is not ImageView myView)
                    return;

                int buttonIndex = GetButtonIndex(myView.Id);
                if (buttonIndex < 0)
                    return;

                var mySettings = new SimpleStorage(UserSettingsStorageName);
                var quickStartApps = GetQuickLaunchApps(mySettings);

                if (buttonIndex < quickStartApps.Count)
                {
                    StartApp(quickStartApps[buttonIndex]);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void QuickLaunchAppLongClick(object? sender, Android.Views.View.LongClickEventArgs e)
        {
            try
            {
                e.Handled = true;

                if (sender is not ImageView myView)
                    return;

                int buttonIndex = GetButtonIndex(myView.Id);
                if (buttonIndex < 0)
                    return;

                var mySettings = new SimpleStorage(UserSettingsStorageName);
                var quickStartApps = GetQuickLaunchApps(mySettings);

                if (buttonIndex >= quickStartApps.Count)
                    return;

                quickStartApps.RemoveAt(buttonIndex);
                SaveQuickLaunchApps(mySettings, quickStartApps);
                InitQuickLaunchApps();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private int GetButtonIndex(int resourceId)
        {
            return resourceId switch
            {
                Resource.Id.AppQuickLaunchButton0 => 0,
                Resource.Id.AppQuickLaunchButton1 => 1,
                Resource.Id.AppQuickLaunchButton2 => 2,
                Resource.Id.AppQuickLaunchButton3 => 3,
                Resource.Id.AppQuickLaunchButton4 => 4,
                Resource.Id.AppQuickLaunchButton5 => 5,
                _ => -1
            };
        }

        private void StartApp(string packageName)
        {
            try
            {
                var intent = PackageManager?.GetLaunchIntentForPackage(packageName);
                if (intent is null)
                    return;

                ConfigureIntentForLaunchMode(intent);

                SetActualQuickLaunchApp(packageName);

                var notifications = new AppNotifications();
                notifications.RemoveNotifications(packageName);
                AppsCheckNotifications();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ConfigureIntentForLaunchMode(Intent intent)
        {
            switch (AppLayout.AppsLaunchMode)
            {
                case AppLayout.AppsLaunchModes.Normal:
                    StartActivity(intent);
                    break;

                case AppLayout.AppsLaunchModes.Inside:
                    var launchOpts = ActivityOptions.MakeBasic();
                    launchOpts!.SetLaunchBounds(AppLayout.AppSize!.AppsLaunchRect);
                    intent.AddFlags(ActivityFlags.NewTask);
                    intent.AddFlags(ActivityFlags.ReorderToFront);
                    intent.AddFlags(ActivityFlags.ResetTaskIfNeeded);
                    StartActivity(intent, launchOpts.ToBundle());
                    break;

                case AppLayout.AppsLaunchModes.SideBySide:
                    intent.AddCategory(Intent.CategoryLauncher);
                    intent.AddFlags(ActivityFlags.LaunchAdjacent);
                    intent.AddFlags(ActivityFlags.NewTask);
                    StartActivity(intent);
                    break;
            }
        }

        private async void RestartApp(bool withInitData = false, int jumpPage = 0)
        {
            try
            {
                // Guard against concurrent restarts
                if (_isRestarting)
                    return;
                _isRestarting = true;

                // Cancel any pending PostDelayed callbacks from a previous restart
                // and dispose old Handler to free its GREF
                _restartHandler?.RemoveCallbacksAndMessages(null);
                _restartHandler?.Dispose();
                _restartHandler = new Handler(Android.OS.Looper.MainLooper!);

                TimersStartStop(false);
                SetVisibleToUserLastCall = DateTime.MinValue;

                if (withInitData)
                {
                    await InitData();
                }

                // Stop fragment-internal timers by marking all containers as invisible
                // before tearing them down. Without this, timers in child fragments
                // (e.g. DevicesOverview._refreshTimer) keep firing on disposed views.
                StopPageContainerVisibility();

                // Unsubscribe events on old page containers before they become orphaned
                UnregisterPageContainerEvents();

                // ? FIX: Remove all fragments from FragmentManager, then dispose Java wrappers
                // to free GREFs. The order is critical:
                //   1. Remove from FragmentManager (so Android no longer references them)
                //   2. ExecutePendingTransactions (so removals are fully processed)
                //   3. Dispose C# wrappers (severs Java bridge, frees GREFs)
                // Reversing this order causes Use-After-Dispose crashes.
                RemoveAllFragmentsAndDisposeOldResources();

                // Synchronous GC.Collect()
                // released the bulk of GREFs via explicit Dispose(). This just
                // reclaims the small number of remaining weak-referenced wrappers.
                // WaitForPendingFinalizers runs on a background thread because
                // the few remaining finalizers (misc Java callbacks) call JNI.
                GC.Collect();
                _ = Task.Run(() =>
                {
                    try
                    {
                        GC.WaitForPendingFinalizers();
                        GC.Collect();
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });

                _ = InitContent(true);

                // CRITICAL: Show the cover screen properly before hiding the main frame.
                // Without this, if a previous HideCoverScreen animation (1.2 s) is still
                // running, coverView.Alpha is an intermediate value (e.g. 0.3f) and
                // coverScreenVisible is already false. The later ShowHideCoverScreen(false)
                // then calls ShouldUpdateCoverScreen which returns false (because
                // coverScreenVisible == false AND coverView.Alpha != 0f), so
                // HideCoverScreen is never called, mainFrame stays Invisible, and the
                // screen appears frozen.
                ResetCoverScreenForRestart();

                _restartHandler.PostDelayed(() =>
                {
                    try
                    {
                        int targetPage = jumpPage < myPageContainers!.Count ? jumpPage : 0;
                        NavigateToPage(targetPage);

                        _restartHandler?.PostDelayed(() =>
                        {
                            try
                            {
                                ShowHideCoverScreen(false, 1.2, false);
                            }
                            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        }, 200);
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    finally
                    {
                        // Always reset the flag so the next restart is not blocked.
                        // Previously this was in the inner PostDelayed's finally,
                        // which was never reached if _restartHandler became null.
                        _isRestarting = false;
                    }
                }, RestartDelayMilliseconds);
            }
            catch (Exception)
            {
                _isRestarting = false;
            }
        }

        /// <summary>
        /// Resets the cover screen to a clean, fully-visible state before a restart.
        /// Cancels any running fade-out ObjectAnimator from a previous restart so that
        /// coverView.Alpha is deterministic (1f) and coverScreenVisible is true.
        /// This guarantees that the later ShowHideCoverScreen(false) call passes
        /// ShouldUpdateCoverScreen and actually reveals the main frame.
        /// </summary>
        private void ResetCoverScreenForRestart()
        {
            try
            {
                // Cancel any running cover screen fade-out animator first.
                // Without this, the old animator keeps setting coverView.Alpha to
                // intermediate values and its AnimationEnd callback will set
                // coverView.Visibility = Gone at the wrong time.
                if (_coverScreenAnimator is not null)
                {
                    _coverScreenAnimator.Cancel();
                    _coverScreenAnimator.Dispose();
                    _coverScreenAnimator = null;
                }

                var coverView = FindViewById<LinearLayout>(Resource.Id.LayoutMainLayoutCover);
                if (coverView is not null)
                {
                    coverView.Alpha = 1f;
                    coverView.Visibility = ViewStates.Visible;
                }

                var mainFrame = FindViewById<View>(Resource.Id.constraintLayoutMainInner);
                if (mainFrame is not null)
                {
                    mainFrame.Visibility = ViewStates.Invisible;
                }

                coverScreenVisible = true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Removes all fragments from the FragmentManager, waits for transactions to complete,
        /// then disposes old Java wrappers (ViewPager adapter, page containers, fragments)
        /// to free GREFs and prevent the GREF death spiral.
        /// 
        /// CRITICAL: Collects fragments RECURSIVELY through all ChildFragmentManager levels.
        /// SupportFragmentManager.Fragments only returns top-level fragments (PageContainers
        /// and module fragments like Home, Info, etc.), but NOT their children added via
        /// ChildFragmentManager (HomeStart, HomeStartClock, InfoWeather, MediaTV, DevicesList,
        /// etc.). Without recursive collection, these child fragments leak ~20-30 GREFs per
        /// restart until the ~46,800 limit is hit.
        /// 
        /// Order is critical - Dispose MUST happen AFTER the FragmentManager no longer
        /// references the objects, otherwise Android crashes with Use-After-Dispose.
        /// </summary>
        private void RemoveAllFragmentsAndDisposeOldResources()
        {
            try
            {
                var fragmentManager = SupportFragmentManager;

                // --- Phase 1: Recursively collect ALL fragments at ALL nesting levels ---
                var allFragments = new List<AndroidX.Fragment.App.Fragment>();
                foreach (var fragment in fragmentManager.Fragments)
                {
                    if (fragment is null || IsSettingsOrDialogFragment(fragment))
                        continue;
                    try { CollectFragmentsRecursive(fragment.ChildFragmentManager, allFragments); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    allFragments.Add(fragment);
                }

                // --- Phase 1.5: Collect fragment root views BEFORE removal ---
                // After Remove+ExecutePendingTransactions the fragment's View property
                // returns null, so we must grab the references now.
                // We only need top-level views because DisposeViewHierarchy recurses
                // into children (which includes child-fragment views).
                //
                // IMPORTANT: Only collect views from main-app fragment types.
                // Settings dialog fragments (SettingsGeneral, SettingsPage, SettingsNavTargets)
                // share MainActivity's SupportFragmentManager via ViewPagerPageAdapter(mainActivity)
                // but their views may still be referenced by a dismissing Dialog's animation.
                // Calling DisposeViewHierarchy on them causes ObjectDisposedException /
                // JavaProxyThrowable when the dismiss animation callbacks reach the disposed proxy.
                var fragmentViews = new List<View>();
                foreach (var fragment in fragmentManager.Fragments)
                {
                    try
                    {
                        if (fragment is PageContainer or ApplicationApps && fragment.View is { } v)
                            fragmentViews.Add(v);
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }

                // --- Phase 2: Detach the ViewPager adapter ---
                var viewPager = MainViewPager;
                ViewPagerPageAdapter? oldAdapter = viewPager?.Adapter as ViewPagerPageAdapter;
                if (viewPager is not null)
                {
                    viewPager.Adapter = null;
                }

                // --- Phase 3: Remove top-level fragments from FragmentManager ---
                var transaction = fragmentManager.BeginTransaction();
                foreach (var fragment in fragmentManager.Fragments.ToList())
                {
                    if (fragment is not null && !IsSettingsOrDialogFragment(fragment))
                    {
                        transaction.Remove(fragment);
                    }
                }
                transaction.CommitAllowingStateLoss();
                try { fragmentManager.ExecutePendingTransactions(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                // --- Phase 4: Dispose Java wrappers (FM no longer references them) ---

                try { oldAdapter?.Dispose(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                if (myPageContainers is not null)
                {
                    myPageContainers.Clear();
                }

                if (myAppsToLaunchInside is not null)
                {
                    myAppsToLaunchInside.AppStart -= AppStart;
                    myAppsToLaunchInside = null;
                }

                foreach (var fragment in allFragments)
                {
                    try { fragment?.Dispose(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }

                // --- Phase 5: Dispose fragment VIEW HIERARCHIES ---
                // THIS is the critical fix for the GREF death spiral.
                // Disposing fragments only releases ~50 GREFs (one per fragment).
                // But each fragment's view tree contains hundreds of Views,
                // RecyclerView Adapters, LayoutManagers, and ViewHolders -
                // each holding its own GREF. Without explicit disposal these
                // accumulate across restarts until the ~46,800 limit is hit,
                // triggering the endless GC loop seen in the logs.
                foreach (var rootView in fragmentViews)
                {
                    DisposeViewHierarchy(rootView);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Recursively disposes a view hierarchy to release Java GREFs.
        /// Processes children bottom-up so child views are freed before parents.
        /// Handles RecyclerView specially: detaches Adapter and LayoutManager
        /// first (which unbinds ViewHolders) before disposing them.
        /// </summary>
        private static void DisposeViewHierarchy(View? rootView)
        {
            if (rootView is null)
                return;

            try
            {
                // RecyclerView: detach adapter+layoutmanager before traversing children
                // so ViewHolders are unbound and their views become simple children.
                if (rootView is AndroidX.RecyclerView.Widget.RecyclerView rv)
                {
                    try
                    {
                        var adapter = rv.GetAdapter();
                        rv.SetAdapter(null);
                        try { adapter?.Dispose(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                    try
                    {
                        var lm = rv.GetLayoutManager();
                        rv.SetLayoutManager(null);
                        try { lm?.Dispose(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }

                // Recurse into children (bottom-up: dispose leaves first)
                if (rootView is ViewGroup group)
                {
                    for (int i = group.ChildCount - 1; i >= 0; i--)
                    {
                        try
                        {
                            DisposeViewHierarchy(group.GetChildAt(i));
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    }

                    try { group.RemoveAllViews(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }

                try { rootView.Dispose(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Recursively collects all fragments from a FragmentManager and its
        /// children's ChildFragmentManagers. Collects depth-first (leaves first)
        /// so that child fragments are disposed before their parents.
        /// </summary>
        private static bool IsSettingsOrDialogFragment(AndroidX.Fragment.App.Fragment fragment) =>
            fragment is AndroidX.Fragment.App.DialogFragment
            || fragment.GetType().Name.StartsWith("Settings", StringComparison.Ordinal);

        private static void CollectFragmentsRecursive(
            AndroidX.Fragment.App.FragmentManager fm,
            List<AndroidX.Fragment.App.Fragment> result)
        {
            foreach (var fragment in fm.Fragments)
            {
                if (fragment is null)
                    continue;

                // Recurse into child fragment manager first (depth-first)
                try
                {
                    CollectFragmentsRecursive(fragment.ChildFragmentManager, result);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                result.Add(fragment);
            }
        }

        public void AppsCheckNotifications()
        {
            try
            {
                if (myPageContainers is null)
                    return;

                foreach (var page in myPageContainers)
                {
                    page.Container?.AppsCheckNotifications();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Performs an internal restart without recreating the Activity.
        /// Tears down all fragments/pages and reinitialises them in-place.
        /// </summary>
        private void SoftRestart(int jumpPage = 0)
        {
            if (_isRestarting || _softRestartPosted)
            {
                _softRestartPending = true;
                _softRestartPendingPage = jumpPage;
                return;
            }

            // Defer so a running fragment transaction (e.g. dialog dismiss) completes first.
            _softRestartPosted = true;
            new Handler(Android.OS.Looper.MainLooper!).Post(() =>
            {
                _softRestartPosted = false;
                SoftRestartCore(jumpPage);
            });
        }

        private async void SoftRestartCore(int jumpPage)
        {
            if (_isRestarting) return;
            _isRestarting = true;
            try
            {
                _restartHandler?.RemoveCallbacksAndMessages(null);
                _restartHandler?.Dispose();
                _restartHandler = new Handler(Android.OS.Looper.MainLooper!);

                TimersStartStop(false);
                SetVisibleToUserLastCall = DateTime.MinValue;
                ShowSoftRestartCover();

                StopPageContainerVisibility();
                UnregisterPageContainerEvents();
                RemoveAllFragmentsAndDisposeOldResources();

                // Drop Glide's bitmap memory cache before GC.
                try { Launcher21.Helpers.GlideImageLoader.ClearMemoryCaches(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                GC.Collect();
                _ = Task.Run(() => { try { GC.WaitForPendingFinalizers(); GC.Collect(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); } });

                IsInitialized = false;
                SettingsInit();
                AppLayout.ClearStyleCache();
                SetAppLayout(isReset: true, SettingsChange: true, isInitilize: true, manageTimers: false);
                InitializePages();
                IsInitialized = true;

                await SetVisibleToUser();

                int targetPage = (myPageContainers is not null && jumpPage < myPageContainers.Count) ? jumpPage : 0;
                NavigateToPage(targetPage);

                _restartHandler.PostDelayed(() => { try { HideSoftRestartCover(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); } }, 300);
                TimersStartStop(true);
            }
            catch (Exception ex)
            {
                global::Launcher21.AppLog.Swallowed(ex);
                try
                {
                    if (myPageContainers is null || myPageContainers.Count == 0 || MainViewPager?.Adapter is null)
                    {
                        InitializePages();
                        IsInitialized = true;
                        NavigateToPage(0);
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { HideSoftRestartCover(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                TimersStartStop(true);
            }
            finally
            {
                _isRestarting = false;
                if (_softRestartPending)
                {
                    _softRestartPending = false;
                    SoftRestart(_softRestartPendingPage);
                }
            }
        }

        private void ShowSoftRestartCover()
        {
            RunOnUiThread(() =>
            {
                try
                {
                    var cv = FindViewById<LinearLayout>(Resource.Id.LayoutMainLayoutCover);
                    if (cv is null) return;
                    cv.SetBackgroundColor(AppLayout.AppStyle?.ColorBackground ?? Color.Black);
                    cv.Alpha = 1f;
                    cv.Visibility = ViewStates.Visible;

                    var loader = FindViewById<ImageView>(Resource.Id.imageViewMainCoverScreenLoader);
                    if (loader is not null)
                    {
                        loader.SetImageResource(Resource.Drawable.loading_ring_fast);
                        loader.SetLayerType(LayerType.Hardware, null);
                        var spin = ObjectAnimator.OfFloat(loader, "rotation", 0f, 360f);
                        if (spin is not null)
                        {
                            spin.SetDuration(2000);
                            spin.RepeatCount = ValueAnimator.Infinite;
                            spin.RepeatMode = ValueAnimatorRepeatMode.Restart;
                            spin.SetInterpolator(new Android.Views.Animations.LinearInterpolator());
                            try { spin.Start(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                            try { loader.Tag = spin; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        }
                        loader.Visibility = ViewStates.Visible;
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        private void HideSoftRestartCover()
        {
            RunOnUiThread(() =>
            {
                try
                {
                    var cv = FindViewById<LinearLayout>(Resource.Id.LayoutMainLayoutCover);
                    if (cv is null) return;

                    var loader = FindViewById<ImageView>(Resource.Id.imageViewMainCoverScreenLoader);
                    if (loader?.Tag is ObjectAnimator spin)
                    {
                        spin.Cancel();
                        spin.Dispose();
                        loader.Tag = null;
                        loader.SetLayerType(LayerType.None, null);
                        loader.Visibility = ViewStates.Gone;
                    }

                    var fadeOut = ObjectAnimator.OfFloat(cv, "alpha", 1f, 0f);
                    if (fadeOut is not null)
                    {
                        fadeOut.SetDuration(1200);
                        fadeOut.SetInterpolator(new Android.Views.Animations.DecelerateInterpolator(1.5f));
                        fadeOut.AnimationEnd += (s, e) => { try { cv.Visibility = ViewStates.Gone; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); } };
                        fadeOut.Start();
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }
    }
}
