using Android.Content;
using Android.Content.PM;
using Android.Content.Res;
using Android.Gms.Maps;
using Android.Gms.Maps.Model;
using GmsLatLng = Android.Gms.Maps.Model.LatLng;
using Android.Webkit;
using System.Globalization;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Views;
using AndroidX.CardView.Widget;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.CoordinatorLayout.Widget;
using AndroidX.RecyclerView.Widget;
using Com.Google.Maps.Android;
using Google.Android.Material.BottomSheet;
using Google.Android.Material.FloatingActionButton;
using Java.Util;
using Microsoft.Maui.Devices.Sensors;
using Newtonsoft.Json;
using Xamarin.GoogleAndroid.Libraries.Places.Api.Model;
using Xamarin.GoogleAndroid.Libraries.Places.Widget;
using Xamarin.GoogleAndroid.Libraries.Places.Widget.Model;
using AndroidX.Activity.Result;
using AndroidX.Activity.Result.Contract;

namespace Launcher21
{
    public class NavigationMap : AndroidX.Fragment.App.Fragment, IOnMapReadyCallback
    {
        public event EventHandler<double>? DisableViewPager;

        private ModuleParentPageInfo myParentPage = null!;
        private SimpleStorage mySettings = null!;

        private View myView = null!;
        private System.Drawing.Size myViewSize;
        private bool myViewIsDrawn = false;
        private AppLayout.AppModuleFrameStyle myViewFrameStyle = AppLayout.AppModuleFrameStyle.single;

        private GoogleMap myMap = null!;
        private SupportMapFragment? mapFrag = null;
        private bool mapIs3D = false;
        private bool followMe = true;
        private FloatingActionButton? fabMenu;
        private FloatingActionButton? fabFollowMe;
        private FloatingActionButton? fabSearch;
        private FloatingActionButton? fabMarkerOff;
        private FloatingActionButton? fabView;
        private bool fabMenuOpen;
        private const int FabMenuAnimationMs = 150;
        private bool cameraAnimating = false;
        private string curTravelMode = "";
        private bool mapIsInitilized = false;

        // Free-tier OSM map (WebView + Leaflet.js)
        private WebView? myOsmMap = null;
        private bool osmMapReady = false;
        private PoiServiceTier? _mapTier;
        private TextView? _mapAttribution;
        private LatLng osmCameraCenter = new LatLng(48.0, 11.0);
        private float osmCameraZoom = 11f;
        private DateTime UserLastMapUse = DateTime.MinValue;
#pragma warning disable CS0414 // Field is assigned but never used
        private NavigationPlacesAlbumAdapter mySearchAdapter = null!;
#pragma warning restore CS0414
        private NavigationPlacesAlbumAdapter myDataAdapter = null!;

        private bool OrientationNorth = true; //orientation of the map to north
        // Set speed delay for monitoring changes (Compass etc.).
        private SensorSpeed DetectorSpeed = SensorSpeed.UI;
        private bool CompassAvailable = true;
        private bool CompassActivated = true;
        private float CompassBearing = -1f;

        private bool searchButtonsInitilized = false;
        private ButtomSheetBehaviorCallback myButtomSheetCallback = null!;

        private bool VisibleToUser = false;
        private bool? _mapVisibilityApplied;
        private bool isSquare = false;
        private Handler? _mainHandler;  // cached - avoids a new allocation per PostDelayed call

        private ActivityResultLauncher? routeLocationLauncher;
        private ActivityResultLauncher? positionSearchLauncher;

        /// <summary>True for Free (OSM/Leaflet) and Standard (HERE Maps) tiers - both use a WebView.</summary>
        private static bool UseWebViewMap =>
            NavigationServiceFactory.PoiTier == PoiServiceTier.Free ||
            NavigationServiceFactory.PoiTier == PoiServiceTier.Standard;
        /// <summary>Parameterless constructor required by Android/Mono for Fragment recreation.</summary>
        public NavigationMap() { myParentPage = new ModuleParentPageInfo(0, 0, 0, 0); myViewFrameStyle = AppLayout.AppModuleFrameStyle.single; }

