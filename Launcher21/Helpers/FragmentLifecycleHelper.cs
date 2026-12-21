using Android.OS;
using Android.Views;
using AndroidX.ViewPager2.Widget;
using Google.Android.Material.Tabs;
using System.Drawing;

namespace Launcher21.Helpers;

/// <summary>
/// Helper class to manage common Fragment lifecycle patterns.
/// Reduces code duplication across Media, Navigation, Home, Application, and Devices fragments.
/// </summary>
public sealed class FragmentLifecycleHelper : IDisposable
{
    private readonly AndroidX.Fragment.App.Fragment _fragment;
    private readonly string _fragmentName;
    private View? _view;
    private Size _viewSize;
    private Handler? _mainHandler;
    private bool _viewIsDrawn;
    private bool _isDisposed;
    
    // ? FIX: Store the event handler as a field so it can be properly unsubscribed
    private EventHandler? _globalLayoutHandler;

    public event EventHandler? LayoutChanged;
    public event EventHandler<int>? PageSelected;

    public bool IsViewDrawn => _viewIsDrawn;
    public Size ViewSize => _viewSize;
    public View? View => _view;

    public FragmentLifecycleHelper(AndroidX.Fragment.App.Fragment fragment, string fragmentName)
    {
        _fragment = fragment ?? throw new ArgumentNullException(nameof(fragment));
        _fragmentName = fragmentName;
        InitializeMainHandler();
    }

    private void InitializeMainHandler()
    {
        if (Looper.MainLooper is not null)
        {
            _mainHandler = new Handler(Looper.MainLooper);
        }
    }

    /// <summary>
    /// Attaches ViewTreeObserver to a view for layout tracking.
    /// </summary>
    public void AttachViewTreeObserver(View view, Action<Size>? onFirstLayout = null, Action<Size>? onLayoutChanged = null)
    {
        if (_isDisposed)
        {
            LogWarning("AttachViewTreeObserver called on disposed helper");
            return;
        }

        // ? FIX: Detach previous handler if exists
        DetachViewTreeObserver();

        // A new view instance (e.g. after ViewPager2 destroyed and re-created the page)
        // must run onFirstLayout again, otherwise its content is never built.
        if (!ReferenceEquals(_view, view))
        {
            _viewIsDrawn = false;
            _viewSize = new Size(0, 0);
        }

        _view = view;
        
        if (_view?.ViewTreeObserver is null) return;

        // ? FIX: Create and store handler as field so it can be properly unsubscribed
        _globalLayoutHandler = (sender, e) =>
        {
            if (_view is null || _isDisposed) return;

            try
            {
                var currentSize = new Size(_view.Width, _view.Height);

                if (!_viewIsDrawn)
                {
                    _viewIsDrawn = true;
                    _viewSize = currentSize;
                    onFirstLayout?.Invoke(currentSize);
                    LayoutChanged?.Invoke(this, EventArgs.Empty);
                }
                else if (ShouldUpdateLayout(currentSize))
                {
                    _viewSize = currentSize;
                    onLayoutChanged?.Invoke(currentSize);
                    LayoutChanged?.Invoke(this, EventArgs.Empty);
                }
            }
            catch (Exception ex)
            {
                LogError("ViewTreeObserver_GlobalLayout", ex);
            }
        };
        
        _view.AddGlobalLayout(_globalLayoutHandler);
    }

    /// <summary>
    /// Detaches ViewTreeObserver from the view.
    /// </summary>
    public void DetachViewTreeObserver()
    {
        // ? FIX: Use the stored handler field for proper unsubscription
        if (_view?.ViewTreeObserver is not null && _globalLayoutHandler is not null)
        {
            try
            {
                _view.RemoveGlobalLayout(_globalLayoutHandler);
            }
            catch (Exception ex)
            {
                LogError("DetachViewTreeObserver", ex);
            }
        }
        _globalLayoutHandler = null;
    }

    private bool ShouldUpdateLayout(Size newSize) =>
        !AppLayout.VideoShowingFullScreen &&
        (newSize.Width != _viewSize.Width || newSize.Height != _viewSize.Height);

    /// <summary>
    /// Sets up a ViewPager2 with TabLayout integration.
    /// </summary>
    public void SetupViewPagerWithTabs(
        ViewPager2 viewPager,
        TabLayout tabLayout,
        ViewPagerPageAdapter adapter,
        List<TabLayoutItem> tabItems,
        bool showTabs,
        Action<int>? onPageSelected = null)
    {
        if (_isDisposed) return;

        try
        {
            viewPager.Adapter = adapter;
            ViewPagerTouchGuard.Attach(viewPager);

            if (showTabs && tabItems.Count > 0)
            {
                new TabLayoutMediator(tabLayout, viewPager, true, true,
                    new TabLayoutConfigurationStrategy(tabItems)).Attach();
                tabLayout.Visibility = ViewStates.Visible;
            }
            else
            {
                tabLayout.Visibility = ViewStates.Gone;
            }

            TabHint.Attach(viewPager, tabItems);

            var pageChangeCallback = new ViewPagerPageChangeCallBack(tabItems.Count);
            pageChangeCallback.PageSelected -= OnPageSelected;
            pageChangeCallback.PageSelected += OnPageSelected;
            viewPager.RegisterOnPageChangeCallback(pageChangeCallback);

            void OnPageSelected(object? sender, int position)
            {
                if (_isDisposed) return;
                onPageSelected?.Invoke(position);
                PageSelected?.Invoke(this, position);
            }
        }
        catch (Exception ex)
        {
            LogError("SetupViewPagerWithTabs", ex);
        }
    }

