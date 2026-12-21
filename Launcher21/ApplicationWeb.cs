using Android.Animation;
using Android.Content.Res;
using Android.OS;
using Android.Views;
using Android.Webkit;
using AndroidX.ConstraintLayout.Widget;
using Google.Android.Material.FloatingActionButton;
using Launcher21.Helpers;
using Microsoft.Maui.Networking;
using System.Drawing;

namespace Launcher21;

public sealed class ApplicationWeb : AndroidX.Fragment.App.Fragment
{
    private const int UpdateIntervalMinutes = 180;
    private const int UpdateAfterLastUserActionMinutes = 180;
    private const int LayoutDelayMs = 500;
    private const int AnimationDurationMs = 500;
    private const int AnimationFadeOutMs = 1000;

    private const string ArgPageId        = "page_id";
    private const string ArgModuleId      = "module_id";
    private const string ArgPageStyle     = "page_style";
    private const string ArgPageModuleNum = "page_module_num";
    private const string ArgPageURL       = "page_url";
    private const string ArgIsSearchPage  = "is_search_page";
    private const string ArgFrameStyle    = "frame_style";

    public event EventHandler<string>? WebSitesReloadRequired;

    public string FragmentName { get; set; } = string.Empty;
    public SimpleStorage? mySettings { get; set; }

    private ModuleParentPageInfo _parentPage;
    private string _pageURL;
    private bool _isSearchPage;
    private AppLayout.AppModuleFrameStyle _viewFrameStyle;

    private View? _view;
    private Size _viewSize;
    private bool _viewIsDrawn;
    private bool _backButtonVisible;
    private bool _menuVisible;
    private bool _visibleToUser;
    private bool? _webViewVisibilityApplied;
    private DateTime _updateLastTime = DateTime.MinValue;
    private CustomWebViewClient? _webViewClient;  // cached — avoids a new allocation on every Reload
    private ViewGroup.LayoutParams? _unloadedWebViewLayoutParams;
    private int _unloadedWebViewIndex = -1;

    /// <summary>
    /// Parameterless constructor required by Android/Mono for Fragment recreation after process restore.
    /// Do not use directly — use <see cref="NewInstance"/> instead.
    /// </summary>
    public ApplicationWeb()
    {
        _parentPage     = new ModuleParentPageInfo(0, 0, 0, 0);
        _pageURL        = string.Empty;
        _isSearchPage   = false;
        _viewFrameStyle = AppLayout.AppModuleFrameStyle.single;
    }

    /// <summary>
    /// Factory method — stores all parameters in the Fragment's Arguments Bundle so that
    /// Android can restore the Fragment correctly after a process kill.
    /// </summary>
    public static ApplicationWeb NewInstance(
        ModuleParentPageInfo parentPage,
        string pageURL,
        bool isSearchPage,
        AppLayout.AppModuleFrameStyle frameStyle = AppLayout.AppModuleFrameStyle.single)
    {
        ArgumentNullException.ThrowIfNull(parentPage);
        var fragment = new ApplicationWeb();
        var args = new Bundle();
        args.PutInt   (ArgPageId,        parentPage.PageID);
        args.PutInt   (ArgModuleId,      parentPage.ModuleID);
        args.PutInt   (ArgPageStyle,     parentPage.PageStyle);
        args.PutInt   (ArgPageModuleNum, parentPage.PageModuleNum);
        args.PutString(ArgPageURL,       pageURL ?? string.Empty);
        args.PutBoolean(ArgIsSearchPage, isSearchPage);
        args.PutInt   (ArgFrameStyle,    (int)frameStyle);
        fragment.Arguments = args;
        return fragment;
    }

    [System.Obsolete("Use NewInstance() so parameters survive process-kill restoration.")]
    public ApplicationWeb(
        ModuleParentPageInfo parentPage,
        string pageURL,
        bool isSearchPage,
        AppLayout.AppModuleFrameStyle frameStyle = AppLayout.AppModuleFrameStyle.single)
    {
        _parentPage     = parentPage ?? throw new ArgumentNullException(nameof(parentPage));
        _pageURL        = pageURL ?? string.Empty;
        _isSearchPage   = isSearchPage;
        _viewFrameStyle = frameStyle;
    }

