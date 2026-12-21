using Android.Content.Res;
using Android.Views;
using AndroidX.RecyclerView.Widget;
using System.Drawing;

namespace Launcher21
{
    public class HomeStartClockWeather : AndroidX.Fragment.App.Fragment
    {
        public event EventHandler<int>? JumpToWeather;

        private protected View myView = null!;
        private Size myViewSize;
        private bool myViewIsDrawn = false;

        private const int UpdateInterval = 60; // ? FIX: Changed from 30 to 60 Minutes to match DataPoolWeather
        private DateTime UpdateLastTime = DateTime.MinValue;
        private DateTime UpdateLastTry = DateTime.MinValue;

        private WeatherDayAlbumAdapter myDataAdapter = null!;

        private bool VisibleToUser = false;
        private bool isInitilized = false;
        public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
        {
            try
            {
                //base.OnCreateView(inflater, container, savedInstanceState);

                myView = inflater.Inflate(Resource.Layout.HomeStartClockWeather, null)!;
                try { myView.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.AddGlobalLayout(ViewTreeObserver_GlobalLayout); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                Init();
                
                return myView;
            }
            catch (Exception) { return null; }
        }
        public override void OnCreate(Bundle? savedInstanceState)
        {
            try
            {
                base.OnCreate(savedInstanceState);

                myViewIsDrawn = false;
                VisibleToUser = false;
                UpdateLastTime = DateTime.MinValue;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        public override void OnConfigurationChanged(Configuration newConfig)
        {
            try
            {
                base.OnConfigurationChanged(newConfig);
                if (!AppLayout.VideoShowingFullScreen) { myViewSize = new Size(0, 0); } //force reload in ViewTreeObserver_GlobalLayout
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ViewTreeObserver_GlobalLayout(object? sender, EventArgs e)
        {
            try
            {
                if (myView == null) return;

                if (!myViewIsDrawn)
                {
                    myViewIsDrawn = true;
                    myViewSize = new Size(myView.Width, myView.Height);
                    SetLayout();
                    InitData();
                }
                else if (myViewSize.Width != myView.Width || myViewSize.Height != myView.Height)
                {
                    if (!AppLayout.VideoShowingFullScreen)
                    {
                        myViewSize = new Size(myView.Width, myView.Height);
                        SetLayout();
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void SetLayout()
        {
            try
            {
                AppLayout.AppLayoutApply(myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutHomeStartWeatherMain)!);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void Init()
        {
            try
            {
                try { DataPoolWeather.InitFinished -= DataPoolUpdated; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { DataPoolWeather.InitFinished += DataPoolUpdated; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void DataPoolUpdated(Object? sender, DataPoolInitEventArgs args)
        {
            try
            {
                if (!args.Success) return;

                // Reload when the pool has newer data or this block has nothing to show yet
                bool hasNewerData = args.DataChanged || args.LastUpdate > UpdateLastTime ||
                                    (!isInitilized && UpdateLastTry.AddSeconds(10) < DateTime.Now);
                if (!hasNewerData) return;

                if (VisibleToUser)
                {
                    InitData();
                }
                else
                {
                    // Not visible right now - reload as soon as the block becomes visible
                    isInitilized = false;
                    UpdateLastTry = DateTime.MinValue;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void InitData(bool forceReload = false, bool userInteraction = false)
        {
            try
            {
                if (Activity != null && myView != null && VisibleToUser)
                {
                    Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            UpdateLastTry = DateTime.Now;
                            // ? FIX: Do NOT set UpdateLastTime here - wait for successful data load in DataSet
                            DataBind(forceReload, userInteraction);
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void DataBind(bool forceReload = false, bool userInteraction = false)
        {
            try
            {
                if (Activity is not null && myView is not null)
                {
                    Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            //if (!myView.FindViewById<SwipeRefreshLayout>(Resource.Id.swipeContainerApps).Refreshing)
                            //{
                            //myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutHomeStartWeatherMain).Visibility = ViewStates.Invisible;
                            myView.FindViewById<LinearLayout>(Resource.Id.viewLoadingHomeStartWeather)!.Visibility = ViewStates.Visible;
                            //}
                            if (myDataAdapter is null)
                            {
                                myDataAdapter = new WeatherDayAlbumAdapter(Activity, myView.FindViewById<RecyclerView>(Resource.Id.recyclerViewHomeStartWeather)!);
                                myView.FindViewById<RecyclerView>(Resource.Id.recyclerViewHomeStartWeather)!.NestedScrollingEnabled = false;
                                try { myDataAdapter.ItemClick -= HomeWeatherItemClicked; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                try { myDataAdapter.ItemClick += HomeWeatherItemClicked; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                try { myDataAdapter.DataSet -= DataSet; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                try { myDataAdapter.DataSet += DataSet; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                            }
                            myDataAdapter.DataLoad(forceReload, userInteraction);

                            new Android.OS.Handler(Android.OS.Looper.MainLooper!).PostDelayed(() =>
                            {
                                try
                                {
                                    if (myView?.FindViewById<LinearLayout>(Resource.Id.viewLoadingHomeStartWeather) is { } lv)
                                        lv.Visibility = ViewStates.Invisible;
                                }
                                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                            }, 15000);
                        }
                        catch (Exception)
                        {
                            if (myView?.FindViewById<LinearLayout>(Resource.Id.viewLoadingHomeStartWeather) is { } lv)
                                lv.Visibility = ViewStates.Invisible;
                        }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void DataSet(object? sender, bool success)
        {
            try
            {
                isInitilized = success && myDataAdapter?.ItemCount > 0;

                // Fix: Set UpdateLastTime ONLY after successful data load
                if (success)
                {
                    UpdateLastTime = DateTime.Now;
                }
                else
                {
                    UpdateLastTry = DateTime.MinValue;
                }

                // Fix: UI access must be on UI thread
                Activity?.RunOnUiThread(() =>
                {
                    try
                    {
                        if (myView?.FindViewById<LinearLayout>(Resource.Id.viewLoadingHomeStartWeather) is { } lv)
                            lv.Visibility = ViewStates.Invisible;
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void HomeWeatherItemClicked(object? sender, int itemId)
        {
            try
            {
                JumpToWeather?.Invoke(this, itemId);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void Reload()
        {
            try
            {
                if (myView != null)
                {
                    //myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutHomeStartWeatherMain).Visibility = ViewStates.Invisible;
                    InitData();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void Redraw(bool SettingsChange = false)
        {
            try
            {
                if (myView != null)
                {
                    if (SettingsChange) { UpdateLastTime = DateTime.MinValue; InitData(); }
                    SetLayout();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        public void SetVisibleToUser(bool visible)
        {
            try
            {
                if (Activity != null && myView != null)
                {
                    VisibleToUser = visible;
                    Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            if (VisibleToUser) SetLayout();

                            // ? FIX: Check if DataPool has newer data
                            bool dataPoolHasNewerData = DataPoolWeather.UpdateLastTime > UpdateLastTime;
                            
                            bool needsUpdate = VisibleToUser &&
                                             (dataPoolHasNewerData ||
                                              (!isInitilized && UpdateLastTry.AddMinutes(1) < DateTime.Now));
                            
                            bool isNewDay = VisibleToUser && UpdateLastTime.Day != DateTime.Now.Day;
                            
                            if (needsUpdate)
                            {
                                InitData();
                            }
                            else if (isNewDay)
                            {
                                InitData(true);
                            }
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        public void TimerSwitchTick()
        {
            try
            {
                // Fix: Check if DataPool has newer data for automatic refresh
                if (VisibleToUser && Activity != null && myView != null)
                {
                    var now = DateTime.Now;
                    bool dataPoolHasNewerData = DataPoolWeather.UpdateLastTime > UpdateLastTime;
                    bool needsPeriodicUpdate = UpdateLastTime.AddMinutes(UpdateInterval) < now;
                    bool isNewDay = UpdateLastTime.Date != now.Date;

                    if (dataPoolHasNewerData || needsPeriodicUpdate || isNewDay)
                    {
                        InitData(forceReload: isNewDay);
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public override void OnDestroyView()
        {
            try
            {
                // Fix: Unsubscribe event handler to prevent memory leak
                try { DataPoolWeather.InitFinished -= DataPoolUpdated; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                if (myView?.ViewTreeObserver is not null)
                {
                    try { myView.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }

                if (myDataAdapter is not null)
                {
                    try
                    {
                        myDataAdapter.ItemClick -= HomeWeatherItemClicked;
                        myDataAdapter.DataSet -= DataSet;
                        myDataAdapter.Dispose();
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }

                myDataAdapter = null!;
                myView = null!;
                isInitilized = false;
                VisibleToUser = false;
                myViewIsDrawn = false;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            finally
            {
                base.OnDestroyView();
            }
        }
    }
}