        public NavigationMap(ModuleParentPageInfo parentPage, AppLayout.AppModuleFrameStyle frameStyle = AppLayout.AppModuleFrameStyle.single)
        {
            try
            {
                myParentPage = parentPage;
                myViewFrameStyle = frameStyle;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public override void OnCreate(Bundle? savedInstanceState)
        {
            try
            {
                base.OnCreate(savedInstanceState);

                myViewIsDrawn = false;
                VisibleToUser = false;

                followMe = true;
                curTravelMode = "";
                mapFrag = null;
                mapIs3D = false;
                mapIsInitilized = false;
                UserLastMapUse = DateTime.MinValue;
                OrientationNorth = true;
                DetectorSpeed = SensorSpeed.UI;
                CompassAvailable = true;
                CompassActivated = true;
                CompassBearing = -1f;

                searchButtonsInitilized = false;
                isSquare = false;

                Launcher21.Helpers.BackgroundUnloader.Unload -= OnBackgroundUnload;
                Launcher21.Helpers.BackgroundUnloader.Unload += OnBackgroundUnload;

                // Initialize Activity Result Launchers
                InitializeActivityResultLaunchers();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
        {
            try
            {
                //base.OnCreateView(inflater, container, savedInstanceState);

                myView = inflater.Inflate(Resource.Layout.NavigationMap, null) ?? throw new InvalidOperationException("Failed to inflate NavigationMap layout");
                try { myView.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.AddGlobalLayout(ViewTreeObserver_GlobalLayout); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                PackageManager? pm = Android.App.Application.Context?.PackageManager;
                if (pm is not null && !pm.HasSystemFeature(PackageManager.FeatureSensorCompass))
                {
                    // This device does not have a compass, turn off the compass feature
                    CompassAvailable = false;
                }

                Init();

                // Cache a Handler for the main looper
                if (Looper.MainLooper is { } looper)
                    _mainHandler = new Handler(looper);

                return myView;
            }
            catch (Exception) { return null; }
        }

        public override void OnConfigurationChanged(Configuration newConfig)
        {
            try
            {
                base.OnConfigurationChanged(newConfig);
                if (!AppLayout.VideoShowingFullScreen) { myViewSize = new System.Drawing.Size(0, 0); } //force reload in ViewTreeObserver_GlobalLayout
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        // Long background idle / memory pressure: drop the WebView (its renderer process
        // alone holds 135-175 MB). OnResume re-creates it via AddMap because
        // RemoveMap resets mapIsInitilized.
        private void OnBackgroundUnload(object? sender, EventArgs e)
        {
            try
            {
                bool hadMap = myOsmMap is not null;
                if (UseWebViewMap && myOsmMap is not null)
                {
                    RemoveMap();
                    _mapVisibilityApplied = null;
                }
                Launcher21.Helpers.CrashLogger.Heartbeat($"BackgroundUnloader.NavigationMap webViewMap={UseWebViewMap} hadMap={hadMap} removed={hadMap && myOsmMap is null}");
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public override void OnDestroyView()
        {
            try { myView?.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            try { Compass.ReadingChanged -= Compass_ReadingChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            // The WebView and the places adapter are bound to this view instance. Release them
            // so a view re-created by ViewPager2 builds a new map (OnResume -> AddMap) instead
            // of showing an empty (black) card.
            try { RemoveMap(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            try
            {
                if (myDataAdapter is not null)
                {
                    myDataAdapter.ItemClick -= SearchOnItemClick;
                    myDataAdapter.DataSet -= DataSet;
                    myDataAdapter = null;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            searchButtonsInitilized = false;
            myViewIsDrawn = false;
            _mapVisibilityApplied = null;
            base.OnDestroyView();
        }

        private void ViewTreeObserver_GlobalLayout(object? sender, EventArgs e)
        {
            try
            {
                if (!myViewIsDrawn)
                {
                    myViewIsDrawn = true;
                    myViewSize = new System.Drawing.Size(myView.Width, myView.Height);
                    SetLayout();
                    //InitData();
                }
                else if (myViewSize.Width != myView.Width || myViewSize.Height != myView.Height)
                {
                    if (!AppLayout.VideoShowingFullScreen)
                    {
                        myViewSize = new System.Drawing.Size(myView.Width, myView.Height);
                        SetLayout();
                        //InitData();
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public override void OnPause()
        {
            try
            {
                CompassStartStopMonitoring(false);
                // Pause Chromium's render/JS pipeline while this fragment is not
                // visible. Without this the WebView keeps drawing in the background
                // (visible in logcat as repeated WebViewChromium.onDraw /
                // setRequestedFrameRate spam) which - combined with later teardown -
                // can corrupt the native heap (Scudo "invalid chunk state",
                // FORTIFY "pthread_mutex_lock on a destroyed mutex").
                // PauseTimers() is intentionally NOT called: it is process-global
                // across ALL WebViews and synchronises with the Chromium renderer
                // thread, which can block the UI thread for several seconds on
                // Samsung One UI devices. OnPause() alone already suspends rendering
                // and JS for this WebView instance.
                if (UseWebViewMap && myOsmMap is not null)
                {
                    // Mirror SetVisibleToUser(false): hide the WebView and clear the
                    // frame-rate hint so Chromium stops onDraw/setRequestedFrameRate
                    // spam while the activity is paused.
                    try
                    {
                        if (Build.VERSION.SdkInt >= BuildVersionCodes.VanillaIceCream)
                            myOsmMap.RequestedFrameRate = View.RequestedFrameRateCategoryNoPreference;
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    try { myOsmMap.OnPause(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    try { myOsmMap.Visibility = ViewStates.Invisible; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    _mapVisibilityApplied = null; // reset so SetVisibleToUser re-applies on next call
                }
                base.OnPause();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        public override void OnStop()
        {
            try
            {
                //RemoveMap();
                CompassStartStopMonitoring(false);
                base.OnStop();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

        }
        public override void OnResume()
        {
            try
            {
                base.OnResume();
                // Resume Chromium's render/JS pipeline if it was paused in OnPause.
                // ResumeTimers() is intentionally NOT called - see OnPause() above.
                if (UseWebViewMap && myOsmMap is not null)
                {
                    // Mirror SetVisibleToUser(true): only restore visibility/frame-rate
                    // when this fragment is actually the visible page in the ViewPager.
                    // Otherwise OnResume on the activity would un-hide an offscreen map
                    // and re-trigger the onDraw spam.
                    if (VisibleToUser)
                    {
                        try { myOsmMap.OnResume(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        try { myOsmMap.Visibility = ViewStates.Visible; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        // Re-layout/reload tiles after screen off/on (surface and network may have been lost)
                        myOsmMap.PostDelayed(() => EvalJs("if (typeof onShown === 'function') onShown();"), 300);
                        try
                        {
                            if (Build.VERSION.SdkInt >= BuildVersionCodes.VanillaIceCream)
                                myOsmMap.RequestedFrameRate = View.RequestedFrameRateCategoryNormal;
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        _mapVisibilityApplied = true;
                    }
                    else
                    {
                        // Keep the WebView paused/invisible as OnPause() left it.
                        // Do NOT call OnResume() here - that would restart the Chromium
                        // renderer for an offscreen fragment. SetVisibleToUser(true)
                        // will call OnResume() when the page is actually shown.
                        // Also do NOT overwrite _mapVisibilityApplied if SetVisibleToUser
                        // already ran before OnResume (e.g. ViewPager2 ordering): only
                        // reset it if it wasn't already correctly set to false.
                        if (_mapVisibilityApplied != false)
                        {
                            try { myOsmMap.OnPause(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                            try { myOsmMap.Visibility = ViewStates.Invisible; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                            _mapVisibilityApplied = false;
                        }
                    }
                }
                if (!mapIsInitilized && View is not null)
                {
                    // Defer AddMap() to the next frame so OnResume returns immediately.
                    // The first WebView creation triggers Chromium init (native libs,
                    // network callbacks, GPU/Vulkan setup) which can block the UI thread
                    // long enough to trigger an ANR when invoked synchronously from
                    // ViewPager2's fragment resume.
                    View.Post(() =>
                    {
                        try
                        {
                            if (!mapIsInitilized && View is not null && Activity is not null)
                            {
                                AddMap();
                            }
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public override void OnDestroy()
        {
            try
            {
                Launcher21.Helpers.BackgroundUnloader.Unload -= OnBackgroundUnload;
                //RemoveMap();
                base.OnDestroy();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public override void OnSaveInstanceState(Bundle outState)
        {
            try
            {
                base.OnSaveInstanceState(outState);
                if (!UseWebViewMap && mapIsInitilized && mapFrag is not null) { mapFrag?.OnSaveInstanceState(outState); }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public override void OnLowMemory()
        {
            try
            {
                base.OnLowMemory();
                if (!UseWebViewMap && mapIsInitilized && mapFrag is not null) { mapFrag?.OnLowMemory(); }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void CompassStartStopMonitoring(bool start)
        {
            try
            {
                if (CompassAvailable)
                {
                    if (start)
                    {
                        try { if (!Compass.IsMonitoring) { Compass.Start(DetectorSpeed, applyLowPassFilter: true); CompassActivated = true; } } catch (Exception) { CompassAvailable = false; }
                    }
                    else if (CompassActivated)
                    {
                        try { if (Compass.IsMonitoring) { Compass.Stop(); CompassActivated = false; } } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void Init()
        {
            try
            {
                mySettings = new SimpleStorage("SettingsNavigation" + myParentPage.ModuleID);

                InitFabMenu();

                OrientationNorth = mySettings.Get("NavigationMapNorth", false);
                var mapCompass = myView.FindViewById<ImageView>(Resource.Id.imageViewNavigationMapCompass);
                if (mapCompass is not null) { mapCompass.Click -= OnMapCompassClick; mapCompass.Click += OnMapCompassClick; }

                var zoomSeekBar = myView.FindViewById<SeekBar>(Resource.Id.NavigationMapSeekBarZoom);
                try { if (zoomSeekBar is not null) zoomSeekBar.ProgressChanged -= NavigationMapSeekBarZoomChangedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { if (zoomSeekBar is not null) zoomSeekBar.ProgressChanged += NavigationMapSeekBarZoomChangedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                mapIs3D = mySettings.Get("NavigationMap3D", false);

                try { Compass.ReadingChanged -= Compass_ReadingChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); };
                try { Compass.ReadingChanged += Compass_ReadingChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); };

                var dragHandle = myView.FindViewById<ImageView>(Resource.Id.imageViewBottomSheetSwitchNavigationMap);
                try { if (dragHandle is not null) dragHandle.Touch -= DragHandleTouch; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { if (dragHandle is not null) dragHandle.Touch += DragHandleTouch; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                var bottomViewTouch = myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutBottomSheetContainerNavigationMap);
                try { if (bottomViewTouch is not null) bottomViewTouch.Touch -= BottomViewTouchEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { if (bottomViewTouch is not null) bottomViewTouch.Touch += BottomViewTouchEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { if (bottomViewTouch is not null) bottomViewTouch.Touch -= DragHandleTouch; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { if (bottomViewTouch is not null) bottomViewTouch.Touch += DragHandleTouch; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                if (myButtomSheetCallback == null)
                {
                    ConstraintLayout? bottomSheet = myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutBottomSheetContainerNavigationMap);
                    if (bottomSheet is not null)
                    {
                    BottomSheetBehavior bottomSheetBehavior = BottomSheetBehavior.From(bottomSheet);
                    myButtomSheetCallback = new ButtomSheetBehaviorCallback();
                    myButtomSheetCallback.Sliding += BottomViewSlidingEvent;
                    myButtomSheetCallback.StateChange += BottomSheetStateChanged;
                    bottomSheetBehavior.AddBottomSheetCallback(myButtomSheetCallback);
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private float bottomSheetTouchDownX;
        private float bottomSheetTouchDownY;

        private void DragHandleTouch(object? sender, View.TouchEventArgs args)
        {
            try
            {
                var ev = args?.Event;
                if (ev is null) return;
                if (ev.Action == MotionEventActions.Down)
                {
                    bottomSheetTouchDownX = ev.RawX;
                    bottomSheetTouchDownY = ev.RawY;
                    return;
                }
                if (ev.Action != MotionEventActions.Up) return;

                // Only a tap toggles the sheet; horizontal swipes are left to the page pager
                int slop = Context is null ? 16 : ViewConfiguration.Get(Context)?.ScaledTouchSlop ?? 16;
                if (Math.Abs(ev.RawX - bottomSheetTouchDownX) > slop || Math.Abs(ev.RawY - bottomSheetTouchDownY) > slop)
                    return;

                {
                    ConstraintLayout? bottomSheet = myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutBottomSheetContainerNavigationMap);
                    if (bottomSheet is not null)
                    {
                    BottomSheetBehavior bottomSheetBehavior = BottomSheetBehavior.From(bottomSheet);
                    if (bottomSheetBehavior.State != BottomSheetBehavior.StateExpanded)
                    {
                        BottomSheetCollapse(false);
                    }
                    else if (bottomSheetBehavior.State != BottomSheetBehavior.StateCollapsed)
                    {
                        BottomSheetCollapse(true);
                    }
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void BottomSheetStateChanged(object? sender, int state)
        {
            try
            {
                ImageView? myImageView = myView.FindViewById<ImageView>(Resource.Id.imageViewBottomSheetSwitchNavigationMap);
                if (myImageView is null)
                    return;

                if (state == BottomSheetBehavior.StateExpanded)
                {
                    myImageView.Animate()?.Rotation(180f)?.SetDuration(500)?.Start();
                    InitData();
                }
                else
                {
                    myImageView.Animate()?.Rotation(0f)?.SetDuration(500)?.Start();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void BottomSheetCollapse(bool collapse)
        {
            try
            {
                ConstraintLayout? bottomSheet = myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutBottomSheetContainerNavigationMap);
                if (bottomSheet is not null)
                {
                BottomSheetBehavior bottomSheetBehavior = BottomSheetBehavior.From(bottomSheet);
                if (collapse)
                {
                    bottomSheetBehavior.State = BottomSheetBehavior.StateCollapsed;
                }
                    else
                    {
                        bottomSheetBehavior.State = BottomSheetBehavior.StateExpanded;
                    }
                    }
                }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void FocusChangeEvent(object? sender, View.FocusChangeEventArgs args)
        {
            try
            {
                if (args.HasFocus)
                {
                    BottomSheetCollapse(false);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void BottomViewTouchEvent(object? sender, View.TouchEventArgs args)
        {
            try
            {
                var ev = args?.Event;
                if (ev?.Action == MotionEventActions.Move)
                {
                    float dx = Math.Abs(ev.RawX - bottomSheetTouchDownX);
                    float dy = Math.Abs(ev.RawY - bottomSheetTouchDownY);
                    if (dy > dx)
                        DisableViewPager?.Invoke(this, 1);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void BottomViewSlidingEvent(object? sender, EventArgs args)
        {
            try
            {
                DisableViewPager?.Invoke(this, 1);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void Compass_ReadingChanged(object? sender, CompassChangedEventArgs e)
        {
            try
            {
                if (VisibleToUser && Activity != null && myView != null)
                {
                    var data = e.Reading.HeadingMagneticNorth;
                    CompassBearing = (float)data; //direction compass
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ButtonNavigationMapMarkerOffClickedEvent(object? sender, EventArgs args)
        {
            try
            {
                RemoveMarkerOnMap();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void ButtonNavigationMapViewClickedEvent(object? sender, EventArgs args)
        {
            try
            {
                SetMapMode("");
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void NavigationMapSeekBarZoomChangedEvent(object? sender, SeekBar.ProgressChangedEventArgs args)
        {
            try
            {
                if (UseWebViewMap && !args.FromUser) return;
                SetZoomLevel();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void Reload()
        {
            try
            {
                if (myView != null)
                {
                    searchButtonsInitilized = false;
                    FollowMeSetButtonValue(true);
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
                    if (SettingsChange) { searchButtonsInitilized = false; }
                    if (SettingsChange && mapIsInitilized && _mapTier != NavigationServiceFactory.PoiTier)
                    {
                        RemoveMap();
                        AddMap();
                    }
                    SetLayout();
                    UpdateMapAttribution();
                    if (UseWebViewMap && osmMapReady) SetMapStyle();
                    FollowMeSetButtonValue(followMe);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void AddMap()
        {
            try
            {
                if (View is null || Activity is null) return;

                if (UseWebViewMap)
                {
                    var cardView = myView.FindViewById<CardView>(Resource.Id.cardViewNavigationMap);
                    if (cardView is null) return;

                    myOsmMap = new WebView(Activity);
                    myOsmMap.Settings.JavaScriptEnabled = true;
                    myOsmMap.Settings.DomStorageEnabled = true;
                    myOsmMap.Settings.MixedContentMode = MixedContentHandling.AlwaysAllow;
                    try
                    {
                        string appVersion = Microsoft.Maui.ApplicationModel.AppInfo.Current.VersionString;
                        myOsmMap.Settings.UserAgentString = $"{myOsmMap.Settings.UserAgentString} Launcher21/{appVersion} (+https://github.com/launcher21/21Launcher)";
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                    myOsmMap.Touch += MapTouchHandler;

                    Java.Lang.Object bridge = NavigationServiceFactory.PoiTier == PoiServiceTier.Standard
                        ? new HereMapJsBridge(this)
                        : new OsmMapJsBridge(this);
                    myOsmMap.AddJavascriptInterface(bridge, "Android");
                    myOsmMap.SetWebViewClient(new WebViewClient());
                    cardView.AddView(myOsmMap, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

                    string htmlUrl = NavigationServiceFactory.PoiTier == PoiServiceTier.Standard
                        ? "file:///android_asset/NavigationMapHERE.html"
                        : "file:///android_asset/NavigationMapOSM.html";
                    myOsmMap.LoadUrl(htmlUrl);

                    // If this fragment is currently NOT the visible ViewPager page,
                    // mark the freshly-created WebView as Invisible immediately so
                    // Chromium does not start an onDraw / setRequestedFrameRate loop
                    // for an offscreen map. SetVisibleToUser will flip it back to
                    // Visible as soon as the page is selected.
                    if (!VisibleToUser)
                    {
                        try { myOsmMap.Visibility = ViewStates.Invisible; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        try
                        {
                            if (Build.VERSION.SdkInt >= BuildVersionCodes.VanillaIceCream)
                                myOsmMap.RequestedFrameRate = View.RequestedFrameRateCategoryNoPreference;
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        try { myOsmMap.OnPause(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    }
                    // Sync _mapVisibilityApplied with the initial state so that the
                    // idempotency guard in SetVisibleToUser does not skip the activation
                    // when SetVisibleToUser(true) was already called before AddMap()
                    // completed (deferred via View.Post).
                    _mapVisibilityApplied = VisibleToUser;
                }
                else
                {
                    var cardView = myView.FindViewById<CardView>(Resource.Id.cardViewNavigationMap);
                    cardView?.SetOnTouchListener(new MapTouchListener());

                    mapFrag = Android.Gms.Maps.SupportMapFragment.NewInstance();
                    ChildFragmentManager.BeginTransaction()
                        .Add(Resource.Id.cardViewNavigationMap, mapFrag, "mymapfragment")
                        .Commit();
                    mapFrag.GetMapAsync(this);
                }
                _mapTier = NavigationServiceFactory.PoiTier;
                mapIsInitilized = true;
                UpdateMapAttribution();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void MapTouchHandler(object? sender, View.TouchEventArgs e)
        {
            try
            {
                var view = sender as View;
                switch (e.Event?.Action)
                {
                    case MotionEventActions.Down:
                    case MotionEventActions.Move:
                        view?.Parent?.RequestDisallowInterceptTouchEvent(true);
                        break;
                    case MotionEventActions.Up:
                    case MotionEventActions.Cancel:
                        view?.Parent?.RequestDisallowInterceptTouchEvent(false);
                        break;
                }
                e.Handled = false;
            }
            catch (Exception) { e.Handled = false; }
        }

        private class MapTouchListener : Java.Lang.Object, View.IOnTouchListener
        {
            public bool OnTouch(View? v, MotionEvent? e)
            {
                try
                {
                    switch (e?.Action)
                    {
                        case MotionEventActions.Down:
                        case MotionEventActions.Move:
                            v?.Parent?.RequestDisallowInterceptTouchEvent(true);
                            break;
                        case MotionEventActions.Up:
                        case MotionEventActions.Cancel:
                            v?.Parent?.RequestDisallowInterceptTouchEvent(false);
                            break;
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                return false;
            }
        }

        private void RemoveMap()
        {
            try
            {
                if (myOsmMap is not null)
                {
                    {
                        // Tear the WebView down
                        // Destroy() directly while the renderer still has pending
                        // draw callbacks causes native heap corruption:
                        //   "Scudo ERROR: invalid chunk state when deallocating ..."
                        //   "FORTIFY: pthread_mutex_lock called on a destroyed mutex"
                        // followed by SIGABRT. That presents to the user as the app
                        // "freezing" for a few seconds (StatusTile stops updating,
                        // ViewPager no longer switches pages) right before the
                        // process is killed by the OS.
                        try { myOsmMap.StopLoading(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        try { myOsmMap.LoadUrl("about:blank"); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        try { myOsmMap.OnPause(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        try { myOsmMap.ClearHistory(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        try { myOsmMap.RemoveAllViews(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        try { myOsmMap.SetWebViewClient(new WebViewClient()); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                        var cardView = myView?.FindViewById<CardView>(Resource.Id.cardViewNavigationMap);
                        try { cardView?.RemoveView(myOsmMap); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                        try { myOsmMap.Destroy(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        myOsmMap = null;
                        osmMapReady = false;
                    }
                }
                else if (mapFrag is not null && View is not null)
                {
                    ChildFragmentManager.BeginTransaction()
                    .Remove(mapFrag)
                    .Commit();
                    mapFrag = null;
                }
                var mapCompass = myView?.FindViewById<ImageView>(Resource.Id.imageViewNavigationMapCompass);
                if (mapCompass is not null) mapCompass.Visibility = ViewStates.Gone;
                _mapTier = null;
                mapIsInitilized = false;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void InitData()
        {
            try
            {
                if (Activity is not null && myView is not null && !searchButtonsInitilized)
                {
                    searchButtonsInitilized = true;
                    Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            var loadingView = myView.FindViewById<LinearLayout>(Resource.Id.viewLoadingNavigationPlaces);
                            if (loadingView is not null)
                            {
                            loadingView.Visibility = ViewStates.Visible;
                            }
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                    if (myDataAdapter is null)
                    {
                        var recyclerView = myView.FindViewById<RecyclerView>(Resource.Id.recyclerViewNavigationMapPlaces);
                        if (recyclerView is not null)
                        {
                        myDataAdapter = new NavigationPlacesAlbumAdapter(Activity, recyclerView, myParentPage.ModuleID);
                        try { myDataAdapter.ItemClick -= SearchOnItemClick; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        try { myDataAdapter.ItemClick += SearchOnItemClick; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        try { myDataAdapter.DataSet -= DataSet; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        try { myDataAdapter.DataSet += DataSet; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        }
                    }
                    myDataAdapter?.DataLoad();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void DataSet(object? sender, bool success)
        {
            try
            {
                var loadingView = myView.FindViewById<LinearLayout>(Resource.Id.viewLoadingNavigationPlaces);
                if (loadingView is not null)
                {
                loadingView.Visibility = ViewStates.Gone;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SetLayout()
        {
            try
            {
                if (AppLayout.AppStyle is null || AppLayout.AppSize is null)
                    return;

                bool myShowSearch = mySettings.Get("NavigationMapSearchShow", true);

                isSquare = AppLayout.IsViewNearlySquare((double)myView.Width, (double)myView.Height) || AppLayout.AppStyle.ModuleFixedSquareFormat;
                ModuleLayout myModuleLayout = new ModuleLayout();
                ModuleMargin myViewInnerMargin = myModuleLayout.GetModuleMargins(myParentPage.PageStyle, myParentPage.PageModuleNum);

                ConstraintLayout? mainView = myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutNavigationMapMain);
                if (mainView is null)
                    return;

                var bottomSheetContainer = myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutBottomSheetContainerNavigationMap);
                if (bottomSheetContainer?.LayoutParameters is not null)
                {
                if (isSquare)
                {
                    bottomSheetContainer.LayoutParameters.Height = (int)(mainView.Height * 0.7);
                }
                else
                {
                    bottomSheetContainer.LayoutParameters.Height = (AppLayout.AppSize.Height - myViewInnerMargin.Top - myViewInnerMargin.Bottom) / 2;
                }
                }

                if (myShowSearch) { myViewInnerMargin.Bottom = myViewInnerMargin.Bottom + AppLayout.AppStyle.BottomSheetPeekHeight; }

                var mapMainLayout = myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutNavigationMapMain);
                if (mapMainLayout is not null)
                {
                myModuleLayout.SetModuleLayout(mapMainLayout, myViewFrameStyle, myViewInnerMargin);
                }

                var mapCardView = myView.FindViewById<CardView>(Resource.Id.cardViewNavigationMap);
                if (mapCardView is not null)
                {
                AppLayout.SetCardViewRoundCornersStyle(mapCardView);
                }

                SetLayoutBottomSheet(myShowSearch);

                int spacing = (int)(myView.Height * 0.0125);
                if (myView.FindViewById<SeekBar>(Resource.Id.NavigationMapSeekBarZoom)?.LayoutParameters is ViewGroup.MarginLayoutParams zoomParams)
                {
                    zoomParams.TopMargin = spacing;
                    zoomParams.BottomMargin = spacing;
                }
                AppLayout.AppLayoutApply(mainView);
                foreach (var fab in new[] { fabMenu, fabFollowMe, fabSearch, fabMarkerOff, fabView })
                {
                    if (fab is not null) AppLayout.SetFABStyle(fab);
                }
                SetSwipeZoneWidth();
                FollowMeSetButtonValue(followMe);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private int GetPlacesButtonsSquareHeight(LinearLayout row, LinearLayout? mapMainLayout, ModuleMargin margin)
        {
            try
            {
                int rowWidth = mapMainLayout is not null && mapMainLayout.Width > 0
                    ? mapMainLayout.Width - mapMainLayout.PaddingLeft - mapMainLayout.PaddingRight
                    : myView.Width - margin.Left - margin.Right;
                rowWidth -= row.PaddingLeft + row.PaddingRight;

                int buttonCount = 0;
                int horizontalMargins = 0;
                for (int i = 0; i < row.ChildCount; i++)
                {
                    var child = row.GetChildAt(i);
                    if (child is null || child.Visibility == ViewStates.Gone) continue;
                    buttonCount++;
                    if (child.LayoutParameters is ViewGroup.MarginLayoutParams mp)
                        horizontalMargins += Math.Max(mp.LeftMargin, mp.MarginStart) + Math.Max(mp.RightMargin, mp.MarginEnd);
                }
                if (buttonCount == 0 || rowWidth <= 0) return 0;

                int buttonSize = (rowWidth - horizontalMargins) / buttonCount;
                int maxHeight = myView.Height > 0 ? myView.Height / 5 : buttonSize;
                int minHeight = (AppLayout.AppStyle?.BottomSheetPeekHeight ?? 0) * 2;
                return Math.Max(minHeight, Math.Min(buttonSize, maxHeight));
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); return 0; }
        }

        private void SetLayoutBottomSheet(bool showSearch)
        {
            try
            {
                if (AppLayout.AppStyle is null || AppLayout.AppSize is null)
                    return;

                var bottomSheetContainer = myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutBottomSheetContainerNavigationMap);
                if (bottomSheetContainer is null)
                    return;

                if (showSearch)
                {
                    bottomSheetContainer.Visibility = ViewStates.Visible;
                    AppLayout.SetBottomSheetStyle(bottomSheetContainer);

                    var myBottomSheetDrag = myView.FindViewById<ConstraintLayout>(Resource.Id.constraintlayoutBottomSheetNavigationMapHeader);
                    if (myBottomSheetDrag?.LayoutParameters is not null)
                    {
                    myBottomSheetDrag.LayoutParameters.Height = AppLayout.AppStyle.BottomSheetPeekHeight;
                    myBottomSheetDrag.SetPadding(AppLayout.AppSize.LayoutBaseSize, 0, AppLayout.AppSize.LayoutBaseSize, 0);
                    }

                    ModuleLayout myModuleLayout = new ModuleLayout();
                    ModuleMargin myViewInnerMargin = myModuleLayout.GetModuleMargins(myParentPage.PageStyle, myParentPage.PageModuleNum);

                    var bottomSheetCoordinator = myView.FindViewById<CoordinatorLayout>(Resource.Id.coordinatorLayoutBottomSheetContainerNavigationMap);
                    if (bottomSheetCoordinator is not null)
                    {
                    myModuleLayout.SetModuleLayout(bottomSheetCoordinator, myViewFrameStyle, myViewInnerMargin);
                    }

                    //ImageView myBottomSheetSwitch = myView.FindViewById<ImageView>(Resource.Id.imageViewBottomSheetSwitchNavigationMap);
                    //myBottomSheetSwitch.LayoutParameters.Height = (int)(AppLayout.AppStyle.FAButtonSize * 0.6);
                    //myBottomSheetSwitch.LayoutParameters.Width = (int)(AppLayout.AppStyle.FAButtonSize * 0.6);

                    myView.FindViewById<RecyclerView>(Resource.Id.recyclerViewNavigationMapPlaces)?.ScrollToPosition(1);
                }
                else
                {
                    bottomSheetContainer.Visibility = ViewStates.Gone;
                }

            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void OnMapReady(GoogleMap map)
        {
            try
            {
                map.MapType = GoogleMap.MapTypeNormal;
                map.UiSettings.ZoomControlsEnabled = false;
                // The built-in compass has no click event and hides when north is up.
                map.UiSettings.CompassEnabled = false;
                map.UiSettings.MyLocationButtonEnabled = true;
                map.SetPadding(0, 0, 0, 0);

                try { map.MyLocationButtonClick -= MapMyLocationButtonClickedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { map.MyLocationButtonClick += MapMyLocationButtonClickedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                myMap = map;

                var looper = Looper.MainLooper;
                if (looper is not null)
                {
                    (_mainHandler ?? new Handler(looper)).PostDelayed(delegate { try { MoveCameraToPosition(null as LatLng, -1f, true, true, true, true); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); } }, 1000);
                }

                try { myMap.CameraChange -= CameraChangeEventHandler; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myMap.CameraChange += CameraChangeEventHandler; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myMap.CameraMove -= CameraMoveEventHandler; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myMap.CameraMove += CameraMoveEventHandler; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                var mapCompass = myView?.FindViewById<ImageView>(Resource.Id.imageViewNavigationMapCompass);
                if (mapCompass is not null) mapCompass.Visibility = ViewStates.Visible;
                // Throws without permission, which would skip the rest of the map setup
                if (PermissionCheck.PermissionManager.HasLocationPermission())
                    myMap.MyLocationEnabled = true;

                try { myMap.MyLocationChange -= MyLocationChangeEventHandler; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myMap.MyLocationChange += MyLocationChangeEventHandler; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myMap.MapClick -= MapClickEventHandler; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myMap.MapClick += MapClickEventHandler; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myMap.CameraMoveStarted -= CameraMoveStartedEventHandler; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myMap.CameraMoveStarted += CameraMoveStartedEventHandler; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myMap.MarkerClick -= MarkerClickEventHandler; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myMap.MarkerClick += MarkerClickEventHandler; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                SetMapStyle();
                UpdateMapAttribution();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        internal void LocationPermissionGranted()
        {
            try
            {
                if (myView is null) return;
                if (!UseWebViewMap)
                {
                    if (myMap is null) return;
                    myMap.MyLocationEnabled = true;
                }
                MoveCameraToPosition(null as LatLng, -1f, true, true, true, true);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        // Search/route data from another provider than the map needs a visible credit.
        // The OSM and Google maps credit themselves, the HERE web map does not.
        private void UpdateMapAttribution()
        {
            try
            {
                var cardView = myView?.FindViewById<CardView>(Resource.Id.cardViewNavigationMap);
                if (cardView is null || Activity is null) return;

                var map = NavigationServiceFactory.PoiTier;
                var data = NavigationServiceFactory.DataTier;
                var credits = new List<string>(2);
                if (map == PoiServiceTier.Standard || (data == PoiServiceTier.Standard && map != data)) credits.Add("© HERE");
                if (data == PoiServiceTier.Free && map != data) credits.Add("© OpenStreetMap");
                string text = string.Join(" · ", credits);

                if (_mapAttribution is not null && _mapAttribution.Parent != cardView)
                    _mapAttribution = null;

                if (_mapAttribution is null)
                {
                    if (text.Length == 0) return;

                    float density = Activity.Resources?.DisplayMetrics?.Density ?? 1f;
                    int padding = (int)(4 * density);
                    _mapAttribution = new TextView(Activity) { Tag = "nostyle", Elevation = 8 * density };
                    _mapAttribution.SetTextSize(Android.Util.ComplexUnitType.Sp, 10);
                    _mapAttribution.SetTextColor(Android.Graphics.Color.Black);
                    _mapAttribution.SetBackgroundColor(Android.Graphics.Color.Argb(180, 255, 255, 255));
                    _mapAttribution.SetPadding(padding, 0, padding, 0);
                    cardView.AddView(_mapAttribution, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent,
                        ViewGroup.LayoutParams.WrapContent, GravityFlags.Bottom | GravityFlags.CenterHorizontal));
                }

                _mapAttribution.Text = text;
                _mapAttribution.Visibility = text.Length > 0 ? ViewStates.Visible : ViewStates.Gone;
                _mapAttribution.BringToFront();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void MapMyLocationButtonClickedEvent(object? sender, EventArgs? args)
        {
            try
            {
                FollowMeSetButtonValue(true);
                MoveCameraToPosition(null as LatLng, -1f, true, true, true);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SetMapStyle()
        {
            try
            {
                if (UseWebViewMap)
                {
                    bool dark = AppLayout.AppModeCurrent == AppLayout.AppModeValue.dark;
                    int mapStyle = dark ? mySettings.Get("NavigationMapTypeDark", 3) : mySettings.Get("NavigationMapTypeLight", 3);
                    string styleKey = GetWebViewStyleKey(mapStyle);
                    EvalJs($"setTileLayer({(dark ? "true" : "false")}, '{styleKey}')");
                    return;
                }

                int myMapStyle = 1;
                if (AppLayout.AppModeCurrent == AppLayout.AppModeValue.dark)
                {
                    myMapStyle = mySettings.Get("NavigationMapTypeDark", 3);
                }
                else
                {
                    myMapStyle = mySettings.Get("NavigationMapTypeLight", 1);
                }

                if (myMapStyle >= 200) // Native Google Map Types (201-205)
                {
                    myMap.SetMapStyle(null);
                    myMap.MapType = myMapStyle switch
                    {
                        202 => GoogleMap.MapTypeSatellite,
                        203 => GoogleMap.MapTypeHybrid,
                        204 => GoogleMap.MapTypeTerrain,
                        _   => GoogleMap.MapTypeNormal
                    };
                }
                else // Custom JSON styles (1-10) - all use MapTypeNormal
                {
                    if (Activity is null)
                        return;

                    myMap.MapType = GoogleMap.MapTypeNormal;
                    myMap.SetMapStyle(myMapStyle switch
                    {
                        2  => MapStyleOptions.LoadRawResourceStyle(Activity, Resource.Raw.mapstylenight),
                        3  => MapStyleOptions.LoadRawResourceStyle(Activity, Resource.Raw.mapstyleelegant),
                        4  => MapStyleOptions.LoadRawResourceStyle(Activity, Resource.Raw.mapstyleblue),
                        5  => MapStyleOptions.LoadRawResourceStyle(Activity, Resource.Raw.mapstyleaubergine),
                        6  => MapStyleOptions.LoadRawResourceStyle(Activity, Resource.Raw.mapstyledetails),
                        7  => MapStyleOptions.LoadRawResourceStyle(Activity, Resource.Raw.mapstylenature),
                        8  => MapStyleOptions.LoadRawResourceStyle(Activity, Resource.Raw.mapstyleretro),
                        9  => MapStyleOptions.LoadRawResourceStyle(Activity, Resource.Raw.mapstyledarkblue),
                        10 => MapStyleOptions.LoadRawResourceStyle(Activity, Resource.Raw.mapstylesilver),
                        _  => MapStyleOptions.LoadRawResourceStyle(Activity, Resource.Raw.mapstylestandard)
                    });
                }

                OrientationNorth = mySettings.Get("NavigationMapNorth", false);
                myMap.TrafficEnabled = mySettings.Get("NavigationMapTraffic", false);

                bool myMap3D = mySettings.Get("NavigationMap3D", false);
                float myMapTilt = myMap.CameraPosition.Tilt;
                if (myMap3D & myMap.CameraPosition.Tilt == 0)
                {
                    myMapTilt = 45;
                }
                else if (!myMap3D & myMap.CameraPosition.Tilt != 0)
                {
                    myMapTilt = 0;
                }
                if (myMapTilt != myMap.CameraPosition.Tilt)
                {
                    CameraPosition.Builder builder = CameraPosition.InvokeBuilder();
                    builder.Target(myMap.CameraPosition.Target);
                    builder.Zoom(myMap.CameraPosition.Zoom);
                    builder.Bearing(myMap.CameraPosition.Bearing); //direction north
                    builder.Tilt(myMapTilt); //camera angle 0 looking direct down

                    CameraPosition cameraPosition = builder.Build();
                    CameraUpdate cameraUpdate = CameraUpdateFactory.NewCameraPosition(cameraPosition);
                    myMap.AnimateCamera(cameraUpdate);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SetZoomLevel()
        {
            try
            {
                var seekBar = myView?.FindViewById<SeekBar>(Resource.Id.NavigationMapSeekBarZoom);
                if (seekBar is null) return;

                int newZoomLevel = seekBar.Progress / 100;

                if (UseWebViewMap)
                {
                    EvalJs($"setZoom({newZoomLevel})");
                    return;
                }

                if (newZoomLevel != myMap.CameraPosition.Zoom)
                {
                    CameraPosition.Builder builder = CameraPosition.InvokeBuilder();
                    builder.Target(myMap.CameraPosition.Target);
                    builder.Zoom(newZoomLevel);
                    builder.Bearing(myMap.CameraPosition.Bearing);
                    builder.Tilt(myMap.CameraPosition.Tilt);
                    CameraPosition cameraPosition = builder.Build();
                    CameraUpdate cameraUpdate = CameraUpdateFactory.NewCameraPosition(cameraPosition);
                    myMap.AnimateCamera(cameraUpdate);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void InitFabMenu()
        {
            try
            {
                fabMenu = myView.FindViewById<FloatingActionButton>(Resource.Id.fabNavigationMapMenu);
                fabFollowMe = myView.FindViewById<FloatingActionButton>(Resource.Id.fabNavigationMapFollowMe);
                fabSearch = myView.FindViewById<FloatingActionButton>(Resource.Id.fabNavigationMapSearch);
                fabMarkerOff = myView.FindViewById<FloatingActionButton>(Resource.Id.fabNavigationMapMarkerOff);
                fabView = myView.FindViewById<FloatingActionButton>(Resource.Id.fabNavigationMapView);

                if (fabMenu is not null) { fabMenu.Click -= OnFabMenuClick; fabMenu.Click += OnFabMenuClick; fabMenu.BringToFront(); }
                if (fabFollowMe is not null) { fabFollowMe.Click -= OnFabFollowMeClick; fabFollowMe.Click += OnFabFollowMeClick; }
                if (fabSearch is not null) { fabSearch.Click -= OnFabSearchClick; fabSearch.Click += OnFabSearchClick; }
                if (fabMarkerOff is not null) { fabMarkerOff.Click -= OnFabMarkerOffClick; fabMarkerOff.Click += OnFabMarkerOffClick; }
                if (fabView is not null) { fabView.Click -= OnFabViewClick; fabView.Click += OnFabViewClick; }

                FabMenuShow(false, false);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void OnFabMenuClick(object? sender, EventArgs e) => FabMenuShow(!fabMenuOpen, true);
        private void OnFabFollowMeClick(object? sender, EventArgs e) { FabMenuShow(false, true); FollowMeButtonClick(sender, e); }
        private void OnFabSearchClick(object? sender, EventArgs e) { FabMenuShow(false, true); SearchPositionButtonClick(sender, e); }
        private void OnFabMarkerOffClick(object? sender, EventArgs e) { FabMenuShow(false, true); ButtonNavigationMapMarkerOffClickedEvent(sender, e); }
        private void OnFabViewClick(object? sender, EventArgs e) { FabMenuShow(false, true); ButtonNavigationMapViewClickedEvent(sender, e); }

        private void FabMenuShow(bool show, bool animate)
        {
            try
            {
                if (AppLayout.AppStyle is null) return;
                fabMenuOpen = show;

                // Order bottom to top: view, marker off, search, follow me
                var ctx = Context;
                var items = new List<(View? Fab, int TextId)>
                {
                    (fabView, Resource.String.MapView),
                    (fabMarkerOff, Resource.String.MapMarkerOff),
                    (fabSearch, Resource.String.MapSearch),
                    (fabFollowMe, Resource.String.MapFollowMe),
                };

                float move = AppLayout.AppStyle.FAButtonSize * 1.25f;
                int slot = 0;
                foreach (var (fab, textId) in items)
                {
                    if (fab is null) continue;
                    if (show)
                    {
                        slot++;
                        float y = -move * slot;
                        fab.Visibility = ViewStates.Visible;
                        fab.BringToFront();
                        if (animate) fab.Animate()?.TranslationY(y)?.Alpha(1f)?.SetDuration(FabMenuAnimationMs)?.Start();
                        else { fab.TranslationY = y; fab.Alpha = 1f; }
                        Launcher21.Controls.FabMenuLabels.Show(fab, ctx?.GetString(textId), y, animate);
                    }
                    else if (animate && fab.Visibility == ViewStates.Visible)
                    {
                        Launcher21.Controls.FabMenuLabels.Hide(fab);
                        var target = fab;
                        fab.Animate()?.TranslationY(0)?.Alpha(0f)?.SetDuration(FabMenuAnimationMs)
                            ?.WithEndAction(new Java.Lang.Runnable(() => { if (!fabMenuOpen) target.Visibility = ViewStates.Gone; }))?.Start();
                    }
                    else
                    {
                        Launcher21.Controls.FabMenuLabels.Hide(fab, false);
                        fab.TranslationY = 0;
                        fab.Visibility = ViewStates.Gone;
                    }
                }
                fabMenu?.BringToFront();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void FollowMeButtonClick(object? sender, EventArgs? args)
        {
            try
            {
                if (!followMe)
                {
                    FollowMeSetButtonValue(true);
                    MoveCameraToPosition(null as LatLng, -1f, true, true, true);
                }
                else
                {
                    FollowMeSet(false);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void MapClickEventHandler(object? sender, GoogleMap.MapClickEventArgs args)
        {
            try
            {
                //FollowMeSet(false);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void MyLocationChangeEventHandler(object? sender, GoogleMap.MyLocationChangeEventArgs args)
        {
            try
            {
                if (followMe && VisibleToUser && !cameraAnimating)
                {
                    float bearing = 0f;
                    if (!OrientationNorth)
                    {
                        if (CompassBearing > 0f) { bearing = CompassBearing; } else { bearing = args.Location.Bearing; }
                    }
                    MoveCameraToPosition(new LatLng(args.Location.Latitude, args.Location.Longitude), bearing, false, followMe);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void CameraMoveEventHandler(object? sender, EventArgs args)
        {
            try
            {
                var mapCompass = myView?.FindViewById<ImageView>(Resource.Id.imageViewNavigationMapCompass);
                if (mapCompass is not null) mapCompass.Rotation = -myMap.CameraPosition.Bearing;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void OnMapCompassClick(object? sender, EventArgs e)
        {
            try
            {
                FabMenuShow(false, true);

                // In north mode a manually rotated map is first aligned again without switching the mode.
                float offNorth = Math.Abs((myMap.CameraPosition.Bearing + 540f) % 360f - 180f);
                if (!OrientationNorth || offNorth <= 1f)
                {
                    OrientationNorth = !OrientationNorth;
                    mySettings.Put("NavigationMapNorth", OrientationNorth);
                }

                if (OrientationNorth)
                {
                    CameraPosition.Builder builder = CameraPosition.InvokeBuilder(myMap.CameraPosition);
                    builder.Bearing(0f);
                    myMap.AnimateCamera(CameraUpdateFactory.NewCameraPosition(builder.Build()));
                }
                else
                {
                    // Rotating only happens while following the own position.
                    MoveCameraToPosition(null as LatLng, CompassBearing > 0f ? CompassBearing : -1f, true, true, true);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void CameraMoveStartedEventHandler(object? sender, GoogleMap.CameraMoveStartedEventArgs args)
        {
            try
            {
                switch (args.Reason)
                {
                    case 1:
                        FollowMeSet(false);
                        SetMapInUse();
                        break;
                    case 2: //REASON_API_ANIMATION ->  Non - gesture animation initiated in response to user actions. For example: zoom buttons, my location button, or marker clicks.
                        break;
                    case 3: //REASON_DEVELOPER_ANIMATION ->  Developer initiated animation.
                        break;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SetMapInUse()
        {
            try
            {
                UserLastMapUse = DateTime.Now;
                var mapMain = myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutNavigationMapMain);
                mapMain?.Parent?.RequestDisallowInterceptTouchEvent(true);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void FollowMeSet(bool newValue)        {
            try
            {
                followMe = newValue;
                FollowMeSetButtonValue(followMe);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void FollowMeSetButtonValue(bool ButtonOn)
        {
            try
            {
                if (Activity is not null && AppLayout.AppStyle is not null)
                {
                    Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            if (fabFollowMe is not null && AppLayout.AppStyle is not null)
                                fabFollowMe.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(ButtonOn ? AppLayout.AppStyle.ColorAccent : AppLayout.AppStyle.ColorText);
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void CameraChangeEventHandler(object? sender, GoogleMap.CameraChangeEventArgs args)
        {
            try
            {
                var zoomSeekBar = myView.FindViewById<SeekBar>(Resource.Id.NavigationMapSeekBarZoom);
                if (zoomSeekBar is not null)
                {
                    zoomSeekBar.Progress = (int)(args.Position.Zoom * 100);
                }

                if (args.Position.Tilt > 0 && !mapIs3D)
                {
                    mapIs3D = true;
                    mySettings.Put("NavigationMap3D", mapIs3D);
                }
                else if (args.Position.Tilt == 0 && mapIs3D)
                {
                    mapIs3D = false;
                    mySettings.Put("NavigationMap3D", mapIs3D);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void MarkerClickEventHandler(object? sender, GoogleMap.MarkerClickEventArgs args)
        {
            try
            {
                if (args.Marker.IsInfoWindowShown)
                {
                    args.Marker.HideInfoWindow();
                }
                else
                {
                    if (args.Marker.Snippet is null)
                    {
                        args.Marker.ShowInfoWindow();
                    }
                    else
                    {
                        if (Activity is null)
                            return;

                        PlaceInfoWindow myPlaceInfo = new PlaceInfoWindow();

                        if (curTravelMode == "")
                        {
                            string myTravelMode = mySettings.Get("NavigationMapDefaultTravelMode", "driving");
                            myPlaceInfo.ShowPlaceInfo(Activity, args.Marker.Snippet, myTravelMode);
                        }
                        else
                        {
                            myPlaceInfo.ShowPlaceInfo(Activity, args.Marker.Snippet, curTravelMode);
                        }
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void MoveCameraToPosition(LatLng? toPosition, float bearing, bool changeFollowMe, bool setFollowMeTo, bool MoveToMyPosition = false, bool isInitilize = false)
        {
            try
            {
                LatLng targetPosition;

                if (MoveToMyPosition || toPosition is null)
                {
                    var myCurlocation = await NavigationServiceFactory.Create().GetLastKnownLocation();
                    targetPosition = new LatLng(myCurlocation.Latitude, myCurlocation.Longitude);
                }
                else
                {
                    targetPosition = toPosition;
                }

                if (UseWebViewMap)
                {
                    float zoom = (isInitilize || (MoveToMyPosition && (osmCameraZoom < 6f || osmCameraZoom > 16f))) ? 11f : osmCameraZoom;
                    string lat = targetPosition.Latitude.ToString(CultureInfo.InvariantCulture);
                    string lng = targetPosition.Longitude.ToString(CultureInfo.InvariantCulture);
                    string z = zoom.ToString(CultureInfo.InvariantCulture);
                    EvalJs($"moveToPosition({lat}, {lng}, {z})");
                    if (MoveToMyPosition)
                        EvalJs($"setMyLocation({lat}, {lng})");
                    osmCameraCenter = targetPosition;
                    if (changeFollowMe) FollowMeSet(setFollowMeTo);
                    return;
                }

                CameraPosition.Builder builder = CameraPosition.InvokeBuilder();
                builder.Target(new GmsLatLng(targetPosition.Latitude, targetPosition.Longitude));

                if (isInitilize | (MoveToMyPosition && (myMap.CameraPosition.Zoom < 6 | myMap.CameraPosition.Zoom > 16)))
                {
                    builder.Zoom(11);
                }
                else
                {
                    builder.Zoom(myMap.CameraPosition.Zoom);
                }
                if (bearing < 0)
                {
                    builder.Bearing(OrientationNorth && MoveToMyPosition ? 0f : myMap.CameraPosition.Bearing);
                }
                else
                {
                    builder.Bearing(bearing); //user direction
                }

                builder.Tilt(myMap.CameraPosition.Tilt); //camera angle 0 looking direct down

                CameraPosition cameraPosition = builder.Build();
                CameraUpdate cameraUpdate = CameraUpdateFactory.NewCameraPosition(cameraPosition);

                if (changeFollowMe) FollowMeSet(setFollowMeTo);
                var moveCallBack = new CameraMoveCallback();
                moveCallBack.Finishing += (ss, ee) => { cameraAnimating = false; };
                cameraAnimating = true;
                myMap.AnimateCamera(cameraUpdate, moveCallBack);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SearchOnItemClick(object? sender, NavigationPlace curItem)
        {
            try
            {
                if (curItem is not null)
                {
                    DoPlacesSearch(curItem.Type, curItem.Image, curItem.Markercolor);
                    BottomSheetCollapse(true);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void DoPlacesSearch(string searchFor, Drawable markerIcon, Color markerColor)
        {
            var loadingOverlay = myView?.FindViewById<FrameLayout>(Resource.Id.frameLayoutNavigationMapLoading);
            var loadingText = myView?.FindViewById<TextView>(Resource.Id.textViewNavigationMapLoading);
            void OnRetrying() => Activity?.RunOnUiThread(() => loadingText?.SetText(Resource.String.MapPoiSearchRetrying));
            OverpassNearbyService.RetryingAlternatives += OnRetrying;
            try
            {
                if (Activity is null || Resources is null) return;

                RemoveMarkerOnMap();

                loadingText?.SetText(Resource.String.MapPoiSearchRunning);
                if (loadingOverlay is not null) loadingOverlay.Visibility = ViewStates.Visible;

                // Zoom in
                const float minPoiZoom = 12f;
                if (UseWebViewMap)
                {
                    if (osmCameraZoom < minPoiZoom)
                    {
                        osmCameraZoom = minPoiZoom;
                        EvalJs($"setZoom({minPoiZoom.ToString(CultureInfo.InvariantCulture)})");
                    }
                }
                else if (myMap.CameraPosition.Zoom < minPoiZoom)
                {
                    myMap.MoveCamera(CameraUpdateFactory.ZoomTo(minPoiZoom));
                }

                //current center position on map
                LatLng myCenterLocation = UseWebViewMap
                    ? osmCameraCenter
                    : new LatLng(myMap.CameraPosition.Target.Latitude, myMap.CameraPosition.Target.Longitude);

                INavigationFunctions myNavFunctions = NavigationServiceFactory.Create();

                string myPlaces = await myNavFunctions.GetLocationNearBy(myCenterLocation, GetVisibleRadiusInMeters(), searchFor);

                if (loadingOverlay is not null) loadingOverlay.Visibility = ViewStates.Gone;

                if (string.IsNullOrEmpty(myPlaces) && NavigationServiceFactory.DataTier == PoiServiceTier.Free && OverpassNearbyService.LastRequestServerUnavailable)
                {
                    Toast.MakeText(Activity, Resources.GetString(Resource.String.MapPoiServerOverloaded), ToastLength.Long)?.Show();
                    return;
                }

                Drawable? myMarker = Activity.GetDrawable(Resource.Drawable.placemarker);
                if (myMarker is not null)
                {
                    myMarker.SetTint(markerColor);
                }
                if (myMarker is not null)
                {
                    var combinedBitmap = myNavFunctions.GetCombinedBitmap(myMarker, markerIcon, new System.Drawing.Size(AppLayout.DpToPixel(48), AppLayout.DpToPixel(48)));
                    if (combinedBitmap is not null)
                    {
                        DrawPlacesOnMap(myPlaces, searchFor, combinedBitmap, markerColor, markerIcon);
                    }
                }
            }
            catch (Exception)
            {
                if (loadingOverlay is not null) loadingOverlay.Visibility = ViewStates.Gone;
            }
            finally
            {
                OverpassNearbyService.RetryingAlternatives -= OnRetrying;
            }
        }

        private void DrawPlacesOnMap(string strPlacesJson, string placeType, Bitmap markerIcon, Color searchTypeColor, Drawable searchTypeIcon)
        {
            try
            {
                if (Activity is null || Resources is null) return;

                var placesData = JsonConvert.DeserializeObject<ParserLocation>(strPlacesJson);

                if (placesData?.results?.Count > 0)
                {
                    Activity.RunOnUiThread(() => FabMenuShow(true, true));
                    if (UseWebViewMap)
                    {
                        string hexColor = "#"
                            + searchTypeColor.R.ToString("X2")
                            + searchTypeColor.G.ToString("X2")
                            + searchTypeColor.B.ToString("X2");
                        foreach (var curLoc in placesData.results)
                        {
                            string photoKey = curLoc.photos is not null && curLoc.photos[0] is not null ? curLoc.photos[0].photo_reference : "";
                            bool isOpenNow = curLoc.opening_hours?.open_now ?? true;
                            var curLatLng = new LatLng(curLoc.geometry.location.lat, curLoc.geometry.location.lng);
                            var myLocInfo = new CustomMarkerPopupInfos(curLoc.place_id, placeType, curLoc.name, curLoc.vicinity, curLatLng.Latitude, curLatLng.Longitude, photoKey, isOpenNow, curLoc.rating, curLoc.user_ratings_total, curLoc.price_level);
                            string snippet = Uri.EscapeDataString(JsonConvert.SerializeObject(myLocInfo));
                            string lat = curLatLng.Latitude.ToString(CultureInfo.InvariantCulture);
                            string lng = curLatLng.Longitude.ToString(CultureInfo.InvariantCulture);
                            EvalJs($"addMarker({lat}, {lng}, '{EscapeJs(curLoc.name)}', '{hexColor}', '{snippet}')");
                        }
                    }
                    else
                    {
                        foreach (var curLoc in placesData.results)
                        {
                            MarkerOptions locMarkerOptions = new MarkerOptions();
                            locMarkerOptions.SetPosition(new GmsLatLng(curLoc.geometry.location.lat, curLoc.geometry.location.lng));
                            locMarkerOptions.SetTitle(curLoc.name);

                            string photoKey = "";
                            if (curLoc.photos is not null && curLoc.photos[0] is not null) { photoKey = curLoc.photos[0].photo_reference; }

                            bool isOpenNow = true;
                            if (curLoc.opening_hours is not null) { isOpenNow = curLoc.opening_hours.open_now; }

                            LatLng curLatLng = new LatLng(curLoc.geometry.location.lat, curLoc.geometry.location.lng);

                            CustomMarkerPopupInfos myLocInfo = new CustomMarkerPopupInfos(curLoc.place_id, placeType, curLoc.name, curLoc.vicinity, curLatLng.Latitude, curLatLng.Longitude, photoKey, isOpenNow, curLoc.rating, curLoc.user_ratings_total, curLoc.price_level);
                            string myLocInfoJson = JsonConvert.SerializeObject(myLocInfo);
                            locMarkerOptions.SetSnippet(myLocInfoJson);
                            locMarkerOptions.SetIcon(BitmapDescriptorFactory.FromBitmap(markerIcon));
                            myMap.AddMarker(locMarkerOptions);
                        }
                    }
                }
                else
                {
                    if (Activity is not null && Resources is not null)
                    {
                        Toast.MakeText(Activity, Resources.GetString(Resource.String.MapSearchNoResult), ToastLength.Short)?.Show();
                    }
                }

            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void RemoveMarkerOnMap()
        {
            try
            {
                if (UseWebViewMap)
                {
                    EvalJs("clearMap()");
                }
                else
                {
                    myMap.Clear();
                }
                curTravelMode = "";
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SetMapMode(string mode = "")
        {
            try
            {

                if (Activity is null) return;

                MapStyleWindow myMapStyleWindow = new MapStyleWindow();
                myMapStyleWindow.ShowMapStyleSelection(Activity, myParentPage.ModuleID);
                try { myMapStyleWindow.Closed -= MapStyleWindowChangedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myMapStyleWindow.Closed += MapStyleWindowChangedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myMapStyleWindow.ValueChanged -= MapStyleWindowChangedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myMapStyleWindow.ValueChanged += MapStyleWindowChangedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void MapStyleWindowChangedEvent(object? sender, bool args)
        {
            try
            {
                SetMapStyle();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private int GetVisibleRadiusInMeters()
        {
            try
            {
                // Clamp zoom to [11, 15]: zoom 11 = ~10km, zoom 13 = ~2.5km, zoom 15 = ~600m (floor 1km)
                // This prevents absurdly large searches (zoom 8 = 78km = region-wide)
                // and ensures a minimum useful radius at street level.
                const int minRadiusMeters = 1000;
                const double minZoom = 11.0;
                const double maxZoom = 15.0;
                if (UseWebViewMap)
                {
                    double zoom = Math.Clamp((double)osmCameraZoom, minZoom, maxZoom);
                    double osmKm = (40000 / Math.Pow(2, zoom)) / 2;
                    return Math.Max((int)(osmKm * 1000), minRadiusMeters);
                }
                double curZoom = Math.Clamp((double)myMap.CameraPosition.Zoom, minZoom, maxZoom);
                double km = (40000 / Math.Pow(2, curZoom)) / 2;
                return Math.Max((int)(km * 1000), minRadiusMeters);
            }
            catch (Exception) { return 5000; }
        }

        private async void SearchRouteButtonClick(object? sender, EventArgs e)
        {
            try
            {
                if (Activity is null) return;

                if (NavigationServiceFactory.DataTier == PoiServiceTier.Premium)
                {
                    NavigationSettingsDialog.EnsurePlacesInitialized(Activity);
                    List<Place.Field> fields = new List<Place.Field>
                    {
                        Place.Field.Id,
                        Place.Field.DisplayName,
                        Place.Field.Location,
                        Place.Field.FormattedAddress
                    };
#pragma warning disable CS0618
                    Intent intent = new Autocomplete.IntentBuilder(AutocompleteActivityMode.Overlay, fields)
                        .Build(Activity);
#pragma warning restore CS0618
                    routeLocationLauncher?.Launch(intent);
                    return;
                }

                string hint = Activity.Resources?.GetString(Resource.String.MapSearch) ?? "Ort suchen";
                var selected = await LocationSearchHelper.ShowAsync(Activity, hint);
                if (selected is null) return;
                var (name, label, location) = selected.Value;
                CalculateRoute(location, name, label);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        internal async void CalculateRoute(LatLng destination, string destinationName, string destinationAddress)
        {
            try
            {
                if (Activity is not null)
                {
                    Toast.MakeText(Activity, Resources.GetString(Resource.String.MapSearchStarted), ToastLength.Short)?.Show();
                }

                //current center position on map
                LatLng myCenterLocation = UseWebViewMap
                    ? osmCameraCenter
                    : new LatLng(myMap.CameraPosition.Target.Latitude, myMap.CameraPosition.Target.Longitude);

                INavigationFunctions myNavFunctions = NavigationServiceFactory.Create();

                string myTravelMode = mySettings.Get("NavigationMapDefaultTravelMode", "driving");

                string myResult = await myNavFunctions.GetRoute(myCenterLocation, destination, myTravelMode);

                MapPlaceInformations myPlaceInfo = await myNavFunctions.GetPlaceAddress(myCenterLocation, Resources.GetString(Resource.String.MapStart));
                DrawRouteOnMap(myResult, myPlaceInfo.LocationName, myPlaceInfo.LocationAddress, Resources.GetString(Resource.String.MapDestination), destinationName + ", " + destinationAddress);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

        }

        public async void ShowRoute(MapRouteInformations routeInfo)
        {
            try
            {
                if (routeInfo != null)
                {

                    if (routeInfo.Start.LocationAddress == "")
                    {
                        LatLng myLocation = new LatLng(routeInfo.Start.LocationLat, routeInfo.Start.LocationLng);

                        INavigationFunctions myNavFunctions = NavigationServiceFactory.Create();
                        MapPlaceInformations myPlaceInfo = await myNavFunctions.GetPlaceAddress(myLocation, routeInfo.Start.LocationName);
                        routeInfo.Start.LocationAddress = myPlaceInfo.LocationAddress;
                    }
                    if (routeInfo.Destination.LocationAddress == "")
                    {
                        LatLng myLocation = new LatLng(routeInfo.Destination.LocationLat, routeInfo.Destination.LocationLng);

                        INavigationFunctions myNavFunctions = NavigationServiceFactory.Create();
                        MapPlaceInformations myPlaceInfo = await myNavFunctions.GetPlaceAddress(myLocation, routeInfo.Destination.LocationName);
                        routeInfo.Destination.LocationAddress = myPlaceInfo.LocationAddress;
                    }

                    DrawRouteOnMap(routeInfo.RouteData, routeInfo.Start.LocationName, routeInfo.Start.LocationAddress, routeInfo.Destination.LocationName, routeInfo.Destination.LocationAddress);
                    curTravelMode = routeInfo.TravelMode;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void DrawRouteOnMap(string jsonRouteData, string startName, string startAddress, string destinationName, string destinationAddress)
        {
            try
            {
                RemoveMarkerOnMap();

                var directionData = JsonConvert.DeserializeObject<ParserDirection>(jsonRouteData);
                if (directionData?.routes is null || directionData.routes.Count == 0 ||
                    directionData.routes[0]?.overview_polyline?.points is null)
                    return;

                //Decode Encoded Route
                var points = directionData.routes[0].overview_polyline.points;
                if (points is null) return;

                Activity?.RunOnUiThread(() => FabMenuShow(true, true));

                // -- Free / Standard tier: WebView ------------------------------------
                if (UseWebViewMap)
                {
                    EvalJs($"drawRoute('{EscapeJs(points)}')");

                    var osmLine = DecodePolyline(points);
                    if (osmLine is not null && osmLine.Count > 0)
                    {
                        var first = osmLine[0];
                        var last  = osmLine[osmLine.Count - 1];

                        string startSnippet = EscapeJs(JsonConvert.SerializeObject(
                            new CustomMarkerPopupInfos("|routestart|", "routestart", startName, startAddress, first.Latitude, first.Longitude, "", true, 0, 0, 0)));
                        string destSnippet  = EscapeJs(JsonConvert.SerializeObject(
                            new CustomMarkerPopupInfos("|routedestination|", "routedestination", destinationName, destinationAddress, last.Latitude, last.Longitude, "", true, 0, 0, 0)));

                        EvalJs($"addMarker({first.Latitude.ToString(CultureInfo.InvariantCulture)}, {first.Longitude.ToString(CultureInfo.InvariantCulture)}, '{EscapeJs(startName)}', '#388E3C', '{startSnippet}')");
                        EvalJs($"addMarker({last.Latitude.ToString(CultureInfo.InvariantCulture)}, {last.Longitude.ToString(CultureInfo.InvariantCulture)}, '{EscapeJs(destinationName)}', '#D32F2F', '{destSnippet}')");

                        string osmRouteText = UnitsService.FormatNavigationDistance(directionData.routes[0].legs[0].distance.value) + " - " + directionData.routes[0].legs[0].duration.text;
                        double centerLat = (first.Latitude  + last.Latitude)  / 2;
                        double centerLng = (first.Longitude + last.Longitude) / 2;
                        string routeSnippet = Uri.EscapeDataString(JsonConvert.SerializeObject(
                            new CustomMarkerPopupInfos("|routedescription|", "routedescription", destinationName, destinationAddress, centerLat, centerLng, osmRouteText, true, 0, 0, 0)));
                        EvalJs($"addTextLabel({centerLat.ToString(CultureInfo.InvariantCulture)}, {centerLng.ToString(CultureInfo.InvariantCulture)}, '{EscapeJs(osmRouteText)}', '{routeSnippet}')");
                    }
                    FollowMeSet(false);
                    return;
                }

                // -- Standard / Premium tier: Google Maps -----------------------------
                var line = PolyUtil.Decode(points);

                LatLngBounds.Builder builderCenter = new LatLngBounds.Builder();
                ArrayList routeList = new ArrayList();

                foreach (GmsLatLng item in line!)
                {
                    routeList.Add(item);
                    builderCenter.Include(item);
                }

                //Calculate center
                LatLngBounds bounds = builderCenter.Build();
                GmsLatLng routeCenter = bounds.Center;

                //Draw Polylines on Map
                PolylineOptions polylineOptions = new PolylineOptions()
                    .AddAll(routeList)
                    .InvokeWidth(10)
                    .InvokeColor(Android.Graphics.Color.Teal)
                    .InvokeStartCap(new SquareCap())
                    .InvokeEndCap(new SquareCap())
                    .InvokeJointType(JointType.Round)
                    .Geodesic(true);

                Android.Gms.Maps.Model.Polyline mPolyline = myMap.AddPolyline(polylineOptions);

                //Get first point and lastpoint
                GmsLatLng firstpoint = line[0];
                GmsLatLng lastpoint = line[line.Count - 1];

                //Pickup marker options
                INavigationFunctions myNavigationFunctions = NavigationServiceFactory.Create();
                MarkerOptions pickupMarkerOptions = new MarkerOptions();
                pickupMarkerOptions.SetPosition(firstpoint);
                pickupMarkerOptions.SetTitle(Resources.GetString(Resource.String.MapStart));
                Drawable? myMarkerStart = Activity?.GetDrawable(Resource.Drawable.placemarker);
                Drawable? startIcon = Activity?.GetDrawable(Resource.Drawable.PlaceStart);
                if (myMarkerStart is not null)
                {
                    myMarkerStart.SetTint(Color.DarkGreen);
                    if (startIcon is not null)
                    {
                        var combinedBitmapStart = myNavigationFunctions.GetCombinedBitmap(myMarkerStart, startIcon, new System.Drawing.Size(AppLayout.DpToPixel(48), AppLayout.DpToPixel(48)));
                        if (combinedBitmapStart is not null)
                        {
                            pickupMarkerOptions.SetIcon(BitmapDescriptorFactory.FromBitmap(combinedBitmapStart));
                        }
                    }
                }
                CustomMarkerPopupInfos myInfosStart = new CustomMarkerPopupInfos("|routestart|", "routestart", startName, startAddress, line[0].Latitude, line[0].Longitude, "", true, 0, 0, 0);
                pickupMarkerOptions.SetSnippet(JsonConvert.SerializeObject(myInfosStart));
                Marker? pickupMarker = myMap.AddMarker(pickupMarkerOptions);

                //Destination marker options
                MarkerOptions destinationMarkerOptions = new MarkerOptions();
                destinationMarkerOptions.SetPosition(lastpoint);
                destinationMarkerOptions.SetTitle(Resources.GetString(Resource.String.MapDestination));
                Drawable? myMarkerDestination = Activity?.GetDrawable(Resource.Drawable.placemarker);
                Drawable? destIcon = Activity?.GetDrawable(Resource.Drawable.PlaceDestination);
                if (myMarkerDestination is not null)
                {
                    myMarkerDestination.SetTint(Color.DarkRed);
                    if (destIcon is not null)
                    {
                        var combinedBitmapDest = myNavigationFunctions.GetCombinedBitmap(myMarkerDestination, destIcon, new System.Drawing.Size(AppLayout.DpToPixel(48), AppLayout.DpToPixel(48)));
                        if (combinedBitmapDest is not null)
                        {
                            destinationMarkerOptions.SetIcon(BitmapDescriptorFactory.FromBitmap(combinedBitmapDest));
                        }
                    }
                }
                CustomMarkerPopupInfos myInfosDestination = new CustomMarkerPopupInfos("|routedestination|", "routedestination", destinationName, destinationAddress, line[line.Count - 1].Latitude, line[line.Count - 1].Longitude, "", true, 0, 0, 0);
                destinationMarkerOptions.SetSnippet(JsonConvert.SerializeObject(myInfosDestination));
                Marker? destinationMarker = myMap.AddMarker(destinationMarkerOptions);

                FollowMeSet(false);
                myMap.AnimateCamera(CameraUpdateFactory.NewLatLngBounds(bounds, 100));

                string routeText = UnitsService.FormatNavigationDistance(directionData.routes[0].legs[0].distance.value) + " - " + directionData.routes[0].legs[0].duration.text;
                CustomMarkerPopupInfos myInfos = new CustomMarkerPopupInfos("|routedescription|", "routedescription", destinationName, destinationAddress, lastpoint.Latitude, lastpoint.Longitude, routeText, true, 0, 0, 0);

                AddTextMarker(new LatLng(routeCenter.Latitude, routeCenter.Longitude), routeText, myInfos, 13);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }


                public Marker? AddTextMarker(LatLng location, string text, CustomMarkerPopupInfos popupInfos, int fontSize)
        {
            try
            {
                if (Activity is null) return null;

                int border = fontSize * 2;
                var textView = new TextView(Activity)
                {
                    Text = text,
                    TextSize = fontSize
                };

                var paintText = textView.Paint;
                var boundsText = new Rect();
                if (paintText is null) return null;
                paintText.GetTextBounds(text, 0, textView.Length(), boundsText);
                paintText.TextAlign = Paint.Align.Center;
                paintText.Color = Android.Graphics.Color.Black;

                Bitmap.Config? config = Bitmap.Config.Argb8888;
                if (config is null) return null;
                var bmpText = Bitmap.CreateBitmap(boundsText.Width() + border, boundsText.Height() + border, config);
                if (bmpText is null) return null;

                var clipPath = new Android.Graphics.Path();
                var rect = new RectF(0, 0, boundsText.Width() + border, boundsText.Height() + border);
                var dir = Android.Graphics.Path.Direction.Cw;
                if (dir is not null)
                {
                    clipPath.AddRoundRect(rect, border / 2, border / 2, dir);
                }

                var canvasText = new Canvas(bmpText);
                if (clipPath is not null)
                    canvasText.ClipPath(clipPath);
                if (AppLayout.AppStyle is not null)
                {
                    canvasText.DrawColor(AppLayout.AppStyle.ColorAccent);
                }
                canvasText.DrawText(text, canvasText.Width / 2, (canvasText.Height + border) / 2, paintText);

                MarkerOptions texttMarkerOptions = new MarkerOptions();
                texttMarkerOptions.SetPosition(new GmsLatLng(location.Latitude, location.Longitude));
                texttMarkerOptions.SetTitle(Resources?.GetString(Resource.String.MapDestination) ?? "");
                texttMarkerOptions.SetIcon(BitmapDescriptorFactory.FromBitmap(bmpText)).Anchor(0.5f, 1);
                texttMarkerOptions.SetSnippet(JsonConvert.SerializeObject(popupInfos));
                return myMap.AddMarker(texttMarkerOptions);
            }
            catch (Exception) { return null; }
        }

        private async void SearchPositionButtonClick(object? sender, EventArgs e)
        {
            try
            {
                if (Activity is null) return;

                if (NavigationServiceFactory.DataTier == PoiServiceTier.Premium)
                {
                    NavigationSettingsDialog.EnsurePlacesInitialized(Activity);
                    List<Place.Field> fields = new List<Place.Field>
                    {
                        Place.Field.Id,
                        Place.Field.DisplayName,
                        Place.Field.Location,
                        Place.Field.FormattedAddress
                    };
#pragma warning disable CS0618
                    Intent intent = new Autocomplete.IntentBuilder(AutocompleteActivityMode.Overlay, fields)
                        .Build(Activity);
#pragma warning restore CS0618
                    positionSearchLauncher?.Launch(intent);
                    return;
                }

                string hint = Activity.Resources?.GetString(Resource.String.MapSearch) ?? "Ort suchen";
                var selected = await LocationSearchHelper.ShowAsync(Activity, hint);
                if (selected is null) return;
                var (name, label, location) = selected.Value;
                SetPositionSearchMarker(location, "positionsearch", name, label);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        internal void SetPositionSearchMarker(LatLng position, string positionType, string positionName, string positionAddress, bool moveCamera = true)
        {
            try
            {
                RemoveMarkerOnMap();

                if (UseWebViewMap)
                {
                    var myInfos = new CustomMarkerPopupInfos("|positionsearch|", positionType, positionName, positionAddress, position.Latitude, position.Longitude, "", true, 0, 0, 0);
                    string snippet = EscapeJs(JsonConvert.SerializeObject(myInfos));
                    string lat = position.Latitude.ToString(CultureInfo.InvariantCulture);
                    string lng = position.Longitude.ToString(CultureInfo.InvariantCulture);
                    EvalJs($"addMarker({lat}, {lng}, '{EscapeJs(positionName)}', '#F44336', '{snippet}')");
                    if (moveCamera)
                    {
                        float zoom = (osmCameraZoom < 6f || osmCameraZoom > 16f) ? 11f : osmCameraZoom;
                        EvalJs($"moveToPosition({lat}, {lng}, {zoom.ToString(CultureInfo.InvariantCulture)})");
                        osmCameraCenter = position;
                        FollowMeSet(false);
                    }
                    return;
                }

                Drawable? myMarker = Activity?.GetDrawable(Resource.Drawable.FABMapPosition);
                if (myMarker is not null && AppLayout.AppStyle is not null)
                {
                    myMarker.SetTint(AppLayout.AppStyle.ColorAccent);
                }

                MarkerOptions destinationMarkerOptions = new MarkerOptions();
                destinationMarkerOptions.SetTitle(positionName);
                destinationMarkerOptions.SetPosition(new GmsLatLng(position.Latitude, position.Longitude));
                destinationMarkerOptions.SetIcon(BitmapDescriptorFactory.DefaultMarker(BitmapDescriptorFactory.HueRed));
                CustomMarkerPopupInfos myInfos2 = new CustomMarkerPopupInfos("|positionsearch|", positionType, positionName, positionAddress, position.Latitude, position.Longitude, "", true, 0, 0, 0);
                destinationMarkerOptions.SetSnippet(JsonConvert.SerializeObject(myInfos2));

                myMap.AddMarker(destinationMarkerOptions);

                if (moveCamera)
                {
                    CameraPosition.Builder builder = CameraPosition.InvokeBuilder();
                    builder.Target(new GmsLatLng(position.Latitude, position.Longitude));

                    if (myMap.CameraPosition.Zoom < 6 | myMap.CameraPosition.Zoom > 16)
                    {
                        builder.Zoom(11);
                    }
                    else
                    {
                        builder.Zoom(myMap.CameraPosition.Zoom);
                    }
                    builder.Bearing(myMap.CameraPosition.Bearing);
                    builder.Tilt(myMap.CameraPosition.Tilt);

                    CameraPosition cameraPosition = builder.Build();
                    CameraUpdate cameraUpdate = CameraUpdateFactory.NewCameraPosition(cameraPosition);
                    FollowMeSet(false);
                    myMap.AnimateCamera(cameraUpdate);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public bool BackButtonHandle()
        {
            try
            {
                return false;
            }
            catch (Exception) { return false; }
        }

        public bool SwitchTick()
        {
            try
            {
                return true;
            }
            catch (Exception) { return false; }
        }

        private int _visibilityRequestId;

        public void SetVisibleToUser(bool visible)
        {
            try
            {
                if (Activity != null && myView != null)
                {
                    int requestId = ++_visibilityRequestId;

                    // Beim schnellen Durchwischen feuert OnPageSelected bereits bei halber
                    // Wischstrecke. Die Aktivierung (WebView-Resume, Kompass, Layout) daher
                    // kurz verzögern und verwerfen, falls die Seite inzwischen verlassen wurde.
                    if (visible && !VisibleToUser)
                    {
                        new Handler(Looper.MainLooper!).PostDelayed(() =>
                        {
                            if (requestId == _visibilityRequestId)
                                ApplyVisibleToUser(true);
                        }, 250);
                        return;
                    }

                    ApplyVisibleToUser(visible);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private const int MapTouchBlockerDelayMs = 2000;
        private int mapTouchBlockerToken;

        // Map gestures are only enabled once the page has been shown for a while,
        // so a swipe across the page switches pages instead of moving the map.
        private void MapTouchBlockerStart(bool visible)
        {
            var blocker = myView?.FindViewById<View>(Resource.Id.viewNavigationMapTouchBlocker);
            if (blocker is null) return;
            int token = ++mapTouchBlockerToken;
            blocker.Visibility = ViewStates.Visible;
            if (!visible) return;
            blocker.PostDelayed(() =>
            {
                if (token == mapTouchBlockerToken && VisibleToUser)
                    blocker.Visibility = ViewStates.Gone;
            }, MapTouchBlockerDelayMs);
        }

        private void SetSwipeZoneWidth()
        {
            bool landscape = Resources.Configuration?.Orientation == Android.Content.Res.Orientation.Landscape;
            float density = Resources.DisplayMetrics?.Density ?? 1f;
            int width = (int)((landscape ? 64 : 24) * density);
            foreach (int id in new[] { Resource.Id.viewNavigationMapSwipeZoneStart, Resource.Id.viewNavigationMapSwipeZoneEnd })
            {
                var zone = myView.FindViewById<View>(id);
                if (zone?.LayoutParameters is null) continue;
                zone.LayoutParameters.Width = width;
                zone.RequestLayout();
            }
        }

        private void ApplyVisibleToUser(bool visible)
        {
            try
            {
                if (Activity != null && myView != null)
                {
                    bool wasVisible = VisibleToUser;
                    VisibleToUser = visible;
                    Activity.RunOnUiThread(() =>
                    {
                        try { if (visible != wasVisible || !visible) MapTouchBlockerStart(visible); }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                    Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            // Pause/resume the OSM WebView when this fragment becomes
                            // (in)visible in the ViewPager. ViewPager2 with
                            // FragmentStateAdapter keeps offscreen fragments in the
                            // RESUMED lifecycle state (so OnPause()/OnResume() do NOT
                            // fire on a page swap), which means without this hook the
                            // Chromium renderer keeps drawing forever in the background.
                            // That is the source of the endless logcat spam
                            //   setRequestedFrameRate frameRate=-4.0,
                            //   this=android.webkit.WebView{...} ... WebViewChromium.onDraw
                            // and ultimately of the native crash
                            //   FORTIFY: pthread_mutex_lock called on a destroyed mutex
                            // when the renderer outlives some piece of native state.
                            //
                            // WebView.OnPause() alone is NOT enough: it stops the JS
                            // timers / plugin animations for this instance but does
                            // NOT guarantee that Chromium stops issuing onDraw frames
                            // - as long as View.isShown() == true (which is the case
                            // for offscreen ViewPager2 pages: the View is still
                            // VISIBLE in its window, just not on the active page) the
                            // compositor keeps producing frames and SurfaceFlinger
                            // keeps logging "setRequestedFrameRate frameRate=-4.0".
                            // Setting Visibility = Invisible flips View.isShown() to
                            // false and Chromium stops drawing immediately. We also
                            // clear the requested-frame-rate hint so no more entries
                            // are posted for this instance until the page is shown
                            // again.
                            //
                            // PauseTimers/ResumeTimers are intentionally NOT called:
                            // they are process-global across all WebViews and can
                            // synchronously block the UI thread for several seconds
                            // on Samsung devices, freezing StatusTile and ViewPager.
                            // IDEMPOTENCY: SetVisibleToUser is called from
                            // CheckVisibleToUser every ~10 s for *every* fragment,
                            // also when the visibility state has not changed.
                            // Re-applying RequestedFrameRate / OnPause / OnResume /
                            // Visibility on every tick triggered a Surface
                            // revalidation on Samsung devices that cost several
                            // hundred ms and produced "Skipped 476 frames" / Davey!
                            // bursts. Apply the WebView state only when it
                            // actually changes.
                            if (UseWebViewMap && myOsmMap is not null && myOsmMap.Handle != IntPtr.Zero
                                && _mapVisibilityApplied != VisibleToUser)
                            {
                                if (VisibleToUser)
                                {
                                    try { myOsmMap.Visibility = ViewStates.Visible; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                    try { myOsmMap.OnResume(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                    EvalJs("if (typeof onShown === 'function') onShown();");
                                    try
                                    {
                                        if (Build.VERSION.SdkInt >= BuildVersionCodes.VanillaIceCream)
                                            myOsmMap.RequestedFrameRate = View.RequestedFrameRateCategoryNormal;
                                    }
                                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                }
                                else
                                {
                                    try
                                    {
                                        if (Build.VERSION.SdkInt >= BuildVersionCodes.VanillaIceCream)
                                            myOsmMap.RequestedFrameRate = View.RequestedFrameRateCategoryNoPreference;
                                    }
                                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                    try { myOsmMap.OnPause(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                    try { myOsmMap.Visibility = ViewStates.Invisible; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                }
                                _mapVisibilityApplied = VisibleToUser;
                            }

                            CompassStartStopMonitoring(VisibleToUser);

                            if (VisibleToUser)
                                SetLayout();

                            if (VisibleToUser && !wasVisible && searchButtonsInitilized && myDataAdapter != null)
                            {
                                myDataAdapter.EnsureItemsVisible();
                            }
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public bool SwitchRequest(bool reverse = false)
        {
            try
            {
                bool retVal = false;
                return retVal;
            }
            catch (Exception) { return false; }
        }
        public void TimerSwitchTick()
        {
            try
            {
                // For WebView maps (OSM/HERE) there is no native location callback like Google's
                // MyLocationChangeEventHandler - poll the GPS position every timer tick instead.
                if (UseWebViewMap && followMe && VisibleToUser)
                {
                    float bearing = OrientationNorth ? -1f : (CompassBearing > 0f ? CompassBearing : -1f);
                    MoveCameraToPosition(null as LatLng, bearing, false, true, MoveToMyPosition: true);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        // --- OSM map helper methods -----------------------------------------------

        private string GetWebViewStyleKey(int styleNum) =>
            NavigationServiceFactory.PoiTier == PoiServiceTier.Standard
                ? styleNum switch { 2 => "satellite", 3 => "reduced", 4 => "traffic", _ => "standard" }
                : styleNum switch { 3 => "voyager", 4 => "terrain", 5 => "light", _ => "standard" };

        private static string EscapeJs(string s) =>
            s.Replace("\\", "\\\\").Replace("'", "\\'").Replace("\n", "\\n").Replace("\r", "");

        private void EvalJs(string js)
        {
            try
            {
                if (myOsmMap is null || !osmMapReady) return;
                Activity?.RunOnUiThread(() => { try { myOsmMap.EvaluateJavascript(js, null); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); } });
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        internal void OsmMapInitialized()
        {
            osmMapReady = true;
            if (NavigationServiceFactory.PoiTier == PoiServiceTier.Standard)
            {
                string key = NavigationSettingsDialog.GetHereApiKey();
                if (key.Length > 0)
                    EvalJs($"setApiKey('{EscapeJs(key)}')");
            }
            SetMapStyle();
            var looper = Looper.MainLooper;
            if (looper is not null)
                (_mainHandler ?? new Handler(looper)).PostDelayed(delegate { try { MoveCameraToPosition(null as LatLng, -1f, true, true, true, true); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); } }, 1000);
        }

        internal void OsmOnCameraMove(double zoom, double lat, double lng)
        {
            osmCameraZoom = (float)zoom;
            osmCameraCenter = new LatLng(lat, lng);
            Activity?.RunOnUiThread(() =>
            {
                try
                {
                    var seekBar = myView?.FindViewById<SeekBar>(Resource.Id.NavigationMapSeekBarZoom);
                    if (seekBar is not null) seekBar.Progress = (int)(zoom * 100);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        internal void OsmOnUserDrag()
        {
            FollowMeSet(false);
            SetMapInUse();
        }

        internal void OsmOnMarkerClick(string snippet)
        {
            Activity?.RunOnUiThread(() =>
            {
                try
                {
                    if (Activity is null) return;
                    PlaceInfoWindow myPlaceInfo = new PlaceInfoWindow();
                    string travelMode = curTravelMode == "" ? mySettings.Get("NavigationMapDefaultTravelMode", "driving") : curTravelMode;
                    myPlaceInfo.ShowPlaceInfo(Activity, snippet, travelMode);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        private void InitializeActivityResultLaunchers()
        {
            try
            {
                routeLocationLauncher = RegisterForActivityResult(
                    new ActivityResultContracts.StartActivityForResult(),
                    new MapPlaceSelectionCallback(this, 0));

                positionSearchLauncher = RegisterForActivityResult(
                    new ActivityResultContracts.StartActivityForResult(),
                    new MapPlaceSelectionCallback(this, 1));
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private class MapPlaceSelectionCallback : Java.Lang.Object, IActivityResultCallback
        {
            private readonly NavigationMap parent;
            private readonly int searchType;

            public MapPlaceSelectionCallback(NavigationMap parent, int searchType)
            {
                this.parent = parent;
                this.searchType = searchType;
            }

            public void OnActivityResult(Java.Lang.Object? result)
            {
                try
                {
                    if (result is not ActivityResult activityResult)
                        return;

                    if (activityResult.ResultCode == -1 && activityResult.Data is not null)
                    {
#pragma warning disable CS0618
                        var place = Autocomplete.GetPlaceFromIntent(activityResult.Data);
#pragma warning restore CS0618

                        if (place?.Location is not null)
                        {
                            var placeLatLng = new LatLng(place.Location.Latitude, place.Location.Longitude);
                            if (searchType == 0)
                            {
                                parent.CalculateRoute(placeLatLng, place.DisplayName ?? "", place.FormattedAddress ?? "");
                            }
                            else
                            {
                                parent.SetPositionSearchMarker(placeLatLng, "positionsearch", place.DisplayName ?? "", place.FormattedAddress ?? "");
                            }
                        }
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
        }

        private static List<LatLng> DecodePolyline(string encoded)
        {
            var result = new List<LatLng>();
            int index = 0, lat = 0, lng = 0;
            while (index < encoded.Length)
            {
                int b, shift = 0, result2 = 0;
                do { if (index >= encoded.Length) return result; b = encoded[index++] - 63; result2 |= (b & 0x1f) << shift; shift += 5; } while (b >= 0x20);
                lat += (result2 & 1) != 0 ? ~(result2 >> 1) : (result2 >> 1);
                shift = 0; result2 = 0;
                do { if (index >= encoded.Length) return result; b = encoded[index++] - 63; result2 |= (b & 0x1f) << shift; shift += 5; } while (b >= 0x20);
                lng += (result2 & 1) != 0 ? ~(result2 >> 1) : (result2 >> 1);
                result.Add(new LatLng(lat / 1e5, lng / 1e5));
            }
            return result;
        }
    }

    /// <summary>Called from JavaScript via window.Android.* for the Free-tier OSM map.</summary>
    /// <summary>Called from JavaScript via window.Android.* for the Standard-tier HERE map.</summary>
    internal class HereMapJsBridge : Java.Lang.Object
    {
        private readonly NavigationMap parent;
        public HereMapJsBridge(NavigationMap parent) { this.parent = parent; }

        [Android.Webkit.JavascriptInterface] [Java.Interop.Export] public string getHereApiKey() =>
            NavigationSettingsDialog.GetHereApiKey();
        [Android.Webkit.JavascriptInterface] [Java.Interop.Export] public void onMapReady() => parent.OsmMapInitialized();
        [Android.Webkit.JavascriptInterface] [Java.Interop.Export] public void onCameraMove(double zoom, double lat, double lng) => parent.OsmOnCameraMove(zoom, lat, lng);
        [Android.Webkit.JavascriptInterface] [Java.Interop.Export] public void onUserDrag() => parent.OsmOnUserDrag();
        [Android.Webkit.JavascriptInterface] [Java.Interop.Export] public void onMapClick() { /* no-op */ }
        [Android.Webkit.JavascriptInterface] [Java.Interop.Export] public void onMarkerClick(string snippet) => parent.OsmOnMarkerClick(snippet);
    }

    internal class OsmMapJsBridge : Java.Lang.Object
    {
        private readonly NavigationMap parent;
        public OsmMapJsBridge(NavigationMap parent) { this.parent = parent; }

        [Android.Webkit.JavascriptInterface] [Java.Interop.Export] public void onMapReady() => parent.OsmMapInitialized();
        [Android.Webkit.JavascriptInterface] [Java.Interop.Export] public void onCameraMove(double zoom, double lat, double lng) => parent.OsmOnCameraMove(zoom, lat, lng);
        [Android.Webkit.JavascriptInterface] [Java.Interop.Export] public void onUserDrag() => parent.OsmOnUserDrag();
        [Android.Webkit.JavascriptInterface] [Java.Interop.Export] public void onMapClick() { /* no-op */ }
        [Android.Webkit.JavascriptInterface] [Java.Interop.Export] public void onMarkerClick(string snippet) => parent.OsmOnMarkerClick(snippet);
    }

            internal class CameraMoveCallback : Java.Lang.Object, global::Android.Gms.Maps.GoogleMap.ICancelableCallback
            {
                public void OnCancel() { OnFinishing(EventArgs.Empty); }
                public void OnFinish() { OnFinishing(EventArgs.Empty); }
                public event EventHandler? Finishing;
                protected virtual void OnFinishing(EventArgs e) { Finishing?.Invoke(this, e); }
            }
        }
