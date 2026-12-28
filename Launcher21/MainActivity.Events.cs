using Android.Content;
using Android.Hardware;
using Android.Runtime;
using Android.Views;
using AndroidX.ViewPager2.Widget;
using Microsoft.Maui.Networking;

namespace Launcher21;

public partial class MainActivity : ISensorEventListener2
{
    public void OnAccuracyChanged(Sensor? sensor, SensorStatus accuracy)
    {
        //For sensor check
    }

    public void OnFlushCompleted(Sensor? sensor)
    {
        //For sensor check
    }

    public void OnSensorChanged(SensorEvent? sensEvent)
    {
        try
        {
            if (sensEvent?.Values is null)
                return;

            if (AppLayout.AppModeSettings == AppLayout.AppModeSettingsValue.autolight)
            {
                ModeAutoLightSwitchLightVal += (int)sensEvent.Values[0];
                if (ModeAutoLightSwitchLightVal > 1000000) { ModeAutoLightSwitchLightVal = 0; }
                ModeAutoLightSwitchLightCount += 1;
                if (ModeAutoLightSwitchLightCount > 1000000) { ModeAutoLightSwitchLightCount = 1; }
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    public override bool DispatchTouchEvent(MotionEvent? ev)
    {
        try
        {
            if (ev?.Action == MotionEventActions.Down)
            {
                AppLayout.UserLastAction = DateTime.Now;

                // The menu drawer may only be opened by an edge swipe in the upper half of the screen
                var drawer = FindViewById<AndroidX.DrawerLayout.Widget.DrawerLayout>(Resource.Id.drawerLayoutMain);
                if (drawer is not null && !drawer.IsDrawerOpen(AndroidX.Core.View.GravityCompat.Start))
                {
                    // An edge swipe bypasses ShowHideMenu, so the entry has to be up to date before it starts
                    MenuUpdateQuickSettingsVisibility();
                    bool lowerHalf = ev.RawY > (Resources?.DisplayMetrics?.HeightPixels ?? int.MaxValue) / 2f;
                    drawer.SetDrawerLockMode(lowerHalf ? AndroidX.DrawerLayout.Widget.DrawerLayout.LockModeLockedClosed : AndroidX.DrawerLayout.Widget.DrawerLayout.LockModeUnlocked);
                }
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        return base.DispatchTouchEvent(ev);
    }

    public override bool OnKeyDown([GeneratedEnum] Keycode keyCode, KeyEvent? e)
    {
        try
        {
            if (e is null)
                return base.OnKeyDown(keyCode, e);

            bool retVal = e.KeyCode switch
            {
                Keycode.MediaPause => KeyPlayPause(false, true),
                Keycode.MediaPlay or Keycode.DpadCenter => KeyPlayPause(true, false),
                Keycode.MediaPlayPause => KeyPlayPause(),
                Keycode.MediaPrevious or Keycode.MediaSkipBackward => KeyMediaSkip(true),
                Keycode.MediaNext or Keycode.MediaSkipForward => KeyMediaSkip(false),
                Keycode.DpadDown => KeySwitchInModule(false),
                Keycode.DpadUp => KeySwitchInModule(true),
                Keycode.DpadLeft or Keycode.PageDown => SwitchActivity(true),
                Keycode.DpadRight or Keycode.PageUp => SwitchActivity(false),
                Keycode.Search => KeySearch(),
                Keycode.Menu => KeyMenu(),
                Keycode.NavigatePrevious => KeySwitchInModule(false),
                Keycode.NavigateNext => KeySwitchInModule(true),
                _ => false
            };

            // Handle special cases with void methods
            if (!retVal)
            {
                switch (e.KeyCode)
                {
                    case Keycode.MediaStop:
                        MPlayer.Stop();
                        return true;
                    case Keycode.MediaStepBackward:
                        if (MPlayer.PlayerCurrentStatus == MediaPlayerStatus.playing)
                        {
                            MPlayer.PlayerController?.SeekBack();
                            return true;
                        }
                        break;
                    case Keycode.MediaStepForward:
                        if (MPlayer.PlayerCurrentStatus == MediaPlayerStatus.playing)
                        {
                            MPlayer.PlayerController?.SeekForward();
                            return true;
                        }
                        break;
                }
            }
            
            return retVal || base.OnKeyDown(keyCode, e);
        }
        catch (Exception)
        {
            return base.OnKeyDown(keyCode, e);
        }
    }

    private bool KeySearch()
    {
        try
        {
            Intent launchIntent = new Intent(Intent.ActionView);
            launchIntent.SetPackage("com.google.android.apps.bard");
            launchIntent.SetClassName("com.google.android.apps.bard", "com.google.android.apps.bard.shellapp.BardEntryPointActivity");
            StartActivity(launchIntent);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
    private bool KeySwitchInModule(bool reverse = false)
    {
        try
        {
            ViewPager2? viewPager = MainViewPager;
            if (viewPager is null)
                return false;

            ViewPagerPageAdapter? adapter = viewPager.Adapter as ViewPagerPageAdapter;

            if (adapter is null)
                return false;

            int currentItem = viewPager.CurrentItem;
            if (currentItem < 0 || currentItem >= adapter.AdapterFragments.Count)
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

            return containerIndex >= 0 && myPageContainers is not null && myPageContainers[containerIndex].Container.SwitchRequest(reverse);
        }
        catch (Exception)
        {
            return false;
        }
    }
    private bool KeyPlayPause(bool justPlay = false, bool justPause = false)
    {
        try
        {
            if (myPageContainers is null)
                return false;

            bool isHandled = false;
            if (MPlayer.PlayerController != null && MPlayer.PlayerCurrentStatus == MediaPlayerStatus.paused)
            {
                MPlayer.Play();
                isHandled = true;
            }
            if (!isHandled && MPlayer.PlayerCurrentStatus != MediaPlayerStatus.playing)
            {
                foreach (PageContainerInfo myContainer in myPageContainers)
                {
                    isHandled = myContainer.Container.MediaTryPlay(MPlayer.PlayerCurrentStatus != MediaPlayerStatus.playing);
                    if (isHandled) { break; }
                }
            }
            if (!isHandled && MPlayer.PlayerController != null)
            {
                if (MPlayer.PlayerCurrentStatus == MediaPlayerStatus.playing)
                {
                    MPlayer.Pause();
                    isHandled = true;
                }
                else if (MPlayer.PlayerCurrentStatus == MediaPlayerStatus.paused)
                {
                    MPlayer.Play();
                    isHandled = true;
                }
            }
            return isHandled;
        }
        catch (Exception) { return false; }
    }

    private bool KeyMediaSkip(bool reverse = false)
    {
        try
        {
            if (MPlayer.PlayerController is null || !MPlayer.PlayerController.IsPlaying)
                return SwitchActivity(reverse);

            if (MPlayer.PlaylistIsSet)
            {
                if (reverse)
                    MPlayer.PlaylistPlayPrevious();
                else
                    MPlayer.PlaylistPlayNext();
                return true;
            }

            if (myPageContainers is null)
                return false;

            foreach (PageContainerInfo myContainer in myPageContainers)
            {
                if (myContainer.Container.MediaItemSkip(reverse))
                    return true;
            }

            return false;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private bool KeyMenu()
    {
        try
        {
            if (myPageContainers is null)
                return false;

            foreach (PageContainerInfo myContainer in myPageContainers)
            {
                if (myContainer.Container.MediaSwitchFullscreen())
                    return true;
            }
            return false;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private async void BottomNavigationNavigationItemSelected(object? sender, EventArgs args)
    {
        try
        {
            Android.Widget.ImageView? myView = sender as Android.Widget.ImageView;
            if (myView is null)
                return;

            int buttonNumber = myView.Id switch
            {
                Resource.Id.bottomNavigationButton0 => 0,
                Resource.Id.bottomNavigationButton1 => 1,
                Resource.Id.bottomNavigationButton2 => 2,
                Resource.Id.bottomNavigationButton3 => 3,
                Resource.Id.bottomNavigationButton4 => 4,
                Resource.Id.bottomNavigationButton5 => 5,
                _ => 0
            };

            var viewPager = MainViewPager;

            // Diagnose: zeigt im Log, ob ein BottomNav-Tap Überhaupt ankommt, wenn der
            // viewpagerMain "eingeschlafen" wirkt. cur=logisch, pos=physisch sichtbar.
            try
            {
                int diagPos = viewPager is not null ? GetViewPagerActualPosition(viewPager) : -2;
                int diagCur = viewPager?.CurrentItem ?? -2;
                bool diagFakeDrag = viewPager?.IsFakeDragging ?? false;
                int diagScrollState = viewPager?.ScrollState ?? -1;
                Android.Util.Log.Debug("NavTap",
                    $"tap btn={buttonNumber} cur={diagCur} pos={diagPos} expected={currentViewPagerPage} fakeDrag={diagFakeDrag} scrollState={diagScrollState} vpNull={viewPager is null}");
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            // Immer Scroll stoppen und Input freigeben - jeder BottomNav-Tap soll einen
            // steckengebliebenen ViewPager-Scroll sofort beheben, bevor weitere Logik läuft.
            if (viewPager is not null)
            {
                StopViewPagerScroll(viewPager);
                viewPager.UserInputEnabled = true;
            }

            // Same-Page nur dann annehmen, wenn physische UND logische Position Übereinstimmen
            // und beide gleich buttonNumber sind. Bei Desync (z. B. ein Smooth-Scroll wurde
            // durch einen weiteren Tap unterbrochen ? CurrentItem zeigt schon das neue logische
            // Ziel, pos noch das alte sichtbare) würden wir sonst einen echten Navigations-Tap
            // fälschlich als Reload behandeln und der Pager bleibt sichtbar "stehen".
            int physicalPage = viewPager is not null ? GetViewPagerActualPosition(viewPager) : -1;
            int logicalPage = viewPager?.CurrentItem ?? currentViewPagerPage;
            bool positionsAgree = physicalPage >= 0 && physicalPage == logicalPage;

            // Workaround: Nach langem Stillstand ohne Seitenwechsel (> 1 Minute) SmoothScroll verwenden,
            // da SetCurrentItem(false) nach längerem Idle des ViewPagers oft still ignoriert wird.
            // Bei aktiver Nutzung direkter Sprung für sofortige Reaktion.
            bool useSmoothScroll = (DateTime.Now - _lastViewPagerPageChange) > TimeSpan.FromMinutes(1);

            if (!positionsAgree)
            {
                currentViewPagerPage = buttonNumber;
                // doAnyway: true erzwingt SetCurrentItem auch wenn CurrentItem zufällig schon stimmt,
                // damit der innere RecyclerView eine Layout-Runde macht und der sichtbare Stand aufholt.
                NavigateToPage(buttonNumber, doAnyway: true, smoothScroll: useSmoothScroll);
                AppLayout.PopUpShowing = false;
                BottomNavigationSetCurrentButton(buttonNumber);
                return;
            }

            int actualPage = physicalPage;

            if (actualPage == buttonNumber)
            {
                // Gleiche Seite - Reload mit Debouncing
                var lastReload = _lastPageReloadTimes.GetValueOrDefault(buttonNumber, DateTime.MinValue);
                var timeSinceLastReload = DateTime.Now - lastReload;

                if (timeSinceLastReload < TimeSpan.FromMilliseconds(3000))
                {
                    BottomNavigationSetCurrentButton(buttonNumber);
                    return;
                }

                _lastPageReloadTimes[buttonNumber] = DateTime.Now;

                try
                {
                    AcquireWakeLock();

                    var reloadTask = Task.Run(() => PageReload(buttonNumber));
                    var timeoutTask = Task.Delay(10000);

                    await Task.WhenAny(reloadTask, timeoutTask);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                finally
                {
                    ReleaseWakeLock();
                }
            }
            else
            {
                // Andere Seite - navigieren
                currentViewPagerPage = buttonNumber;
                NavigateToPage(buttonNumber, smoothScroll: useSmoothScroll);
                AppLayout.PopUpShowing = false;
            }

            BottomNavigationSetCurrentButton(buttonNumber);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private void MainViewPageSelected(object? sender, int position)
    {
        try
        {

            currentViewPagerPage = position;
            _lastViewPagerPageChange = DateTime.Now;
            BottomNavigationSetCurrentButton(currentViewPagerPage);

            // WICHTIG: SetVisibleToUser aufrufen wenn Page gewechselt wird!
            _ = SetVisibleToUser();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private void HomeWeatherItemClicked(object? sender, int itemId)
    {
        try
        {
            if (myPageContainers is null)
                return;

            var targetContainer = myPageContainers
                .FirstOrDefault(c => c.Container.JumpTo(PageContainer.JunpToTargets.weather, itemId));
            
            if (targetContainer is not null)
                NavigateToPage(targetContainer.ViewPagerPosition);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private void HomeCalendarDateClicked(object? sender, DateTime selectedDate)
    {
        try
        {
            if (myPageContainers is null)
                return;

            var targetContainer = myPageContainers
                .FirstOrDefault(c => c.Container.JumpTo(PageContainer.JunpToTargets.calendar, selectedDate));
            
            if (targetContainer is not null)
                NavigateToPage(targetContainer.ViewPagerPosition);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private void JumpToNotificationApps(object? sender, string noteCategory)
    {
        try
        {
            if (myPageContainers is null)
                return;

            var targetContainer = myPageContainers
                .FirstOrDefault(c => c.Container.JumpTo(PageContainer.JunpToTargets.apps, noteCategory));
            
            if (targetContainer is not null)
                NavigateToPage(targetContainer.ViewPagerPosition);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private void PageReload(int viewPagerNumber)
    {
        try
        {
            myPageContainers?.FirstOrDefault(x => x.ViewPagerPosition == viewPagerNumber)?.Container.Reload();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private void PageContainerSetEvents()
    {
        if (myPageContainers is null)
            return;

        foreach (PageContainerInfo myContainer in myPageContainers)
        {
            var container = myContainer.Container;
            
            container.VideoFullScreenRequest -= VideoRequestFullScreen;
            container.VideoFullScreenRequest += VideoRequestFullScreen;
            
            container.JumpToWeather -= HomeWeatherItemClicked;
            container.JumpToWeather += HomeWeatherItemClicked;
            
            container.JumpToCalendar -= HomeCalendarDateClicked;
            container.JumpToCalendar += HomeCalendarDateClicked;
            
            container.JumpToAppsWithNotifications -= JumpToNotificationApps;
            container.JumpToAppsWithNotifications += JumpToNotificationApps;

            container.AppStart -= StartAppEvent;
            container.AppStart += StartAppEvent;
            
            container.DisableViewPager -= DisableViewPagerEvent;
            container.DisableViewPager += DisableViewPagerEvent;
        }
    }

    private void UnregisterPageContainerEvents()
    {
        if (myPageContainers is null)
            return;

        foreach (PageContainerInfo myContainer in myPageContainers)
        {
            var container = myContainer.Container;

            container.VideoFullScreenRequest -= VideoRequestFullScreen;
            container.JumpToWeather -= HomeWeatherItemClicked;
            container.JumpToCalendar -= HomeCalendarDateClicked;
            container.JumpToAppsWithNotifications -= JumpToNotificationApps;
            container.AppStart -= StartAppEvent;
            container.DisableViewPager -= DisableViewPagerEvent;
        }
    }

    /// <summary>
    /// Sets all page containers to invisible before teardown.
    /// This stops fragment-internal timers (e.g. DevicesOverview polling timer)
    /// that would otherwise keep firing on disposed views after restart.
    /// </summary>
    private void StopPageContainerVisibility()
    {
        if (myPageContainers is null)
            return;

        foreach (PageContainerInfo myContainer in myPageContainers)
        {
            try
            {
                myContainer.Container.SetVisibleToUser(false);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }

    private async void Connectivity_ConnectivityChanged(object sender, ConnectivityChangedEventArgs e)
    {
        try
        {
            if (e is { NetworkAccess: NetworkAccess.Internet })
            {
                bool wasOffline = _internetWasOffline;
                _internetWasOffline = false;
                if (wasOffline || InternetLastAvailable.AddMinutes(DataInitInterval) < DateTime.Now)
                {
                    await InitData();
                }
                InternetLastAvailable = DateTime.Now;
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }
}
