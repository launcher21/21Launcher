using Android.OS;
using Android.Views;
using AndroidX.RecyclerView.Widget;
using AndroidX.ViewPager2.Widget;

namespace Launcher21;

public partial class MainActivity
{
    // Bottom navigation button resource IDs
    private static readonly int[] BottomNavigationButtonIds =
    [
        Resource.Id.bottomNavigationButton0,
        Resource.Id.bottomNavigationButton1,
        Resource.Id.bottomNavigationButton2,
        Resource.Id.bottomNavigationButton3,
        Resource.Id.bottomNavigationButton4,
        Resource.Id.bottomNavigationButton5
    ];

    /// <summary>
    /// Initializes bottom navigation button click handlers.
    /// </summary>
    private void InitBottomNavigationView()
    {
        try
        {
            foreach (int buttonId in BottomNavigationButtonIds)
            {
                RegisterBottomNavigationButton(buttonId);
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Registers click event handler for a bottom navigation button.
    /// </summary>
    private void RegisterBottomNavigationButton(int buttonId)
    {
        var button = FindViewById<ImageView>(buttonId);
        if (button is not null)
        {
            button.Click -= BottomNavigationNavigationItemSelected;
            button.Click += BottomNavigationNavigationItemSelected;
            button.LongClickable = true;
            button.LongClick -= BottomNavigationButtonLongClick;
            button.LongClick += BottomNavigationButtonLongClick;
        }
    }

    /// <summary>
    /// Opens the widget settings of the page belonging to the long-pressed bottom navigation button.
    /// </summary>
    private void BottomNavigationButtonLongClick(object? sender, View.LongClickEventArgs e)
    {
        e.Handled = true;
        try
        {
            if (sender is not ImageView button || AppLayout.PopUpShowing)
                return;

            int index = Array.IndexOf(BottomNavigationButtonIds, button.Id);
            if (index < 0)
                return;

            button.PerformHapticFeedback(FeedbackConstants.LongPress);
            ShowModuleSettings(index);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Stops any ongoing scroll/animation
    /// so that a subsequent SetCurrentItem is not silently dropped.
    /// Also ends any active fake-drag — ViewPager2 throws IllegalStateException from
    /// SetCurrentItem while IsFakeDragging is true, which our catch blocks swallow,
    /// leaving the pager permanently stuck until a Fragment reattach resets the state.
    /// </summary>
    private static void StopViewPagerScroll(ViewPager2 viewPager)
    {
        try
        {
            // End fake drag FIRST — SetCurrentItem throws (silently caught) when IsFakeDragging.
            if (viewPager.IsFakeDragging)
            {
                viewPager.EndFakeDrag();
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

        try
        {
            // ViewPager2 wraps a RecyclerView as its first child.
            // If a smooth-scroll animation is still settling, SetCurrentItem will be ignored.
            // Stopping the RecyclerView scroll clears that internal state.
            if (viewPager.GetChildAt(0) is RecyclerView recyclerView)
            {
                recyclerView.StopScroll();
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Returns the actually visible page position from ViewPager2's internal RecyclerView.
    /// Unlike <see cref="ViewPager2.CurrentItem"/> (which is updated immediately by SetCurrentItem
    /// before the scroll occurs), this reads the real physical scroll position from the LayoutManager.
    /// Returns -1 if the position cannot be determined.
    /// </summary>
    private static int GetViewPagerActualPosition(ViewPager2 viewPager)
    {
        try
        {
            if (viewPager.GetChildAt(0) is RecyclerView rv
                && rv.GetLayoutManager() is LinearLayoutManager lm)
            {
                return lm.FindFirstCompletelyVisibleItemPosition();
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        return -1;
    }

    /// <summary>
    /// Forces the ViewPager2's hardware compositor to render a fresh frame after the
    /// system has been idle for an extended period. After long idle the Choreographer
    /// throttles VSYNC callbacks and the ViewPager2's hardware layer keeps showing the
    /// previous frame, so SetCurrentItem updates the internal state but never triggers
    /// a visual page switch. Toggling the layer type to None and back drops the cached
    /// hardware-layer frame, and PostInvalidateOnAnimation guarantees that a Choreographer
    /// frame is scheduled even when VSYNC callbacks are currently throttled.
    /// (Empirically this is the same wake-up that happens implicitly when the
    /// NavigationMap WebView is created — Chromium re-initialises the GPU/Surface stack.)
    /// </summary>
    private static void WakeUpViewPagerCompositor(ViewPager2 viewPager)
    {
        try
        {
            // View.LayerType returns int, SetLayerType takes LayerType enum — explicit casts required.
            var previousLayerType = (LayerType)viewPager.LayerType;
            viewPager.SetLayerType(LayerType.None, null);
            viewPager.SetLayerType(previousLayerType, null);
            viewPager.PostInvalidateOnAnimation();

            // The ViewPager2 layer-toggle above already propagates an invalidate
            // through the entire subtree (RecyclerView + all fragment views).
            // Toggling the RecyclerView layer type separately drops its own hardware-layer
            // cache, but PostInvalidateOnAnimation on the RV is redundant — the VP2
            // animation frame already redraws RV and all children.
            if (viewPager.GetChildAt(0) is RecyclerView rv)
            {
                var previousRvLayerType = (LayerType)rv.LayerType;
                rv.SetLayerType(LayerType.None, null);
                rv.SetLayerType(previousRvLayerType, null);
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Last-resort scroll: bypasses ViewPager2's async machinery and tells the inner
    /// LinearLayoutManager directly to put <paramref name="targetPage"/> at offset 0.
    /// After long idle periods the LayoutManager has a stale measured width or a queued
    /// but never-processed scroll request, so SetCurrentItem (which only enqueues a
    /// smooth-scroll job through the ViewPager2 facade) is silently dropped — empirically
    /// the user sees nothing change until ~4 taps have stacked up enough work to force
    /// a relayout. ScrollToPositionWithOffset short-circuits that path.
    /// </summary>
    private static void ForceScrollLayoutManager(ViewPager2 viewPager, int targetPage)
    {
        try
        {
            if (viewPager.GetChildAt(0) is not RecyclerView rv) return;
            if (rv.GetLayoutManager() is not LinearLayoutManager lm) return;

            lm.ScrollToPositionWithOffset(targetPage, 0);
            rv.RequestLayout();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Navigates to the specified page in the ViewPager.
    /// </summary>
    /// <param name="viewPagerPage">The target page index.</param>
    /// <param name="doAnyway">Force navigation even if already on target page.</param>
    /// <param name="smoothScroll">When false, jumps instantly without animation.</param>
    private void NavigateToPage(int viewPagerPage, bool doAnyway = false, bool smoothScroll = true)
    {
        try
        {
            RunOnUiThread(() =>
            {
                try
                {
                    currentViewPagerPage = viewPagerPage;

                    ViewPager2? viewPager = MainViewPager;
                    if (viewPager is not null)
                    {
                        int targetPage = currentViewPagerPage;

                        // Always re-enable user input and stop any in-flight scroll,
                        // regardless of whether a page switch appears necessary.
                        // After a long idle period these can be in a stale state that
                        // causes SetCurrentItem to be silently dropped.
                        viewPager.UserInputEnabled = true;
                        StopViewPagerScroll(viewPager);

                        // Use the actual physical scroll position in addition to CurrentItem
                        // (which can be stale after idle) to decide whether navigation is needed.
                        int actualPos = GetViewPagerActualPosition(viewPager);
                        bool needsSwitch = viewPager.CurrentItem != targetPage
                                           || (actualPos >= 0 && actualPos != targetPage)
                                           || doAnyway;

                        // Pager stuck between two pages (e.g. smooth scroll interrupted by
                        // StopViewPagerScroll): no page is completely visible, but CurrentItem
                        // already equals the target, so SetCurrentItem would be ignored.
                        // Snap the inner RecyclerView directly back onto the target page.
                        if (!needsSwitch && actualPos < 0
                            && viewPager.GetChildAt(0) is RecyclerView stuckRv
                            && stuckRv.ChildCount > 0)
                        {
                            if (smoothScroll)
                                stuckRv.SmoothScrollToPosition(targetPage);
                            else
                                ForceScrollLayoutManager(viewPager, targetPage);
                        }

                        if (needsSwitch)
                        {
                            if (smoothScroll)
                            {
                                viewPager.SetCurrentItem(targetPage, true);
                            }
                            else
                            {
                                // Instant jump first (best case: no animation, immediate switch).
                                // If the RecyclerView layout state is stale the instant jump silently
                                // fails, so a non-smooth fallback fires after 1000 ms to correct it.
                                // Cancel any previously scheduled fallback to avoid stacking callbacks.
                                CancelNavigateFallback();

                                viewPager.Post(() =>
                                {
                                    try
                                    {
                                        // FAST PATH: das ist der Normalfall. Nur das Minimum machen,
                                        // damit der Tap sofort reagiert. KEIN RequestLayout/Invalidate,
                                        // KEIN ExecutePendingTransactions, KEIN ForceScrollLayoutManager
                                        // hier  diese Operationen kosten 1,52 s, blockieren den
                                        // UI-Thread und triggern die WebView-Re-Attach-Pipeline auf der
                                        // Application-Seite (sichtbar als 'setRequestedFrameRate' Spam).
                                        StopViewPagerScroll(viewPager);
                                        viewPager.SetCurrentItem(targetPage, false);
                                    }
                                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                });

                                if (_navigateFallbackHandler is null && Looper.MainLooper is not null)
                                {
                                    _navigateFallbackHandler = new Handler(Looper.MainLooper);
                                }

                                // Eskalationsstufen (alle laufen NUR, wenn pos != target):
                                //   80 ms   → günstige Recovery: Layer-Toggle + smooth scroll
                                //   400 ms  → mittel: ExecutePendingTransactions + smooth scroll
                                //   1200 ms → schwer: ForceScrollLayoutManager + smooth scroll
                                int[] retryDelays = { 80, 400, 1200 };
                                foreach (int delay in retryDelays)
                                {
                                    int capturedDelay = delay;
                                    var runnable = new Java.Lang.Runnable(() =>
                                    {
                                        try
                                        {
                                            if (viewPager.GetChildAt(0) is not RecyclerView rv)
                                                return;
                                            if (rv.ScrollState != RecyclerView.ScrollStateIdle)
                                                return;

                                            int pos = GetViewPagerActualPosition(viewPager);
                                            if (pos < 0 || pos == targetPage)
                                                return;

                                            StopViewPagerScroll(viewPager);
                                            viewPager.UserInputEnabled = true;

                                            if (capturedDelay >= 400)
                                            {
                                                // Mittlere/schwere Stufe: ggf. Fragment-Transaktionen
                                                // synchron flushen, damit der bereits ausgelöste
                                                // SetCurrentItem committet wird.
                                                try { SupportFragmentManager.ExecutePendingTransactions(); }
                                                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                            }

                                            if (capturedDelay >= 1200)
                                            {
                                                // Schwere Stufe: Compositor wecken und am LayoutManager
                                                // vorbei direkt scrollen. Zusaetzlich Fake-Drag, der
                                                // ScrollEventAdapter aus einem haengenden Drag/Settling-
                                                // Zustand zwingt - genau das Muster, bei dem CurrentItem
                                                // sich aendert aber die innere RecyclerView pos=4 behaelt.
                                                WakeUpViewPagerCompositor(viewPager);
                                                try
                                                {
                                                    if (viewPager.IsFakeDragging)
                                                        viewPager.EndFakeDrag();
                                                    if (viewPager.BeginFakeDrag())
                                                    {
                                                        viewPager.FakeDragBy(1f);
                                                        viewPager.FakeDragBy(-1f);
                                                        viewPager.EndFakeDrag();
                                                    }
                                                }
                                                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                                ForceScrollLayoutManager(viewPager, targetPage);
                                            }

                                            // Smooth-Scroll-Pfad weckt den inneren RecyclerView
                                            // empirisch zuverlässig auf, ohne den UI-Thread spürbar
                                            // zu blockieren.
                                            viewPager.SetCurrentItem(targetPage, true);
                                        }
                                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                    });

                                    _navigateFallbackRunnables.Add(runnable);
                                    _navigateFallbackHandler?.PostDelayed(runnable, delay);
                                }

                                // Keep the legacy single-shot field pointing at the last runnable
                                // so existing code paths that inspect it keep working.
                                _navigateFallbackRunnable = _navigateFallbackRunnables.Count > 0
                                    ? _navigateFallbackRunnables[^1]
                                    : null;
                            }
                        }
                    }
                    // SetVisibleToUser nicht hier aufrufen: MainViewPageSelected
                    // (ViewPager2 PageChange Callback) triggert das ohnehin nach dem
                    // Page-Wechsel. Doppelter Aufruf erzeugt eine zweite synchrone
                    // RunOnUiThread-Schachtelung pro Tap und blockiert den UI-Thread.
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Cancels any pending navigation fallback callback to prevent stacking.
    /// </summary>
    private void CancelNavigateFallback()
    {
        try
        {
            if (_navigateFallbackHandler is not null)
            {
                foreach (var runnable in _navigateFallbackRunnables)
                {
                    try { _navigateFallbackHandler.RemoveCallbacks(runnable); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }
            }
            _navigateFallbackRunnables.Clear();
            _navigateFallbackRunnable = null;
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Switches to the first activity/page.
    /// </summary>
    private void SwitchToFirstActivity()
    {
        try
        {
            NavigateToPage(0, smoothScroll: false);

            // Also reset the modules (e.g. slideshow) of the first page to their first entry
            if (MainViewPager?.Adapter is ViewPagerPageAdapter adapter && adapter.AdapterFragments.Count > 0)
            {
                int containerIndex = adapter.AdapterFragments[0].Name.ToLower() switch
                {
                    "page100" => 0,
                    "page200" => 1,
                    "page300" => 2,
                    "page400" => 3,
                    "page500" => 4,
                    "page600" => 5,
                    _ => -1
                };
                if (myPageContainers is not null && containerIndex >= 0 && containerIndex < myPageContainers.Count)
                {
                    myPageContainers[containerIndex]?.Container?.SwitchToFirstModule();
                }
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Switches to the next or previous activity/page.
    /// </summary>
    /// <param name="reverse">True to go to previous, false to go to next.</param>
    /// <returns>True if the switch was handled.</returns>
    private bool SwitchActivity(bool reverse = false)
    {
        try
        {
            if (AppLayout.VideoShowingFullScreen)
                return false;

            var viewPager = MainViewPager;
            if (viewPager?.Adapter is not ViewPagerPageAdapter adapter)
                return false;

            // Try to switch module within current page
            bool isHandled = TrySwitchCurrentModule(viewPager, adapter, reverse);

            // If not handled, try to switch between pages
            if (!isHandled && adapter.ItemCount > 1)
            {
                isHandled = TrySwitchPage(viewPager, adapter, reverse);
            }

            return isHandled;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Tries to switch module within the current page.
    /// </summary>
    private bool TrySwitchCurrentModule(ViewPager2 viewPager, ViewPagerPageAdapter adapter, bool reverse)
    {
        try
        {
            int currentItem = viewPager.CurrentItem;
            if (currentItem >= adapter.AdapterFragments.Count)
                return false;

            int containerIndex = adapter.AdapterFragments[currentItem].Name.ToLower() switch
            {
                "page100" => 0,
                "page200" => 1,
                "page300" => 2,
                "page400" => 3,
                "page500" => 4,
                "page600" => 5,
                _ => -1
            };

            return myPageContainers is not null &&
                   containerIndex >= 0 && 
                   containerIndex < myPageContainers.Count &&
                   myPageContainers[containerIndex]?.Container is not null &&
                   myPageContainers[containerIndex]!.Container!.SwitchModule(reverse);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Tries to switch to the next or previous page.
    /// </summary>
    private static bool TrySwitchPage(ViewPager2 viewPager, ViewPagerPageAdapter adapter, bool reverse)
    {
        try
        {
            int currentItem = viewPager.CurrentItem;
            int targetItem = reverse ? currentItem - 1 : currentItem + 1;

            if (targetItem < 0 || targetItem >= adapter.ItemCount)
                return false;

            viewPager.SetCurrentItem(targetItem, true);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Initializes all pages in the ViewPager.
    /// </summary>
    /// <returns>True if at least one page was initialized.</returns>
    private bool PagesInit()
    {
        try
        {
            myPageContainers = [];

            Pages myPages = new();
            int pageCount = myPages.GetVisiblePageCount();

            var viewPager = MainViewPager;
            if (viewPager is null)
                return false;

            // Unregister previous page change callback to prevent accumulation
            if (_currentPageChangeCallback is not null)
            {
                viewPager.UnregisterOnPageChangeCallback(_currentPageChangeCallback);
                _currentPageChangeCallback?.Dispose();
                _currentPageChangeCallback = null;
            }

            // Detach old adapter (disposal is handled by RemoveAllFragmentsAndDisposeOldResources
            // during restart, or by GC during normal operation)
            viewPager.Adapter = null;

            ViewPagerPageAdapter curAdapter = new(this);
            viewPager.Adapter = curAdapter;
            Helpers.ViewPagerTouchGuard.Attach(viewPager);

            // OffscreenPageLimit dynamisch anhand Geräte-Leistungsindex (RAM, CPU, Memory-Class).
            // Schwache Geräte: 1 (lazy, spart RAM). Starke Geräte: bis zu 6 (smoother Swipe).
            // OffscreenPageLimit=pageCount würde alle Fragmente sofort beim Start instanziieren
            // (NavigationMap WebView, ApplicationApps Icon-Loading, ...) und kann auf Geräten
            // mit vielen installierten Apps zu OOM-Crashes führen.
            viewPager.OffscreenPageLimit = Helpers.DevicePerformance.RecommendedMainOffscreenPageLimit;

            _currentPageChangeCallback = new ViewPagerPageChangeCallBack(pageCount - 1);
            _currentPageChangeCallback.PageSelected -= MainViewPageSelected;
            _currentPageChangeCallback.PageSelected += MainViewPageSelected;
            viewPager.RegisterOnPageChangeCallback(_currentPageChangeCallback);

            myPages.PageList.Sort((e1, e2) => e1.Position.CompareTo(e2.Position));

            int position = 0;
            foreach (Page myPage in myPages.PageList.Where(p => p.Visible))
            {
                PageAdd(myPage.Id, position);
                position++;
            }

            PageContainerSetEvents();
            BottomNavigationInitButtons(myPages);
            InitQuickLaunchApps();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Adds a new page to the ViewPager.
    /// </summary>
    /// <param name="pageID">The page identifier.</param>
    /// <param name="position">The position in the ViewPager (-1 for end).</param>
    /// <returns>True if the page was added successfully.</returns>
    private bool PageAdd(int pageID, int position)
    {
        try
        {
            var viewPager = MainViewPager;
            if (viewPager?.Adapter is not ViewPagerPageAdapter curAdapter)
                return false;

            if (position == -1)
                position = curAdapter.ItemCount;

            PageContainer myPageContainer = new(pageID);
            curAdapter.AddFragment(myPageContainer, $"page{pageID}", position);

            if (myPageContainers is not null)
            {
                myPageContainers.Add(new PageContainerInfo(myPageContainer, pageID, position));
            }

            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Removes a page from the ViewPager.
    /// </summary>
    /// <param name="pageID">The page identifier to remove.</param>
    /// <param name="doNavigationInit">Whether to restart the app after removal.</param>
    /// <returns>True if the page was removed successfully.</returns>
    private bool PageRemove(int pageID, bool doNavigationInit = true)
    {
        try
        {
            var viewPager = MainViewPager;
            if (viewPager?.Adapter is not ViewPagerPageAdapter curAdapter)
                return false;

            curAdapter.RemoveFragment($"page{pageID}");

            if (myPageContainers is not null)
            {
                var containerToRemove = myPageContainers.Find(x => x.ID == pageID);
                if (containerToRemove is not null)
                {
                    myPageContainers.Remove(containerToRemove);
                }
            }

            if (doNavigationInit)
            {
                SoftRestart();
            }

            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Initializes bottom navigation buttons with page icons.
    /// </summary>
    /// <param name="listPages">The list of pages to display.</param>
    private void BottomNavigationInitButtons(Pages listPages)
    {
        try
        {
            if (myPageContainers is null)
                return;

            myPageContainers.Sort((e1, e2) => e1.ViewPagerPosition.CompareTo(e2.ViewPagerPosition));

            int buttonIndex = 0;
            foreach (PageContainerInfo myPageContainer in myPageContainers)
            {
                if (buttonIndex >= BottomNavigationButtonIds.Length)
                    break;

                Page? myPage = listPages.GetPage(myPageContainer.ID);
                if (myPage is not null)
                {
                SetBottomNavigationButton(buttonIndex, myPage.Icon, ViewStates.Visible);
                }
                buttonIndex++;
            }

            // Hide unused buttons
            for (int i = buttonIndex; i < BottomNavigationButtonIds.Length; i++)
            {
                SetBottomNavigationButton(i, null, ViewStates.Gone);
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Sets the icon and visibility of a bottom navigation button.
    /// </summary>
    /// <param name="index">The button index (0-5).</param>
    /// <param name="icon">The icon drawable (null to skip setting).</param>
    /// <param name="visibility">The visibility state.</param>
    private void SetBottomNavigationButton(int index, Android.Graphics.Drawables.Drawable? icon, ViewStates visibility)
    {
        if (index < 0 || index >= BottomNavigationButtonIds.Length)
            return;

        var button = FindViewById<ImageView>(BottomNavigationButtonIds[index]);
        if (button is null)
            return;

        if (icon is not null)
        {
            button.SetImageDrawable(icon);
        }
        button.Visibility = visibility;
    }

    /// <summary>
    /// Sets the current selected button in bottom navigation.
    /// </summary>
    /// <param name="currentButton">The index of the button to highlight (0-5).</param>
    private void BottomNavigationSetCurrentButton(int currentButton)
    {
        try
        {
            currentBottomNavigationSelectedButton = currentButton;

            for (int i = 0; i < BottomNavigationButtonIds.Length; i++)
            {
                var button = FindViewById<ImageView>(BottomNavigationButtonIds[i]);
                if (button is not null)
                {
                    button.Tag = i == currentButton ? "coloraccent" : "colorforeground";
                }
            }

            var navLayout = FindViewById<LinearLayout>(Resource.Id.linearLayoutBottomNavigation);
            if (navLayout is not null)
            {
            AppLayout.AppLayoutApply(navLayout);
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Ensures the bottom navigation selection matches the current ViewPager page
    /// and that the button styling (tint, highlight) is always up-to-date.
    /// Called every 5 s from the periodic timer so that any transient styling
    /// corruption (e.g. caused by a mode switch or a drawable reload clearing the
    /// tint) is corrected automatically without needing an OnResume cycle.
    /// AppLayoutApply is skipped when the page has not changed since the last call
    /// to avoid a full recursive style-walk on every 5 s tick.
    /// </summary>
    private void CheckBottomNavigationMatch(bool forceRefresh = false)
    {
        try
        {
            // Read the pager's current item without touching the UI thread first.
            // Only post a RunOnUiThread lambda when there is actually work to do —
            // an empty lambda still triggers an AutofillManager focus-scan and a
            // dispatchDraw on every 5 s tick even when nothing has changed.
            var viewPager = MainViewPager;
            if (viewPager is null)
                return;

            int pagerItem = viewPager.CurrentItem;
            bool pageChanged = pagerItem != BottomNavLastStyledPage
                               || pagerItem != currentViewPagerPage;

            if (!forceRefresh && !pageChanged)
                return;

            RunOnUiThread(() =>
            {
                try
                {
                    var vp = MainViewPager;
                    if (vp is null)
                        return;

                    if (vp.CurrentItem != currentViewPagerPage)
                    {
                        currentViewPagerPage = vp.CurrentItem;
                    }

                    bool changed = currentViewPagerPage != BottomNavLastStyledPage;
                    if (forceRefresh || changed)
                    {
                        BottomNavLastStyledPage = currentViewPagerPage;
                        BottomNavigationSetCurrentButton(currentViewPagerPage);
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }
}
