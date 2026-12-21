using Android.Content.Res;
using Android.Views;
using Launcher21.Models.Devices;
using Microsoft.Maui.Networking;
using System.Drawing;

namespace Launcher21
{
    public partial class DevicesList
    {
    public override void OnCreate(Bundle? savedInstanceState)
    {
        try
        {
            base.OnCreate(savedInstanceState);

            myViewIsDrawn = false;
            VisibleToUser = false;
            isInitilized = false;
            isInitilizing = false;
            UpdateLastTime = DateTime.MinValue;

            _pollingTimer = new System.Timers.Timer(10000);
            _pollingTimer.Elapsed += (s, e) =>
            {
                if (VisibleToUser)
                {
                    CheckDevicesStatus();
                }
            };
            _pollingTimer.AutoReset = true;

            Connectivity.ConnectivityChanged += OnConnectivityChanged;
            DataPoolDevices.NetworkChanged += OnNetworkChanged;
            DeviceLocations.ActiveLocationChanged += OnActiveLocationChanged;
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

        public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
        {
            try
            {
                myView = inflater.Inflate(Resource.Layout.DevicesList, null)!;
                try { myView.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.AddGlobalLayout(ViewTreeObserver_GlobalLayout); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                Init();

                // SetVisibleToUser kann vor der View-Erzeugung aufgerufen worden sein
                if (VisibleToUser)
                    SetLayout();

                return myView;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public override void OnDestroy()
        {
            try
            {
                Connectivity.ConnectivityChanged -= OnConnectivityChanged;
                DataPoolDevices.NetworkChanged -= OnNetworkChanged;
                DeviceLocations.ActiveLocationChanged -= OnActiveLocationChanged;

                if (_pollingTimer != null)
                {
                    _pollingTimer.Stop();
                    _pollingTimer.Dispose();
                    _pollingTimer = null;
                }

                myDataAdapter?.Dispose();
                myDataAdapter = null!;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            base.OnDestroy();
        }

        private void RefreshSwipeEvent(object? sender, EventArgs e)
        {
            var swipe = sender as AndroidX.SwipeRefreshLayout.Widget.SwipeRefreshLayout;
            Launcher21.Helpers.TaskTracker.RunAsync(async () =>
            {
                try
                {
                    await DataPoolDevices.PollAllDevices(force: true);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                finally
                {
                    Activity?.RunOnUiThread(() =>
                    {
                        try { if (swipe is not null) swipe.Refreshing = false; }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }, "DevicesList.SwipeRefresh");
        }

        // Properly clean up ViewTreeObserver listener
        public override void OnDestroyView()
        {
            try
            {
                if (myView?.FindViewById<AndroidX.SwipeRefreshLayout.Widget.SwipeRefreshLayout>(Resource.Id.swipeContainerDeviceList) is { } swipe)
                    swipe.Refresh -= RefreshSwipeEvent;
                // Remove ViewTreeObserver listener to prevent accumulation
                if (myView?.ViewTreeObserver is not null)
                {
                    try { myView.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }
                
                // Detach control handlers to prevent memory leaks
                DetachControlHandlers();

                // The adapter is bound to this view's RecyclerView: release it with the view
                // so a page re-created by ViewPager2 builds a fresh adapter in OnResume.
                myDataAdapter?.Dispose();
                myDataAdapter = null!;
                isInitilizing = false;

            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            base.OnDestroyView();
        }

        public override void OnConfigurationChanged(Configuration newConfig)
        {
            try
            {
                base.OnConfigurationChanged(newConfig);
                if (!AppLayout.VideoShowingFullScreen) { myViewSize = new Size(0, 0); }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public override void OnResume()
        {
            try
            {
                base.OnResume();
                VisibleToUser = true;
                myDataAdapter?.SetAnimationsPaused(false);

                // If presets were not loaded at startup (no SSID available yet), retry now.
                if (_switchPresetContainer == null)
                    LoadSwitchPresets();

                if (myDataAdapter == null || _needsReload)
                {
                    InitData(forceReload: _needsReload);
                    _needsReload = false;
                }
                else
                {
                    CheckDevicesStatus();
                }

                if (_pollingTimer != null && !_pollingTimer.Enabled)
                {
                    _pollingTimer.Start();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public override void OnPause()
        {
            try
            {
                base.OnPause();
                VisibleToUser = false;
                myDataAdapter?.SetAnimationsPaused(true);
                ReportVisibleDevices();
                if (_pollingTimer != null)
                {
                    _pollingTimer.Stop();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ViewTreeObserver_GlobalLayout(object? sender, EventArgs e)
        {
            try
            {
                if (!myViewIsDrawn)
                {
                    // Wait until the view has been fully measured before applying the initial layout.
                    // A zero-dimension view signals that the first layout pass has not completed yet;
                    // the next GlobalLayout callback will carry the real dimensions.
                    if (myView.Width <= 0 || myView.Height <= 0)
                        return;

                    myViewIsDrawn = true;
                    myViewSize = new Size(myView.Width, myView.Height);
                    SetLayout();
                }
                else if (_isReloading)
                {
                    // Skip layout recalculations during reload to prevent
                    // dual-pane toggling when adapter items are temporarily empty
                }
                else if (myViewSize.Width != myView.Width || myViewSize.Height != myView.Height)
                {
                    if (!AppLayout.VideoShowingFullScreen)
                    {
                        myViewSize = new Size(myView.Width, myView.Height);
                        SetLayout();
                        myDataAdapter?.RefreshCardSize();
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
}