    public override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        // Restore from Bundle when Android recreates the Fragment after a process kill.
        if (Arguments is { } args)
        {
            var pageId        = args.GetInt(ArgPageId);
            var moduleId      = args.GetInt(ArgModuleId);
            var pageStyle     = args.GetInt(ArgPageStyle);
            var pageModuleNum = args.GetInt(ArgPageModuleNum);
            _parentPage       = new ModuleParentPageInfo(pageId, moduleId, pageStyle, pageModuleNum);
            _pageURL          = args.GetString(ArgPageURL)  ?? string.Empty;
            _isSearchPage     = args.GetBoolean(ArgIsSearchPage);
            _viewFrameStyle   = (AppLayout.AppModuleFrameStyle)args.GetInt(ArgFrameStyle);
        }

        _viewIsDrawn       = false;
        _updateLastTime    = DateTime.MinValue;
        _visibleToUser     = false;
        _backButtonVisible = false;
        _menuVisible       = false;

        BackgroundUnloader.Unload -= OnBackgroundUnload;
        BackgroundUnloader.Unload += OnBackgroundUnload;
    }

    // Long background idle / memory pressure: destroy the WebView so Chromium can shut
    // down its renderer process. EnsureWebView() re-creates it on the next resume.
    private void OnBackgroundUnload(object? sender, EventArgs e)
    {
        bool removed = false;
        try
        {
            var webView = _view?.FindViewById<WebView>(Resource.Id.webViewWeb);
            if (webView is not null && webView.Handle != IntPtr.Zero && webView.Parent is ViewGroup parent)
            {
                _unloadedWebViewIndex = parent.IndexOfChild(webView);
                _unloadedWebViewLayoutParams = webView.LayoutParameters;
                webView.Touch -= WebViewTouchHandler;
                webView.StopLoading();
                webView.SetWebViewClient(new WebViewClient());
                webView.LoadUrl("about:blank");
                webView.OnPause();
                webView.ClearHistory();
                webView.RemoveAllViews();
                parent.RemoveView(webView);
                webView.Destroy();
                _webViewVisibilityApplied = null;
                _updateLastTime = DateTime.MinValue;
                removed = true;
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        CrashLogger.Heartbeat($"BackgroundUnloader.ApplicationWeb module={_parentPage.ModuleID} removed={removed}");
    }

    private void EnsureWebView()
    {
        if (_unloadedWebViewLayoutParams is null || Activity is null || _view is not ViewGroup root) return;
        try
        {
            var webView = new WebView(Activity)
            {
                Id = Resource.Id.webViewWeb,
                LayoutParameters = _unloadedWebViewLayoutParams,
                Visibility = ViewStates.Invisible
            };
            int index = _unloadedWebViewIndex >= 0 && _unloadedWebViewIndex <= root.ChildCount ? _unloadedWebViewIndex : 0;
            root.AddView(webView, index);
            ConfigureWebView(webView);
            _webViewVisibilityApplied = false;
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        _unloadedWebViewLayoutParams = null;
        _unloadedWebViewIndex = -1;
    }

    public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
    {
        try
        {
            _view = inflater.Inflate(Resource.Layout.ApplicationWeb, null);
            _unloadedWebViewLayoutParams = null;
            _unloadedWebViewIndex = -1;
            if (_view?.ViewTreeObserver is { } observer)
            {
                _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
                _view.AddGlobalLayout(ViewTreeObserver_GlobalLayout);
            }

            Init();
            return _view;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public override void OnDestroyView()
    {
        try
        {
            UnsubscribeEvents();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

        // The Android WebView keeps native render resources (Chromium HWUI shaders,
        // bitmaps, network callbacks) alive until Destroy() is explicitly called.
        // If the Fragment's view is torn down while the WebView is still attached,
        // the HWUI render thread may keep using a destroyed mutex and the process
        // is killed with:
        //   F/libc: FORTIFY: pthread_mutex_lock called on a destroyed mutex
        //   ... in tid hwuiTask1
        // Stopping loading, clearing the client, removing the view from its parent
        // and calling Destroy() releases all those resources synchronously.
        try
        {
            var webView = _view?.FindViewById<WebView>(Resource.Id.webViewWeb);
            if (webView is not null && webView.Handle != IntPtr.Zero)
            {
                webView.StopLoading();
                webView.LoadUrl("about:blank");
                webView.OnPause();
                webView.ClearHistory();
                webView.RemoveAllViews();
                webView.SetWebViewClient(new WebViewClient());
                (webView.Parent as ViewGroup)?.RemoveView(webView);
                webView.Destroy();
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

        _view = null;
        base.OnDestroyView();
    }

    public override void OnPause()
    {
        try
        {
            var webView = _view?.FindViewById<WebView>(Resource.Id.webViewWeb);
            if (webView is not null && webView.Handle != IntPtr.Zero)
            {
                try
                {
                    if (Build.VERSION.SdkInt >= BuildVersionCodes.VanillaIceCream)
                        webView.RequestedFrameRate = View.RequestedFrameRateCategoryNoPreference;
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { webView.OnPause(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { webView.Visibility = ViewStates.Invisible; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                _webViewVisibilityApplied = null; // reset so SetVisibleToUser re-applies on next call
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        base.OnPause();
    }

    public override void OnResume()
    {
        try
        {
            base.OnResume();
            EnsureWebView();
            var webView = _view?.FindViewById<WebView>(Resource.Id.webViewWeb);
            if (webView is not null && webView.Handle != IntPtr.Zero)
            {
                if (_visibleToUser)
                {
                    try { webView.OnResume(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    try { webView.Visibility = ViewStates.Visible; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    try
                    {
                        if (Build.VERSION.SdkInt >= BuildVersionCodes.VanillaIceCream)
                            webView.RequestedFrameRate = View.RequestedFrameRateCategoryNormal;
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    _webViewVisibilityApplied = true;
                }
                else
                {
                    // Keep the WebView paused/invisible as OnPause() left it.
                    // Do NOT call OnResume() for offscreen fragments — that would
                    // restart the Chromium renderer unnecessarily. SetVisibleToUser(true)
                    // will call OnResume() when the page is actually shown.
                    // Only reset _webViewVisibilityApplied if it wasn't already false,
                    // to avoid overwriting a SetVisibleToUser(true) that ran before OnResume.
                    if (_webViewVisibilityApplied != false)
                    {
                        try { webView.OnPause(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        try { webView.Visibility = ViewStates.Invisible; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        _webViewVisibilityApplied = false;
                    }
                }
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    public override void OnDestroy()
    {
        // UnsubscribeEvents() is already called in OnDestroyView() where _view is still
        // valid. By the time OnDestroy runs, _view is null so a second call is a no-op.
        BackgroundUnloader.Unload -= OnBackgroundUnload;
        base.OnDestroy();
    }

    private void UnsubscribeEvents()
    {
        if (_view is null || _view.Handle == IntPtr.Zero) return;

        try
        {
            if (_view.ViewTreeObserver is { } observer)
            {
                _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
            }

            UnsubscribeButton(_view.FindViewById<FloatingActionButton>(Resource.Id.fabApplicationWebReload), ButtonReloadClick);
            UnsubscribeButton(_view.FindViewById<FloatingActionButton>(Resource.Id.fabApplicationWebBack), ButtonBackClick);
            UnsubscribeButton(_view.FindViewById<FloatingActionButton>(Resource.Id.fabApplicationWebMenu), ButtonMenuClick);
            UnsubscribeButton(_view.FindViewById<FloatingActionButton>(Resource.Id.fabApplicationWebAdd), ButtonAddClick);
            UnsubscribeButton(_view.FindViewById<FloatingActionButton>(Resource.Id.fabApplicationWebRemove), ButtonRemoveClick);

            var webView = _view.FindViewById<WebView>(Resource.Id.webViewWeb);
            if (webView is not null)
                webView.Touch -= WebViewTouchHandler;
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private static void UnsubscribeButton(FloatingActionButton? button, EventHandler handler)
    {
        if (button is not null)
        {
            button.Click -= handler;
        }
    }

    public override void OnConfigurationChanged(Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        
        if (!AppLayout.VideoShowingFullScreen)
        {
            _viewSize = new Size(0, 0); // Force reload in ViewTreeObserver_GlobalLayout
        }
    }

    private void ViewTreeObserver_GlobalLayout(object? sender, EventArgs e)
    {
        if (_view is null || _view.Handle == IntPtr.Zero) return;

        if (!_viewIsDrawn)
        {
            _viewIsDrawn = true;
            _viewSize = new Size(_view.Width, _view.Height);
            SetLayout();
        }
        else if (_viewSize.Width != _view.Width || _viewSize.Height != _view.Height)
        {
            if (!AppLayout.VideoShowingFullScreen)
            {
                _viewSize = new Size(_view.Width, _view.Height);
                SetLayout();
            }
        }
    }

    private void Init()
    {
        if (_view is null) return;

        try
        {
            mySettings ??= new SimpleStorage($"SettingsApplications{_parentPage.ModuleID}");

            var webView = _view.FindViewById<WebView>(Resource.Id.webViewWeb);
            if (webView is not null)
            {
                ConfigureWebView(webView);
            }

            SubscribeToButtonEvents();
            InitMainMenu();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private static void ConfigureWebView(WebView webView)
    {
        var settings = webView.Settings;
        settings.JavaScriptEnabled = true;
        settings.LoadsImagesAutomatically = true;
        settings.LoadWithOverviewMode = true;
        settings.UseWideViewPort = true;
        settings.SetSupportZoom(true);
        settings.BuiltInZoomControls = true;
        settings.DisplayZoomControls = false;

        webView.ScrollBarStyle = ScrollbarStyles.InsideInset;
        webView.SetInitialScale(1);

        webView.Touch -= WebViewTouchHandler;
        webView.Touch += WebViewTouchHandler;
    }

    private static void WebViewTouchHandler(object? sender, View.TouchEventArgs e)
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

    private void SubscribeToButtonEvents()
    {
        if (_view is null) return;

        SubscribeButton(_view.FindViewById<FloatingActionButton>(Resource.Id.fabApplicationWebReload), ButtonReloadClick);
        SubscribeButton(_view.FindViewById<FloatingActionButton>(Resource.Id.fabApplicationWebBack), ButtonBackClick);
    }

    private void InitMainMenu()
    {
        if (_view is null) return;

        SubscribeButton(_view.FindViewById<FloatingActionButton>(Resource.Id.fabApplicationWebMenu), ButtonMenuClick);
        SubscribeButton(_view.FindViewById<FloatingActionButton>(Resource.Id.fabApplicationWebAdd), ButtonAddClick);
        SubscribeButton(_view.FindViewById<FloatingActionButton>(Resource.Id.fabApplicationWebRemove), ButtonRemoveClick);
    }

    private static void SubscribeButton(FloatingActionButton? button, EventHandler handler)
    {
        if (button is not null)
        {
            button.Click -= handler;
            button.Click += handler;
        }
    }

    private void ButtonReloadClick(object? sender, EventArgs args) => Reload();
    private void ButtonBackClick(object? sender, EventArgs args) => Back();
    private void ButtonAddClick(object? sender, EventArgs args) => WebSiteAdd();
    private void ButtonRemoveClick(object? sender, EventArgs args) => WebSiteRemove();
    private void ButtonMenuClick(object? sender, EventArgs args) => MenuShow(!_menuVisible);

    private void SetLayoutSmooth()
    {
        try
        {
            _view?.PostDelayed(() =>
            {
                try { SetLayout(); }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }, LayoutDelayMs);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private void SetLayout()
    {
        if (_view is null) return;

        try
        {
            var moduleLayout = new ModuleLayout();
            var viewInnerMargin = moduleLayout.GetModuleMargins(_parentPage.PageStyle, _parentPage.PageModuleNum);

            var webView = _view.FindViewById<WebView>(Resource.Id.webViewWeb);
            if (webView is not null)
            {
                moduleLayout.SetModuleLayout(webView, _viewFrameStyle, viewInnerMargin);

                // Padding does not work as expected with WebView -> work with margin additionally
                if (_viewFrameStyle != AppLayout.AppModuleFrameStyle.none && AppLayout.AppStyle?.ModuleShadow == true)
                {
                    int padding = AppLayout.AppStyle.ModulePadding / 2;
                    if (webView.LayoutParameters is ConstraintLayout.LayoutParams clp)
                    {
                        clp.TopMargin += padding;
                        clp.BottomMargin += padding;
                        clp.LeftMargin += padding;
                        clp.RightMargin += padding;
                        webView.LayoutParameters = clp;
                    }
                }
            }

            var constraintLayout = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutApplicationsWeb);
            if (constraintLayout is not null)
            {
                AppLayout.AppLayoutApply(constraintLayout);
            }
            SetSwipeZoneWidth();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private const int WebTouchBlockerDelayMs = 2000;
    private int _webTouchBlockerToken;

    // Website gestures are only enabled once the page has been shown for a while,
    // so a swipe across the page switches pages instead of scrolling the website.
    private void WebTouchBlockerStart(bool visible)
    {
        var blocker = _view?.FindViewById<View>(Resource.Id.viewApplicationWebTouchBlocker);
        if (blocker is null) return;
        int token = ++_webTouchBlockerToken;
        blocker.Visibility = ViewStates.Visible;
        if (!visible) return;
        blocker.PostDelayed(() =>
        {
            if (token == _webTouchBlockerToken && _visibleToUser)
                blocker.Visibility = ViewStates.Gone;
        }, WebTouchBlockerDelayMs);
    }

    private void SetSwipeZoneWidth()
    {
        if (_view is null) return;
        bool landscape = Resources.Configuration?.Orientation == Android.Content.Res.Orientation.Landscape;
        int width = AppLayout.DpToPixel(landscape ? 64 : 24);
        foreach (int id in new[] { Resource.Id.viewApplicationWebSwipeZoneStart, Resource.Id.viewApplicationWebSwipeZoneEnd })
        {
            var zone = _view.FindViewById<View>(id);
            if (zone?.LayoutParameters is null || zone.LayoutParameters.Width == width) continue;
            zone.LayoutParameters.Width = width;
            zone.RequestLayout();
        }
    }

    private void InitData()
    {
        if (string.IsNullOrEmpty(_pageURL) || Activity is null || _view is null || !_visibleToUser)
            return;

        Activity.RunOnUiThread(() =>
        {
            try
            {
                if (Connectivity.NetworkAccess != NetworkAccess.Internet)
                    return;

                var webView = _view?.FindViewById<WebView>(Resource.Id.webViewWeb);
                if (webView is null)
                    return;

                var webViewClient = _webViewClient ??= new CustomWebViewClient();
                webViewClient.Navigated -= WebClientNavigated;
                webViewClient.Navigated += WebClientNavigated;
                
                webView.SetWebViewClient(webViewClient);
                webView.LoadUrl(_pageURL);
                _updateLastTime = DateTime.Now;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        });
    }

    public bool BackButtonHandle()
    {
        if (_view is null) return false;

        try
        {
            var webView = _view.FindViewById<WebView>(Resource.Id.webViewWeb);
            if (webView?.CanGoBack() == true)
            {
                webView.GoBack();
                return true;
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

        return false;
    }

    private void WebClientNavigated(object? sender, string newURL)
    {
        if (_view is null) return;

        try
        {
            MenuShow(false);
            
            var webView = _view.FindViewById<WebView>(Resource.Id.webViewWeb);
            var backButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabApplicationWebBack);
            
            if (webView is null || backButton is null) return;

            bool shouldShowBack = webView.CanGoBack() && _pageURL != newURL;
            
            if (shouldShowBack && !_backButtonVisible)
            {
                _backButtonVisible = true;
                AnimateButtonFade(backButton, fadeIn: true, durationMs: AnimationDurationMs);
            }
            else if (!shouldShowBack && _backButtonVisible)
            {
                _backButtonVisible = false;
                AnimateButtonFade(backButton, fadeIn: false, durationMs: AnimationFadeOutMs);
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private static void AnimateButtonFade(View button, bool fadeIn, int durationMs)
    {
        using var animation = ObjectAnimator.OfFloat(button, "alpha", fadeIn ? 1.0f : 0f);
        animation?.SetDuration(durationMs);
        animation?.Start();
    }

    public bool SwitchRequest(bool reverse = false) => false;
    public bool SwitchTick(bool reverse = false) => false;

    private void Back()
    {
        if (_view is null) return;

        try
        {
            _view.FindViewById<WebView>(Resource.Id.webViewWeb)?.GoBack();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    public void Reload()
    {
        if (_view is null || !_visibleToUser)
            return;

        InitData();
    }

    public void Redraw(bool settingsChange = false)
    {
        if (_view is null) return;

        if (settingsChange)
        {
            _updateLastTime = DateTime.MinValue;
            Init();
        }
        
        SetLayout();
    }

    public void SetVisibleToUser(bool visible)
    {
        if (Activity is null || _view is null) return;

        // _visibleToUser is set INSIDE RunOnUiThread so that the lambda always
        // reads the value that matches the enqueued call. Setting it outside would
        // cause a race condition: two rapid calls (true then false) would make both
        // lambdas see the last-set value (false), so the first lambda would never
        // resume the WebView even though it was supposed to show it.
        Activity.RunOnUiThread(() =>
        {
            bool wasVisible = _visibleToUser;
            _visibleToUser = visible;
            EnsureWebView();
            try { if (visible != wasVisible || !visible) WebTouchBlockerStart(visible); }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            // Pause/resume Chromium when this Web fragment becomes (in)visible
            // in the ViewPager. Without this the WebView keeps drawing at full
            // frame rate in the background (logcat shows endless
            //   setRequestedFrameRate frameRate=-4.0, this=android.webkit.WebView{...}
            //   ... WebViewChromium.onDraw:19
            // for one and the same WebView instance) and eventually the process
            // dies with native heap corruption:
            //   Scudo ERROR: invalid chunk state when deallocating address ...
            //   FORTIFY: pthread_mutex_lock called on a destroyed mutex (...)
            //
            // WebView.OnPause() alone is NOT enough: ViewPager2 with
            // FragmentStateAdapter keeps offscreen fragments in the RESUMED
            // lifecycle state, so the WebView's View.isShown() stays true and
            // Chromium keeps issuing onDraw frames. Setting Visibility = Invisible
            // flips isShown() to false so the compositor stops drawing.
            // Clearing RequestedFrameRate (API 35+) suppresses the frame-rate
            // hint that produces the I/View setRequestedFrameRate logspam.
            //
            // PauseTimers/ResumeTimers are intentionally NOT called: they are
            // process-global across ALL WebViews in this process (would also
            // affect the NavigationMap WebView and the InfoNews dialog) and
            // synchronise with the Chromium renderer thread, which can block
            // the UI thread for several seconds on Samsung One UI devices.
            //
            // IDEMPOTENCY: SetVisibleToUser is called from CheckVisibleToUser
            // every ~10 s for *every* fragment, also when the visibility state
            // has not changed. Re-applying RequestedFrameRate / OnPause / OnResume
            // / Visibility on every tick triggered a Surface revalidation on
            // Samsung devices that cost ~370 ms and produced "Skipped 45 frames"
            // bursts. Apply the WebView state only when it actually changes.
            try
            {
                if (_webViewVisibilityApplied != _visibleToUser)
                {
                    var webView = _view?.FindViewById<WebView>(Resource.Id.webViewWeb);
                    if (webView is not null && webView.Handle != IntPtr.Zero)
                    {
                        if (_visibleToUser)
                        {
                            try { webView.Visibility = ViewStates.Visible; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                            try { webView.OnResume(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                            try
                            {
                                if (Build.VERSION.SdkInt >= BuildVersionCodes.VanillaIceCream)
                                    webView.RequestedFrameRate = View.RequestedFrameRateCategoryNormal;
                            }
                            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        }
                        else
                        {
                            try
                            {
                                if (Build.VERSION.SdkInt >= BuildVersionCodes.VanillaIceCream)
                                    webView.RequestedFrameRate = View.RequestedFrameRateCategoryNoPreference;
                            }
                            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                            try { webView.OnPause(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                            try { webView.Visibility = ViewStates.Invisible; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        }
                        _webViewVisibilityApplied = _visibleToUser;
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            if (_visibleToUser)
                SetLayout();

            if (_visibleToUser && _updateLastTime.AddMinutes(UpdateIntervalMinutes) < DateTime.Now)
            {
                InitData();
            }
        });
    }

    private async void WebSiteAdd()
    {
        if (_view is null || Activity is null) return;

        try
        {
            var webAlbum = new WebAlbum(_parentPage.ModuleID);
            var webView = _view.FindViewById<WebView>(Resource.Id.webViewWeb);

            if (webView is null || string.IsNullOrEmpty(webView.Url))
                return;

            string currentUrl = webView.Url;

            if (webAlbum.CheckWebSiteExists(currentUrl))
                return;

            var dialogs = new Dialogs(Activity);
            string? title = await dialogs.InputBox(
                Resources?.GetString(Resource.String.WebsiteAddMessage) ?? "Add Website",
                Resources?.GetString(Resource.String.MsgWebsiteName) ?? "Website Name",
                webView.Title ?? "",
                Resources?.GetString(Resource.String.OK) ?? "OK",
                Resources?.GetString(Resource.String.Cancel) ?? "Cancel");

            // Fragment may have been destroyed while the dialog was open.
            if (Activity is null || _view is null) return;

            if (!string.IsNullOrEmpty(title))
            {
                webAlbum.AddWebSite(title, currentUrl);
                WebSitesReloadRequired?.Invoke(this, title);
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private async void WebSiteRemove()
    {
        if (Activity is null || Resources is null) return;

        try
        {
            var dialogs = new Dialogs(Activity);
            
            string websitesTitle = Resources.GetString(Resource.String.Websites) ?? "Websites";
            string removeQuestion = Resources.GetString(Resource.String.WebsiteRemoveQuestion) ?? "Remove website?";
            string yesText = Resources.GetString(Resource.String.Yes) ?? "Yes";
            string noText = Resources.GetString(Resource.String.No) ?? "No";

            string? answer = await dialogs.QuestionBox(websitesTitle, removeQuestion, yesText, noText);

            // Fragment may have been destroyed while the dialog was open.
            if (Activity is null || _view is null) return;

            if (answer == yesText)
            {
                var webAlbum = new WebAlbum(_parentPage.ModuleID);
                webAlbum.RemoveWebSite(_pageURL);
                WebSitesReloadRequired?.Invoke(this, string.Empty);
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    public void TimerSwitchTick()
    {
        if (Activity is null || _view is null || !_visibleToUser) return;

        // Evaluate timestamps outside RunOnUiThread — these are pure reads and
        // do not need to be on the UI thread. Avoids an unnecessary thread-hop
        // when no reload is required (the common case).
        bool shouldUpdate =
            AppLayout.UserLastAction.AddMinutes(UpdateAfterLastUserActionMinutes) < DateTime.Now &&
            _updateLastTime.AddMinutes(UpdateIntervalMinutes) < DateTime.Now;

        if (shouldUpdate)
        {
            Activity.RunOnUiThread(Reload);
        }
    }

    private void MenuShow(bool show)
    {
        if (_view is null) return;

        try
        {
            _menuVisible = show;

            var button1 = _view.FindViewById<FloatingActionButton>(Resource.Id.fabApplicationWebReload);
            var button2 = _view.FindViewById<FloatingActionButton>(Resource.Id.fabApplicationWebAdd);
            var button3 = _view.FindViewById<FloatingActionButton>(Resource.Id.fabApplicationWebRemove);

            if (button1 is null || button2 is null || button3 is null)
                return;

            if (show)
            {
                ShowMenuButtons(button1, button2, button3);
            }
            else
            {
                HideMenuButtons(button1, button2, button3);
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private void ShowMenuButtons(FloatingActionButton button1, FloatingActionButton button2, FloatingActionButton button3)
    {
        int buttonCount = 1;
        float buttonSize = AppLayout.AppStyle?.FAButtonSize ?? 56f;
        float moveDistance = buttonSize * 1.25f * -1;

        button1.Visibility = ViewStates.Visible;
        button1.Animate()?.TranslationY(moveDistance * buttonCount);
        Launcher21.Controls.FabMenuLabels.Show(button1, button1.Context?.GetString(Resource.String.FabLabelReload), moveDistance * buttonCount);
        buttonCount++;

        if (_backButtonVisible)
        {
            button2.Visibility = ViewStates.Visible;
            button2.Animate()?.TranslationY(moveDistance * buttonCount);
            Launcher21.Controls.FabMenuLabels.Show(button2, button2.Context?.GetString(Resource.String.FabLabelAddBookmark), moveDistance * buttonCount);
        }
        else if (!_isSearchPage)
        {
            button3.Visibility = ViewStates.Visible;
            button3.Animate()?.TranslationY(moveDistance * buttonCount);
            Launcher21.Controls.FabMenuLabels.Show(button3, button3.Context?.GetString(Resource.String.FabLabelRemoveBookmark), moveDistance * buttonCount);
        }
    }

    private void HideMenuButtons(FloatingActionButton button1, FloatingActionButton button2, FloatingActionButton button3)
    {
        try
        {
            button1.Animate()?.TranslationY(0);
            button2.Animate()?.TranslationY(0);
            button3.Animate()?.TranslationY(0);
            Launcher21.Controls.FabMenuLabels.Hide(button1);
            Launcher21.Controls.FabMenuLabels.Hide(button2);
            Launcher21.Controls.FabMenuLabels.Hide(button3);

            button1.PostDelayed(() =>
            {
                try
                {
                    // Guard: views may have been destroyed during the animation delay.
                    if (button1.Handle == IntPtr.Zero) return;
                    button1.Visibility = ViewStates.Gone;
                    button2.Visibility = ViewStates.Gone;
                    button3.Visibility = ViewStates.Gone;
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }, AnimationDurationMs);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }
}

/// <summary>
/// WebViewClient for read-only previews — blocks all link navigation to prevent external browser.
/// </summary>
public sealed class PreviewWebViewClient : WebViewClient
{
    public override bool ShouldOverrideUrlLoading(WebView? view, Android.Webkit.IWebResourceRequest? request)
        => true; // block all navigation
}

/// <summary>
/// Single reusable WebView for popup dialogs (News, device web UIs, websites).
/// Creating a new WebView per popup lets Chromium's native heap grow with every
/// open, even after Destroy(). Reusing one instance keeps it stable.
/// </summary>
public static class SharedPopupWebView
{
    private static WebView? _webView;
    private static Android.Content.MutableContextWrapper? _contextWrapper;

    public static WebView Acquire(Android.Content.Context context, ViewGroup host)
    {
        if (_webView is null || _webView.Handle == IntPtr.Zero || _contextWrapper is null)
        {
            _contextWrapper = new Android.Content.MutableContextWrapper(context);
            _webView = new WebView(_contextWrapper);
        }
        else
        {
            _contextWrapper.SetBaseContext(context);
        }

        try { (_webView.Parent as ViewGroup)?.RemoveView(_webView); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        try { _webView.OnResume(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        try { _webView.ResumeTimers(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        host.AddView(_webView, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        return _webView;
    }

    public static void Release(WebView? webView)
    {
        if (webView is null || webView.Handle == IntPtr.Zero) return;
        try { webView.StopLoading(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        try { webView.SetWebViewClient(new WebViewClient()); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        try { webView.LoadUrl("about:blank"); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        try { webView.ClearHistory(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        try { webView.OnPause(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        try { (webView.Parent as ViewGroup)?.RemoveView(webView); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        if (_contextWrapper is not null && Android.App.Application.Context is not null)
            _contextWrapper.SetBaseContext(Android.App.Application.Context);
    }

    /// <summary>
    /// Destroys the cached instance when no popup currently uses it, so Chromium can
    /// shut down the renderer process. Returns a short state for logging.
    /// </summary>
    public static string DestroyIfIdle()
    {
        var wv = _webView;
        if (wv is null || wv.Handle == IntPtr.Zero) return "none";
        if (wv.Parent is not null) return "inUse";
        try { wv.Destroy(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        _webView = null;
        _contextWrapper = null;
        return "destroyed";
    }
}

public static class WebViewCleanup
{
    /// <summary>
    /// Releases a WebView's native Chromium resources in a safe order.
    /// </summary>
    public static void Teardown(WebView? webView)
    {
        if (webView is null || webView.Handle == IntPtr.Zero) return;
        try { webView.StopLoading(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        try { webView.LoadUrl("about:blank"); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        try { webView.OnPause(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        try { webView.ClearHistory(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        try { webView.RemoveAllViews(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        try { webView.SetWebViewClient(new WebViewClient()); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        try { (webView.Parent as ViewGroup)?.RemoveView(webView); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        try { webView.Destroy(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }
}

public sealed class CustomWebViewClient : WebViewClient
{
    public event EventHandler<string>? Navigated;

    public override void OnPageFinished(WebView? view, string? url)
    {
        try
        {
            base.OnPageFinished(view, url);
            
            if (!string.IsNullOrEmpty(url))
            {
                Navigated?.Invoke(this, url);
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }
}