    /// <summary>
    /// Posts an action to be executed after a delay on the main thread.
    /// Automatically checks for disposal before execution.
    /// </summary>
    public void PostDelayed(Action action, int delayMillis)
    {
        if (_isDisposed || _mainHandler is null)
        {
            LogWarning($"PostDelayed skipped - disposed={_isDisposed}, handler={_mainHandler is null}");
            return;
        }

        try
        {
            _mainHandler.PostDelayed(() =>
            {
                if (_isDisposed) return;

                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    LogError("PostDelayed action", ex);
                }
            }, delayMillis);
        }
        catch (Exception ex)
        {
            LogError("PostDelayed", ex);
        }
    }

    /// <summary>
    /// Removes all pending callbacks from the handler.
    /// </summary>
    public void RemoveAllCallbacks()
    {
        try
        {
            _mainHandler?.RemoveCallbacksAndMessages(null);
        }
        catch (Exception ex)
        {
            LogError("RemoveAllCallbacks", ex);
        }
    }

    /// <summary>
    /// Manages ViewPager2 user input based on a timeout.
    /// </summary>
    public void DisableViewPagerTemporarily(ViewPager2 viewPager, double seconds)
    {
        if (_isDisposed || viewPager is null) return;

        try
        {
            bool enable = seconds == 0;
            viewPager.UserInputEnabled = enable;

            if (seconds > 0)
            {
                PostDelayed(() =>
                {
                    if (!_isDisposed && viewPager is not null)
                    {
                        viewPager.UserInputEnabled = true;
                    }
                }, (int)(seconds * 1000));
            }
        }
        catch (Exception ex)
        {
            LogError("DisableViewPagerTemporarily", ex);
        }
    }

    /// <summary>
    /// Restores the last selected tab position from settings.
    /// </summary>
    public void RestoreTabPosition(TabLayout tabLayout, SimpleStorage settings, string settingKey = "LastSelectedTab")
    {
        if (_isDisposed || tabLayout is null) return;

        try
        {
            int jumpPosition = settings.Get(settingKey, 0);

            if (jumpPosition > tabLayout.TabCount - 1)
            {
                jumpPosition = 0;
            }

            if (tabLayout.TabCount > 0)
            {
                tabLayout.GetTabAt(jumpPosition)?.Select();
            }
        }
        catch (Exception ex)
        {
            LogError("RestoreTabPosition", ex);
        }
    }

    /// <summary>
    /// Resets the view state (typically called in OnCreate).
    /// </summary>
    public void ResetState()
    {
        _viewIsDrawn = false;
        _viewSize = new Size(0, 0);
    }

    /// <summary>
    /// Logs an error with the fragment context.
    /// </summary>
    public void LogError(string methodName, Exception ex)
    {
    }

    /// <summary>
    /// Logs a warning with the fragment context.
    /// </summary>
    public void LogWarning(string message)
    {
    }

    /// <summary>
    /// Logs an info message with the fragment context.
    /// </summary>
    public void LogInfo(string message)
    {
    }

    public void Dispose()
    {
        if (_isDisposed) return;

        try
        {
            RemoveAllCallbacks();
            DetachViewTreeObserver();
            
            _isDisposed = true;
            _view = null;
            _mainHandler = null;
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }
}

/// <summary>
/// Helper for managing child fragment visibility in container fragments.
/// </summary>
public sealed class ChildFragmentVisibilityManager
{
    private readonly Dictionary<string, Action<bool>> _fragmentSetters = new();
    private string _currentVisibleFragment = string.Empty;

    /// <summary>
    /// Registers a child fragment with its visibility setter.
    /// </summary>
    public void RegisterFragment(string fragmentName, Action<bool> setVisible)
    {
        if (!_fragmentSetters.ContainsKey(fragmentName))
        {
            _fragmentSetters[fragmentName] = setVisible;
        }
    }

    /// <summary>
    /// Sets the visible fragment and hides all others.
    /// </summary>
    public void SetVisibleFragment(string fragmentName)
    {
        if (_currentVisibleFragment == fragmentName) return;

        _currentVisibleFragment = fragmentName;

        foreach (var kvp in _fragmentSetters)
        {
            bool isVisible = kvp.Key == fragmentName;
            
            try
            {
                kvp.Value(isVisible);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }

    /// <summary>
    /// Hides all child fragments.
    /// </summary>
    public void HideAll()
    {
        SetVisibleFragment(string.Empty);
    }

    /// <summary>
    /// Gets the currently visible fragment name.
    /// </summary>
    public string GetCurrentVisible() => _currentVisibleFragment;

    /// <summary>
    /// Clears all registered fragments.
    /// </summary>
    public void Clear()
    {
        _fragmentSetters.Clear();
        _currentVisibleFragment = string.Empty;
    }
}
