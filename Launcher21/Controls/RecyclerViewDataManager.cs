using Android.Animation;
using Android.Graphics;
using Android.OS;
using Android.Views;
using AndroidX.RecyclerView.Widget;

namespace Launcher21
{
    public sealed class RecyclerViewDataManager : IDisposable
    {
        private const int DefaultCacheSize = 25;
        private const int DefaultMaxLoadSeconds = 3;
        private const int AnimationDuration = 250;  // Fade-Animation Dauer
        private const int AnimationDelay = 0;        // Sofortiger Start

        public event EventHandler<bool>? DataSet;
#pragma warning disable CS0414 // Field is assigned but never used
        public event EventHandler? ItemStartDrag;
#pragma warning restore CS0414
        
        public RecyclerView RecyclerView { get; }
        public bool IsInitialized { get; private set; }

        private readonly Activity _contextActivity;
        private readonly RecyclerView.Adapter _dataAdapter;
        private readonly int _recyclerViewCacheSize;
        private readonly int _expectedMaxSecondsForDataLoad;
        private readonly bool _doRecyclerViewShowHideAnimation;
        private readonly bool _enableSnap;  // ? NEW: Store snap preference
        private readonly bool _allowAnimationForLargeData;
        private readonly Handler _mainHandler = null!;
        private readonly object _lockObject = new();

        private CardSize? _layoutManagerCurrentCardSize;
        private ObjectAnimator? _currentAlphaAnimator;
        private bool _animationCancelling;
        private DateTime _dataLoadStarted = DateTime.MinValue;
        private bool _isDisposed;
        private bool _fadeOutInProgress;
        private Action? _pendingAfterFadeOut;
        private int _targetScrollPosition = -1;
        private long _savedAnchorItemId = RecyclerView.NoId;

        // Constructor - add optional parameter to disable snap behavior
        public RecyclerViewDataManager(
            Activity contextActivity, 
            RecyclerView recyclerView, 
            RecyclerView.Adapter dataAdapter, 
            int recyclerViewCacheSize = DefaultCacheSize, 
            int expectedMaxSecondsForDataLoad = DefaultMaxLoadSeconds,
            bool enableShowHideAnimation = true,
            bool enableSnap = true,
            bool allowAnimationForLargeData = false)
        {
            _contextActivity = contextActivity ?? throw new ArgumentNullException(nameof(contextActivity));
            RecyclerView = recyclerView ?? throw new ArgumentNullException(nameof(recyclerView));
            _dataAdapter = dataAdapter ?? throw new ArgumentNullException(nameof(dataAdapter));
            _recyclerViewCacheSize = Math.Max(1, recyclerViewCacheSize);
            _expectedMaxSecondsForDataLoad = Math.Max(1, expectedMaxSecondsForDataLoad);
            _doRecyclerViewShowHideAnimation = enableShowHideAnimation;
            _enableSnap = enableSnap;  // ? NEW: Store snap preference
            _allowAnimationForLargeData = allowAnimationForLargeData;
            
            // ? Safe handler initialization with null-check
            if (Looper.MainLooper is not null)
            {
                _mainHandler = new Handler(Looper.MainLooper);
            }
            else
            {
            }
            
            InitView();
        }

        private void InitView()
        {
            ThrowIfDisposed();
            
            
            try
            {
                RecyclerView.HasFixedSize = true;
                RecyclerView.SetItemViewCacheSize(_recyclerViewCacheSize);
                // ? FIX: Disable change animations on DefaultItemAnimator to prevent
                // ghost-invisible views. When NotifyItemChanged fires without payload,
                // DefaultItemAnimator creates an alpha crossfade animation (old view ? alpha=0,
                // new view ? alpha=1). If these animations are interrupted by the next poll cycle
                // (ForceRebindVisibleItems) or tab switch, views can be left with alpha=0 -
                // invisible until a scroll forces rebind. Disabling SupportsChangeAnimations
                // prevents this while preserving add/remove/move animations.
                if (RecyclerView.GetItemAnimator() is DefaultItemAnimator defaultAnimator)
                {
                    defaultAnimator.SupportsChangeAnimations = false;
                }
                AppLayout.RecyclerViewRemoveItemDecorations(RecyclerView);
                RecyclerView.AddItemDecoration(new RecyclerViewMatrixItemDecoration(1));

                // WICHTIG
                if (RecyclerView.GetAdapter() != _dataAdapter)
                {
                    RecyclerView.SetAdapter(_dataAdapter);
                }
                
                // SnapHelper wird jetzt dynamisch in UpdateLayoutManager gesetzt
                // basierend auf dem LayoutManager-Typ (PagerSnapHelper für Fullscreen, LinearSnapHelper für Grid)
                
                // Sicherstellen dass RecyclerView sichtbar ist
                RecyclerView.Visibility = ViewStates.Visible;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ShowHide(bool show, Action? onStart = null, Action? onEnd = null)
        {
            ThrowIfDisposed();


            RunOnUiThread(() =>
            {
                RecyclerView.StopScroll();
                RecyclerView.ClearAnimation();

                // Showing content supersedes any pending fade-out state
                if (show)
                    _fadeOutInProgress = false;

                // Sicherstellen dass RecyclerView immer sichtbar ist
                if (RecyclerView.Visibility != ViewStates.Visible)
                {
                    RecyclerView.Visibility = ViewStates.Visible;
                }

                // Avoid alpha animations for very large datasets where UI thread is busy.
                bool allowAnimation = _doRecyclerViewShowHideAnimation && (_allowAnimationForLargeData || _dataAdapter.ItemCount < 1000);

                // Never keep RecyclerView transparent when we need to show content.
                if (show && RecyclerView.Alpha < 1f)
                {
                    RecyclerView.Alpha = 1f;
                }

                if (allowAnimation)
                {
                    // MIT Animation
                    AnimateShowHide(show, onStart, onEnd);
                }
                else
                {
                    // OHNE Animation - RecyclerView IMMER auf Alpha=1f halten!
                    RecyclerView.Alpha = 1f; // KRITISCH: Immer sichtbar, keine Transparenz!

                    // Callbacks sofort ausführen, keine Verzögerung
                    SafeInvoke(onStart);
                    SafeInvoke(onEnd);
                }

            });
        }

        private void AnimateShowHide(bool show, Action? onStart, Action? onEnd)
        {
            // Cancel any running alpha animation to prevent conflicts.
            // CRITICAL: Cancel() fires AnimationEnd synchronously. We must use
            // a flag so the old callback doesn't set alpha to the OLD target
            // (e.g., 0 from a fade-out) and doesn't fire the old onEnd callback.
            if (_currentAlphaAnimator is { IsRunning: true })
            {
                _animationCancelling = true;
                _currentAlphaAnimator.Cancel();
                _animationCancelling = false;
                _currentAlphaAnimator = null;

                // The cancelled animation's onEnd won't fire (guarded by _animationCancelling),
                // so clean up fade-out tracking that was waiting on it.
                _fadeOutInProgress = false;
                _pendingAfterFadeOut = null;
            }

            float fadeTarget = show ? 1f : 0f;
            float fadeStart = RecyclerView.Alpha;

            // Skip animation when there's no visual change (e.g., alpha already at target).
            // This avoids a 250ms delay before onEnd callbacks fire.
            if (Math.Abs(fadeStart - fadeTarget) < 0.01f)
            {
                RecyclerView.Alpha = fadeTarget;
                SafeInvoke(onStart);
                SafeInvoke(onEnd);
                return;
            }

            var animator = ObjectAnimator.OfFloat(RecyclerView, "alpha", fadeStart, fadeTarget)!;
            animator.StartDelay = AnimationDelay;
            animator.SetDuration(AnimationDuration);

            if (onStart != null)
            {
                animator.AnimationStart += (s, e) => SafeInvoke(onStart);
            }
            animator.AnimationEnd += (s, e) =>
            {
                // When Cancel() is called, AnimationEnd fires synchronously.
                // In that case, do NOT set alpha (would restore old target) and
                // do NOT fire onEnd (new animation's onEnd will handle it).
                if (_animationCancelling || _isDisposed)
                    return;

                // Normal completion: ensure final alpha is deterministic
                // even if animation frames were skipped.
                RecyclerView.Alpha = fadeTarget;
                _currentAlphaAnimator = null;
                SafeInvoke(onEnd);
            };

            _currentAlphaAnimator = animator;
            animator.Start();
        }

        private void ExecuteCallbacksWithoutAnimation(Action? onStart, Action? onEnd)
        {
            if (onStart != null)
            {
                PostDelayed(() => SafeInvoke(onStart), AnimationDelay);
            }
            if (onEnd != null)
            {
                PostDelayed(() => SafeInvoke(onEnd), AnimationDelay + AnimationDuration);
            }
        }

        public void StartDataLoad()
        {
            ThrowIfDisposed();
            

            lock (_lockObject)
            {
                _dataLoadStarted = DateTime.Now;
            }

            // Sicherstellen dass RecyclerView existiert und sichtbar ist
            RunOnUiThread(() =>
            {
                if (RecyclerView.Visibility != ViewStates.Visible)
                {
                    RecyclerView.Visibility = ViewStates.Visible;
                }

                // WICHTIG: Bei deaktivierter Animation KEINE Transparenz setzen!
                if (!_doRecyclerViewShowHideAnimation)
                {
                    RecyclerView.Alpha = 1f;
                }

                _savedAnchorItemId = RecyclerView.NoId;
                if (_dataAdapter.HasStableIds && RecyclerView.GetLayoutManager() is LinearLayoutManager anchorLm)
                {
                    int firstVisible = anchorLm.FindFirstVisibleItemPosition();
                    if (firstVisible > 0)
                        _savedAnchorItemId = _dataAdapter.GetItemId(firstVisible);
                }
            });

            // ShowHide nur aufrufen wenn Animation aktiviert ist
            if (_doRecyclerViewShowHideAnimation)
            {
                _fadeOutInProgress = true;
                ShowHide(false, onEnd: () =>
                {
                    _fadeOutInProgress = false;
                    var pending = _pendingAfterFadeOut;
                    _pendingAfterFadeOut = null;
                    pending?.Invoke();
                });
            }

            int delayMillis = _expectedMaxSecondsForDataLoad * 1000;
            PostDelayed(CheckDataLoadCorrectlyFinished, delayMillis);
        }


        // Sometimes the DataAlbum DataLoaded event is not triggered, so we need to check if the data was loaded correctly
        private void CheckDataLoadCorrectlyFinished()
        {
            if (_isDisposed) return;

            lock (_lockObject)
            {
                if (_dataLoadStarted != DateTime.MinValue)
                {
                    _layoutManagerCurrentCardSize ??= GetDefaultCardSize();
                    SetData(_layoutManagerCurrentCardSize, dataChanged: true);
                }
            }
        }

        private CardSize GetDefaultCardSize()
        {
            ThrowIfDisposed();

            var size = new System.Drawing.Size(RecyclerView.Width, RecyclerView.Height);

            if (size.Width == 0 || size.Height == 0)
            {
                size = AppDimension.GetReferenceRecyclerViewSize();
            }

            return new CardSize(new Android.Util.Size(size.Width, size.Height), _dataAdapter.ItemCount);
        }

        /// <summary>
        /// Executes the given action when the RecyclerView has been measured (Width > 0 and Height > 0)
        /// and no parent layout pass is pending that could change its dimensions.
        /// If already measured and stable, executes immediately on the UI thread.
        /// <para>
        /// When dimensions are available but a layout pass is still pending (e.g. layout params were
        /// just changed), a one-shot <see cref="Android.Views.ViewTreeObserver.GlobalLayout"/> listener
        /// is used instead of a fixed PostDelayed, so the action fires in the same vsync frame as other
        /// GlobalLayout observers (e.g. WaitForRecyclerViewLayout). This is critical for the dual-pane
        /// group tile height sync: RefreshCardSize must fire its CardHeightChanged before the root
        /// ConstraintLayout is made visible.
        /// </para>
        /// When dimensions are not yet available at all, falls back to RequestLayout + PostDelayed.
        /// </summary>
        public void WhenLayoutReady(Action action, int maxAttempts = 10, int delayMs = 50)
        {
            ThrowIfDisposed();
            ArgumentNullException.ThrowIfNull(action);

            void TryExecute(int attempt)
            {
                if (_isDisposed) return;

                bool hasDimensions = RecyclerView.Width > 0 && RecyclerView.Height > 0;

                // Check if the RecyclerView or its parent still has a pending layout pass.
                // If so, the current dimensions may be stale (e.g. layout params were just
                // changed but the layout traversal hasn't run yet).
                bool layoutPending = RecyclerView.IsLayoutRequested
                    || (RecyclerView.Parent as View)?.IsLayoutRequested == true;

                // In practice, dimensions are the critical prerequisite for safe card-size/layout work.
                // Some OEM/layout combinations keep IsLayoutRequested=true for long periods, which
                // caused delayed/never-shown items until user interaction.
                if (hasDimensions)
                {
                    action();
                }
                else if (attempt < maxAttempts)
                {

                    if (hasDimensions && layoutPending)
                    {
                        // Dimensions are valid but a re-layout was requested (e.g. layout params just
                        // changed). Use a one-shot GlobalLayout listener so TryExecute fires in the same
                        // vsync as other pending GlobalLayout observers instead of 50 ms later.
                        var vto = RecyclerView.ViewTreeObserver;
                        if (vto?.IsAlive == true)
                        {
                            bool callbackFired = false;
                            EventHandler? listener = null;
                            listener = (_, _) =>
                            {
                                if (callbackFired) return;
                                callbackFired = true;
                                try { if (vto.IsAlive) vto.GlobalLayout -= listener; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                TryExecute(attempt + 1);
                            };
                            vto.GlobalLayout += listener;

                            // Safety fallback: some OEM/layout paths keep IsLayoutRequested=true
                            // without emitting a new GlobalLayout callback. Ensure progress anyway.
                            PostDelayed(() =>
                            {
                                if (callbackFired) return;
                                callbackFired = true;
                                try { if (vto.IsAlive) vto.GlobalLayout -= listener; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                TryExecute(attempt + 1);
                            }, delayMs);
                            return;
                        }
                        // ViewTreeObserver not available - fall through to PostDelayed
                    }
                    else if (!hasDimensions)
                    {
                        RecyclerView.RequestLayout();
                    }

                    PostDelayed(() => TryExecute(attempt + 1), delayMs);
                }
                else
                {
                    action();
                }
            }

            RunOnUiThread(() => TryExecute(0));
        }

        public void SetData(CardSize cardSize, bool dataChanged = false, int jumpToPosition = -1)
        {
            ThrowIfDisposed();
            ArgumentNullException.ThrowIfNull(cardSize);
            
            lock (_lockObject)
            {
                _dataLoadStarted = DateTime.MinValue;
            }


            // If a fade-out animation (from StartDataLoad) is still in progress,
            // cancel it immediately and proceed. Data is ready - no need to wait
            // for the cosmetic fade-out to finish. ShowHide(true) below will set
            // alpha back to 1f. This eliminates a 250ms delay for fast-loading
            // data sources (e.g. devices loaded from cache).
            if (_fadeOutInProgress)
            {
                _fadeOutInProgress = false;
                _pendingAfterFadeOut = null;

                // Cancel the running fade-out ObjectAnimator so it doesn't
                // later set alpha=0 and fire its stale onEnd callback.
                if (_currentAlphaAnimator is { IsRunning: true })
                {
                    _animationCancelling = true;
                    _currentAlphaAnimator.Cancel();
                    _animationCancelling = false;
                    _currentAlphaAnimator = null;
                }

                // Ensure alpha is at a safe value while we set up the layout.
                // ShowHide(true) below will finalize it to 1f.
                RecyclerView.Alpha = 0f;
            }

            // Special case: If adapter has no items, fire DataSet immediately without waiting for layout
            if (_dataAdapter.ItemCount == 0)
            {
                RunOnUiThread(() =>
                {
                    try
                    {
                        // Fire DataSet immediately
                        DataSet?.Invoke(this, true);
                    }
                    catch (Exception)
                    {
                        DataSet?.Invoke(this, false);
                    }
                });
                return;
            }

             RunOnUiThread(() =>
            {
                try
                {
                    // A Gone RecyclerView has Width=Height=0 which would cause infinite deferral below.
                    // Restore Visible so the layout system assigns real dimensions before we proceed.
                    if (RecyclerView.Visibility == ViewStates.Gone)
                        RecyclerView.Visibility = ViewStates.Visible;

                    // ? KRITISCH: Warte bis RecyclerView vollständig gelayoutet ist
                    if (!RecyclerView.IsLaidOut || RecyclerView.Width == 0 || RecyclerView.Height == 0)
                    {

                        // Warte bis Layout vollständig ist
                        PostDelayed(() =>
                        {
                            if (_isDisposed) return;

                            // Versuche erneut nach 100ms
                            if (!RecyclerView.IsLaidOut || RecyclerView.Width == 0 || RecyclerView.Height == 0)
                            {
                                RecyclerView.RequestLayout();

                                // Letzter Versuch nach weiterem Delay - recalculate cardSize with actual dimensions
                                PostDelayed(() =>
                                {
                                    if (!_isDisposed)
                                    {
                                        var recalculatedSize = (RecyclerView.Width > 0 && RecyclerView.Height > 0)
                                            ? GetDefaultCardSize()
                                            : cardSize;
                                        SetData(recalculatedSize, dataChanged, jumpToPosition);
                                    }
                                }, 200);
                            }
                            else
                            {
                                // RecyclerView now has dimensions - recalculate cardSize
                                var recalculatedSize = GetDefaultCardSize();
                                SetData(recalculatedSize, dataChanged, jumpToPosition);
                            }
                        }, 100);
                        return;
                    }
                    
                    // KRITISCH: Immer LayoutManager updaten wenn noch nicht initialisiert
                    bool forceUpdate = !IsInitialized || RecyclerView.GetLayoutManager() is null;
                    
                    if (forceUpdate || ShouldUpdateLayoutManager(cardSize, dataChanged))
                    {
                        UpdateLayoutManager(cardSize);
                        
                        // Nach LayoutManager-Update: Adapter erneut setzen um sicherzustellen dass alles verbunden ist
                        if (RecyclerView.GetAdapter() != _dataAdapter)
                        {
                            RecyclerView.SetAdapter(_dataAdapter);
                        }
                    }
                    else
                    {
                    }


                    if (jumpToPosition >= 0)
                    {
                        _targetScrollPosition = jumpToPosition;
                        _savedAnchorItemId = RecyclerView.NoId;

                         ScrollToPosition(jumpToPosition);
                        Refresh(dataChanged);

                        int scrollDelay = RecyclerView.GetLayoutManager() is GridLayoutManager ? 400 : 150;
                        PostDelayed(() =>
                        {
                            ShowHide(true, onEnd: () =>
                            {
                                RefreshLayout();
                                _targetScrollPosition = -1;
                                DataSet?.Invoke(this, true);
                            });
                        }, scrollDelay + 100);
                    }
                    else
                    {
                        Refresh(dataChanged);

                        if (_targetScrollPosition < 0 && _savedAnchorItemId != RecyclerView.NoId)
                        {
                            int restoredPos = FindPositionForItemId(_savedAnchorItemId);
                            if (restoredPos > 0) _targetScrollPosition = restoredPos;
                        }
                        _savedAnchorItemId = RecyclerView.NoId;

                        ShowHide(true, onEnd: () =>
                        {
                            RefreshLayout();
                            _targetScrollPosition = -1;
                            DataSet?.Invoke(this, true);
                        });
                    }
                }
                catch (Exception)
                {
                    RecyclerView.Alpha = 1f;
                    DataSet?.Invoke(this, false);
                }
            });
        }


        private bool _isRebinding;

        /// <summary>
        /// Forces a full re-layout and re-draw of the RecyclerView.
        /// Uses SmoothScrollToPosition to the current first visible position to ensure
        /// children are realized and visible without changing the user's scroll position.
        /// </summary>
        public void ForceRecyclerViewRefresh()
        {
            if (_isDisposed) return;

            RunOnUiThread(() =>
            {
                if (_isDisposed || !RecyclerView.IsShown) return;

                try
                {
                    if (_dataAdapter.ItemCount == 0) return;

                    // WICHTIG: GridLayoutManager VOR LinearLayoutManager prüfen, da GridLayoutManager erbt.
                    var lm = RecyclerView.GetLayoutManager();
                    if (lm is GridLayoutManager)
                    {
                        // Grid: ScrollBy (instant) hält SCROLL_STATE IDLE ? StartSnapHelper
                        // wird nicht getriggert (reagiert nur auf SETTLING?IDLE-Übergänge).
                        RecyclerView.ScrollBy(0, 1);
                        RecyclerView.ScrollBy(0, -1);
                    }
                    else if (lm is LinearLayoutManager linearLm)
                    {
                        // Single-item (z.B. News): SmoothScrollToPosition löst SETTLING?IDLE
                        // aus ? PagerSnapHelper realisiert Items neu.
                        int firstVisible = linearLm.FindFirstVisibleItemPosition();
                        int target = Math.Max(0, Math.Min(firstVisible, _dataAdapter.ItemCount - 1));
                        RecyclerView.SmoothScrollToPosition(target);
                    }

                    lm?.RequestLayout();
                    RecyclerView.Invalidate();
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        /// <summary>
        /// Forces RecyclerView to realize and display items via SmoothScrollToPosition,
        /// plus RequestLayout + Invalidate to ensure children are bound with correct
        /// card dimensions even when SmoothScrollToPosition is a no-op (target already visible).
        /// Scrolls to _targetScrollPosition if set, otherwise to the current first visible
        /// position to avoid resetting the user's scroll state.
        /// Useful after NotifyItemChanged to ensure status changes (e.g., playing channel, 
        /// device status) immediately become visible.
        /// </summary>
        public void RefreshLayout()
        {
            try
            {
                if (_isDisposed || !RecyclerView.IsShown) return;
                if (_dataAdapter.ItemCount == 0) return;

                // Only scroll when an explicit target exists. Without a target the user's
                // scroll position must stay untouched (otherwise status polls jump to the top).
                if (_targetScrollPosition >= 0)
                {
                    int target = Math.Min(_targetScrollPosition, _dataAdapter.ItemCount - 1);
                    _targetScrollPosition = -1;
                    RecyclerView.SmoothScrollToPosition(target);
                }

                // Force a layout pass so children are (re-)bound with correct dimensions
                // (e.g. card height, padding) even without an actual scroll.
                RecyclerView.GetLayoutManager()?.RequestLayout();
                RecyclerView.Invalidate();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        /// <summary>
        /// Forces immediate rebind of visible items in the RecyclerView.
        /// This is useful when data has changed but NotifyItemChanged doesn't trigger immediate visual update.
        /// Uses a separate _isRebinding guard so it can run even during a ForceRecyclerViewRefresh cycle.
        /// </summary>
        /// <param name="refreshLayout">If true, also performs a layout refresh to make changes immediately visible. Default is true.</param>
        public void ForceRebindVisibleItems(bool refreshLayout = true)
        {
            if (_isRebinding) return;

            try
            {
                _isRebinding = true;

                // Guard: Do not call NotifyItemChanged while RecyclerView is computing layout
                if (RecyclerView.IsComputingLayout)
                {
                    RecyclerView.Post(() =>
                    {
                        _isRebinding = false;
                        ForceRebindVisibleItems(refreshLayout);
                    });
                    return;
                }

                var layoutManager = RecyclerView.GetLayoutManager();
                if (layoutManager == null) return;

                int firstVisible = -1;
                int lastVisible = -1;

                if (layoutManager is GridLayoutManager gridLayoutManager)
                {
                    firstVisible = gridLayoutManager.FindFirstVisibleItemPosition();
                    lastVisible = gridLayoutManager.FindLastVisibleItemPosition();
                }
                else if (layoutManager is LinearLayoutManager linearLayoutManager)
                {
                    firstVisible = linearLayoutManager.FindFirstVisibleItemPosition();
                    lastVisible = linearLayoutManager.FindLastVisibleItemPosition();
                }

                if (firstVisible >= 0 && lastVisible >= firstVisible)
                {
                    // Use payload to force partial rebind (more efficient, avoids full rebind)
                    // Empty payload string triggers onBindViewHolder but avoids item animator
                    for (int i = firstVisible; i <= lastVisible; i++)
                    {
                        _dataAdapter.NotifyItemChanged(i, "refresh");
                    }
                }
                
                // ? Optional: Perform layout refresh to make rebind changes visible immediately
                if (refreshLayout)
                {
                    RefreshLayout();
                }
                else
                {
                    // For GridLayoutManager: ScrollBy(0,1)+ScrollBy(0,-1) forces a layout pass via dispatchLayout()
                    // even when requestLayout() is suppressed internally (e.g. mEatRequestLayout > 0 after
                    // extended use). Matches the reliable ScrollBy trick used in ForceRecyclerViewRefresh.
                    if (layoutManager is GridLayoutManager)
                    {
                        RecyclerView.ScrollBy(0, 1);
                        RecyclerView.ScrollBy(0, -1);
                    }
                    RecyclerView.GetLayoutManager()?.RequestLayout();
                    RecyclerView.Invalidate();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            finally
            {
                _isRebinding = false;
            }
        }

        private int FindPositionForItemId(long itemId)
        {
            int count = _dataAdapter.ItemCount;
            for (int i = 0; i < count; i++)
                if (_dataAdapter.GetItemId(i) == itemId) return i;
            return -1;
        }

        private void ScrollToPosition(int position)
        {
            if (position < 0 || position >= _dataAdapter.ItemCount)
            {
                return;
            }


            // WICHTIG: Ensure LayoutManager is set and ready
            var layoutManager = RecyclerView.GetLayoutManager();
            if (layoutManager is null)
            {
                PostDelayed(() => ScrollToPosition(position), 100);
                return;
            }

            // KRITISCH: Warte bis Layout vollständig berechnet ist
            if (!RecyclerView.IsLaidOut || RecyclerView.Width == 0 || RecyclerView.Height == 0)
            {
                PostDelayed(() => ScrollToPosition(position), 100);
                return;
            }

            // Einfacher Ansatz: Verwende ScrollToPositionWithOffset für beide LayoutManager-Typen
            // WICHTIG: Capture layoutManager für Closure
            var capturedLayoutManager = layoutManager;
            
            // Unterschiedliche Verzögerungen für Grid vs Linear
            int scrollDelay = capturedLayoutManager is GridLayoutManager ? 400 : 150;
            
            PostDelayed(() =>
            {
                if (_isDisposed || position >= _dataAdapter.ItemCount) return;

                try
                {
                    // Verwende capturedLayoutManager statt layoutManager um Race-Conditions zu vermeiden
                    if (capturedLayoutManager is GridLayoutManager gridLayoutManager)
                    {
                        // GRID: Direkter Sprung zur Row der Ziel-Position
                        int spanCount = gridLayoutManager.SpanCount;
                        int targetRow = position / spanCount;
                        int firstPositionInRow = targetRow * spanCount;
                        
                        
                        // Cast zu LinearLayoutManager da GridLayoutManager davon erbt
                        ((LinearLayoutManager)gridLayoutManager).ScrollToPositionWithOffset(firstPositionInRow, 0);
                    }
                    else if (capturedLayoutManager is LinearLayoutManager linearLayoutManager)
                    {
                        // LINEAR: Direkter Scroll (wie vorher, funktioniert gut)
                        linearLayoutManager.ScrollToPositionWithOffset(position, 0);
                    }
                    else
                    {
                        // Fallback
                        RecyclerView.ScrollToPosition(position);
                    }
                    
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }, scrollDelay); // Grid: 400ms, Linear: 150ms
        }

        private bool ShouldUpdateLayoutManager(CardSize cardSize, bool dataChanged)
        {
            if (dataChanged || !IsInitialized)
            {
                return RecyclerView.GetLayoutManager() is null 
                    || _layoutManagerCurrentCardSize is null
                    || !AreSameCardSizes(_layoutManagerCurrentCardSize, cardSize);
            }
            return false;
        }

        private static bool AreSameCardSizes(CardSize current, CardSize new_)
        {
            return current.CardsPerRow == new_.CardsPerRow 
                && current.CardWidth == new_.CardWidth 
                && current.CardHeight == new_.CardHeight;
        }

        private void UpdateLayoutManager(CardSize cardSize)
        {
            
            IsInitialized = true;
            
            lock (_lockObject)
            {
                _layoutManagerCurrentCardSize = cardSize;
            }

            RecyclerView.LayoutManager layoutManager = CreateLayoutManager(cardSize);
            RecyclerView.SetLayoutManager(layoutManager);
            
            // ? KRITISCH: Nur SnapHelper verwenden wenn enableSnap=true
            if (_enableSnap)
            {
                try
                {
                    // Entferne alten SnapHelper
                    var currentFlingListener = RecyclerView.GetOnFlingListener();
                    if (currentFlingListener != null)
                    {
                        // Detach current SnapHelper
                        try
                        {
                            if (currentFlingListener is AndroidX.RecyclerView.Widget.SnapHelper oldSnapHelper)
                            {
                                oldSnapHelper.AttachToRecyclerView(null);
                            }
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    }
                    
                    // Attach passenden SnapHelper
                    AndroidX.RecyclerView.Widget.SnapHelper snapHelper;
                    if (cardSize.CardsPerRow == 1)
                    {
                        // FULLSCREEN: PagerSnapHelper für ViewPager-artiges Scrolling
                        snapHelper = new PagerSnapHelper();
                    }
                    else
                    {
                        // GRID: StartSnapHelper snappt zum oberen Rand einer Reihe
                        // statt zum Zentrum, damit keine halben Kacheln sichtbar sind
                        snapHelper = new StartSnapHelper();
                    }
                    
                    snapHelper.AttachToRecyclerView(RecyclerView);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            else
            {
                // ? SNAP DEAKTIVIERT: Entferne vorhandenen SnapHelper für freies Scrolling
                try
                {
                    var currentFlingListener = RecyclerView.GetOnFlingListener();
                    if (currentFlingListener is AndroidX.RecyclerView.Widget.SnapHelper oldSnapHelper)
                    {
                        oldSnapHelper.AttachToRecyclerView(null);
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            
            // OPTIMIERUNG: Adaptives Preloading basierend auf LayoutManager-Typ
            if (cardSize.CardsPerRow == 1)
            {
                // FULLSCREEN MODUS: Aggressive Preloading für flüssiges Scrollen
                // Lade 5 Items vor und nach der aktuellen Position
                RecyclerView.SetItemViewCacheSize(2);
                
                // Extra ViewPool für schnelles Recycling
                var viewPool = RecyclerView.GetRecycledViewPool();
                if (viewPool != null)
                {
                    viewPool.SetMaxRecycledViews(0, 4);
                }
                
            }
            else
            {
                // GRID MODUS: Kleiner positionsgebundener Cache (2 Zeilen), grosser Pool,
                // damit gescrollte Kacheln sofort wiederverwendet statt neu inflatet werden
                int perRow = Math.Max(1, cardSize.CardsPerRow);
                RecyclerView.SetItemViewCacheSize(Math.Min(_recyclerViewCacheSize, perRow));

                var viewPool = RecyclerView.GetRecycledViewPool();
                if (viewPool != null)
                {
                    viewPool.SetMaxRecycledViews(0, Math.Max(6, perRow * 3));
                }
                
            }
        }

        private RecyclerView.LayoutManager CreateLayoutManager(CardSize cardSize)
        {
            if (cardSize.CardsPerRow == 1)
            {
                // FULLSCREEN MODUS: Custom LinearLayoutManager mit reduzierter Scroll-Geschwindigkeit
                var linearLayoutManager = new SmoothLinearLayoutManager(
                    Android.App.Application.Context, 
                    LinearLayoutManager.Vertical, 
                    false);
                
                // KRITISCH: Extra Items außerhalb des sichtbaren Bereichs vorhalten
                // Dies lädt 2 Items vor und nach dem sichtbaren Bereich
                linearLayoutManager.InitialPrefetchItemCount = 4;  // Prefetch 4 Items beim Scrollen
                
                return linearLayoutManager;
            }
            else
            {
                // GRID MODUS: GridLayoutManager
                var gridLayoutManager = new GridLayoutManagerWrapper(
                    Android.App.Application.Context, 
                    cardSize.CardsPerRow, 
                    LinearLayoutManager.Vertical, 
                    false);
                
                // Moderates Prefetching für Grid
                gridLayoutManager.InitialPrefetchItemCount = 2;
                gridLayoutManager.SetSpanSizeLookup(new GroupHeaderSpanSizeLookup(_dataAdapter, cardSize.CardsPerRow));

                return gridLayoutManager;
            }
        }

        public void Refresh(bool dataChanged = false)
        {
            ThrowIfDisposed();

            RunOnUiThread(() =>
            {
                try
                {
                    if (RecyclerView.Visibility != ViewStates.Visible)
                        RecyclerView.Visibility = ViewStates.Visible;
                    if (!_doRecyclerViewShowHideAnimation && RecyclerView.Alpha != 1f)
                        RecyclerView.Alpha = 1f;

                    if (RecyclerView.IsComputingLayout)
                        RecyclerView.Post(() => { try { _dataAdapter.NotifyDataSetChanged(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); } });
                    else
                        _dataAdapter.NotifyDataSetChanged();
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        /// <summary>
        /// Updates the GridLayoutManager span count if CardsPerRow changed,
        /// then triggers NotifyDataSetChanged. Use instead of Refresh(true)
        /// when the column count may have changed (e.g. rotation, dual-pane toggle).
        /// </summary>
        public void RefreshWithLayout(CardSize cardSize)
        {
            ThrowIfDisposed();
            ArgumentNullException.ThrowIfNull(cardSize);

            RunOnUiThread(() =>
            {
                try
                {
                    bool needsLayoutUpdate = _layoutManagerCurrentCardSize == null
                        || _layoutManagerCurrentCardSize.CardsPerRow != cardSize.CardsPerRow;
                    if (needsLayoutUpdate)
                        UpdateLayoutManager(cardSize);

                    if (RecyclerView.Visibility != ViewStates.Visible)
                        RecyclerView.Visibility = ViewStates.Visible;

                    if (RecyclerView.IsComputingLayout)
                        RecyclerView.Post(() => { try { _dataAdapter.NotifyDataSetChanged(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); } });
                    else
                        _dataAdapter.NotifyDataSetChanged();
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        public void Reload(CardSize newCardSize, bool dataChanged = false, int jumpToPosition = 0)
        {
            ThrowIfDisposed();
            ArgumentNullException.ThrowIfNull(newCardSize);


            RunOnUiThread(() =>
            {
                // Verstecke RecyclerView kurz während der Umschaltung
                ShowHide(false, onEnd: () =>
                {
                    // Setze neue Daten
                    SetData(newCardSize, dataChanged, jumpToPosition);
                });
            });
        }

        public void ClearViewPool()
        {
            if (_isDisposed) return;
            
            try
            {
                RecyclerView.GetRecycledViewPool()?.Clear();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void RunOnUiThread(Action action)
        {
            ThrowIfDisposed();
            
            try
            {
                _contextActivity.RunOnUiThread(action);
            }
            catch (ObjectDisposedException)
            {
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void PostDelayed(Action action, int delayMillis)
        {
            // ? Schnelle Prüfung ohne Lock
            if (_isDisposed) return;
            
            try
            {
                _mainHandler?.PostDelayed(() =>
                {
                    // ? Erneute Prüfung vor Ausführung
                    if (_isDisposed) return;
                    
                    SafeInvoke(action);
                }, delayMillis);
            }
            catch (ObjectDisposedException)
            {
                // Handler wurde bereits disposed - erwartetes Verhalten
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void SafeInvoke(Action? action)
        {
            if (action is null) return;
            
            try
            {
                action.Invoke();
            }
            catch (ObjectDisposedException)
            {
                // Objekt wurde disposed - erwartetes Verhalten während Cleanup
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ThrowIfDisposed()
        {
            if (_isDisposed)
            {
                throw new ObjectDisposedException(nameof(RecyclerViewDataManager));
            }
        }

        public void Dispose()
        {
            if (_isDisposed) return;
            
            
            try
            {
                // ? KRITISCH: Handler Callbacks SOFORT entfernen BEVOR _isDisposed = true
                // Dies verhindert "pthread_mutex_lock called on a destroyed mutex"
                _mainHandler?.RemoveCallbacksAndMessages(null);

                if (_currentAlphaAnimator is { IsRunning: true })
                {
                    _currentAlphaAnimator.Cancel();
                    _currentAlphaAnimator = null;
                }

            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            
            // ? NUR JETZT mit Lock _isDisposed setzen
            lock (_lockObject)
            {
                if (_isDisposed) return;  // Double-check
                
                _isDisposed = true;
                _dataLoadStarted = DateTime.MinValue;
                _fadeOutInProgress = false;
                _pendingAfterFadeOut = null;
                _targetScrollPosition = -1;
            }
            
            // ? Events auf null setzen (ohne Lock, da bereits disposed)
            try
            {
                DataSet = null;
                ItemStartDrag = null;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            // Java-seitige Verknüpfungen trennen, damit alte Adapter/SnapHelper/LayoutManager freigegeben werden
            try
            {
                if (RecyclerView.Handle != IntPtr.Zero)
                {
                    if (RecyclerView.GetOnFlingListener() is AndroidX.RecyclerView.Widget.SnapHelper snapHelper)
                    {
                        snapHelper.AttachToRecyclerView(null);
                    }
                    RecyclerView.ClearOnScrollListeners();
                    RecyclerView.SetAdapter(null);
                    RecyclerView.SetLayoutManager(null);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }

    /// <summary>
    /// One-shot ViewTreeObserver.IOnGlobalLayoutListener.
    /// Entfernt sich nach dem ersten OnGlobalLayout-Aufruf automatisch.
    /// Wird verwendet um auf den tatsächlichen Layout-Pass zu warten,
    /// anstatt sich auf feste PostDelayed-Delays zu verlassen.
    /// </summary>
    internal sealed class OneTimeGlobalLayoutListener : Java.Lang.Object, ViewTreeObserver.IOnGlobalLayoutListener
    {
        private readonly View _view;
        private readonly Action _action;

        public OneTimeGlobalLayoutListener(View view, Action action)
        {
            _view = view ?? throw new ArgumentNullException(nameof(view));
            _action = action ?? throw new ArgumentNullException(nameof(action));
        }

        public void OnGlobalLayout()
        {
            // Listener sofort entfernen damit er nur einmal feuert
            try
            {
                var observer = _view.ViewTreeObserver;
                if (observer is { IsAlive: true })
                {
                    observer.RemoveOnGlobalLayoutListener(this);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            try
            {
                _action.Invoke();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }

    public interface IOnStartDragListener
    {
        /// <summary>
        /// Called when a view is requesting a start of a drag.
        /// /// </summary>
        /// <param name="viewHolder">The holder of the view to drag.</param>
        void OnStartDrag(RecyclerView.ViewHolder viewHolder);
    }

    public interface ItemTouchHelperAdapter
    {
        void OnItemMove(int fromPosition, int toPosition);
        void OnItemMoved(int fromPosition, int toPosition);
        void OnItemDismiss(int position);
        void OnLongClick(int position);
        
        /// <summary>
        /// Returns true if a SeekBar or similar interactive control is currently being touched.
        /// When true, drag operations should be disabled to allow the control to function.
        /// </summary>
        bool IsInteractiveControlBeingTouched { get; }
    }

    /// <summary>
    /// Optional extension for adapters that support dropping an item onto an item of a different type
    /// (e.g. a device onto a group header).
    /// </summary>
    public interface IItemDropAdapter
    {
        /// <summary>Called while a dragged item hovers over an item of a different view type.</summary>
        void OnDragHover(int fromPosition, int toPosition);

        /// <summary>Called once when the drag has ended. x/y is the center of the dragged view in RecyclerView coordinates.</summary>
        void OnDragFinished(RecyclerView recyclerView, RecyclerView.ViewHolder draggedHolder, float x, float y);
    }

    public sealed class SimpleItemTouchHelperCallback : ItemTouchHelper.Callback
    {
        private const int LongClickResetDelayMillis = 5000;

        private readonly ItemTouchHelperAdapter _adapter;
        private readonly bool _longPressDragEnabled;
        private readonly bool _swipeEnabled;
        private readonly Handler _handler = null!;
        private int _longClickItem = -1;
        private float _dragCenterX;
        private float _dragCenterY;

        public override bool IsLongPressDragEnabled => _longPressDragEnabled;
        public override bool IsItemViewSwipeEnabled => _swipeEnabled;

        public SimpleItemTouchHelperCallback(
            ItemTouchHelperAdapter adapter, 
            bool longPressDragEnabled = true, 
            bool swipeDismissEnabled = false)
        {
            _adapter = adapter ?? throw new ArgumentNullException(nameof(adapter));
            _longPressDragEnabled = longPressDragEnabled;
            _swipeEnabled = swipeDismissEnabled;
            
            // ? Safe handler initialization with null-check
            if (Looper.MainLooper is not null)
            {
                _handler = new Handler(Looper.MainLooper);
            }
            else
            {
            }
        }

        public override int GetMovementFlags(RecyclerView recyclerView, RecyclerView.ViewHolder viewHolder)
        {
            // If an interactive control (SeekBar) is being touched, disable all drag/swipe
            if (_adapter.IsInteractiveControlBeingTouched)
            {
                return MakeMovementFlags(0, 0);
            }
            
            int dragFlags = 0;
            int swipeFlags = 0;

            // WICHTIG: GridLayoutManager VOR LinearLayoutManager prüfen, da GridLayoutManager von LinearLayoutManager erbt!
            var layoutManager = recyclerView.GetLayoutManager();
            
            if (layoutManager is GridLayoutManager)
            {
                // Grid: Drag in alle Richtungen erlauben
                if (_longPressDragEnabled)
                {
                    dragFlags = ItemTouchHelper.Up | ItemTouchHelper.Down | ItemTouchHelper.Left | ItemTouchHelper.Right;
                }
            }
            else if (layoutManager is LinearLayoutManager)
            {
                // Linear: Nur vertikal drag
                if (_longPressDragEnabled)
                {
                    dragFlags = ItemTouchHelper.Up | ItemTouchHelper.Down;
                }
            }

            if (_swipeEnabled)
            {
                swipeFlags = ItemTouchHelper.Start;
            }

            return MakeMovementFlags(dragFlags, swipeFlags);
        }

        public override bool OnMove(RecyclerView recyclerView, RecyclerView.ViewHolder viewHolder, RecyclerView.ViewHolder target)
        {
            if (viewHolder.ItemViewType != target.ItemViewType)
            {
                (_adapter as IItemDropAdapter)?.OnDragHover(viewHolder.BindingAdapterPosition, target.BindingAdapterPosition);
                return false;
            }

            _adapter.OnItemMove(viewHolder.BindingAdapterPosition, target.BindingAdapterPosition);
            return true;
        }

        public override void OnMoved(RecyclerView recyclerView, RecyclerView.ViewHolder viewHolder, int fromPos, RecyclerView.ViewHolder target, int toPos, int x, int y)
        {
            base.OnMoved(recyclerView, viewHolder, fromPos, target, toPos, x, y);
            _adapter.OnItemMoved(fromPos, toPos);
        }

        public override void OnSwiped(RecyclerView.ViewHolder viewHolder, int direction)
        {
            _adapter.OnItemDismiss(viewHolder.BindingAdapterPosition);
        }

        public override void OnSelectedChanged(RecyclerView.ViewHolder? viewHolder, int actionState)
        {
            if (viewHolder != null && _longClickItem != viewHolder.BindingAdapterPosition)
            {
                _longClickItem = viewHolder.BindingAdapterPosition;
                _adapter.OnLongClick(_longClickItem);

                _handler.PostDelayed(() => 
                {
                    _longClickItem = -1;
                }, LongClickResetDelayMillis);
            }

            // Disable parent scrolling during drag/swipe to prevent ViewPager/parent RecyclerView interference
            // Note: Must target the RecyclerView's parent, not the RecyclerView itself,
            // otherwise ItemTouchHelper stops receiving touch events for subsequent drags
            if (actionState == ItemTouchHelper.ActionStateDrag || actionState == ItemTouchHelper.ActionStateSwipe)
            {
                (viewHolder?.ItemView.Parent as View)?.Parent?.RequestDisallowInterceptTouchEvent(true);
            }

            base.OnSelectedChanged(viewHolder, actionState);
        }

        public override void OnChildDraw(Canvas c, RecyclerView recyclerView, RecyclerView.ViewHolder viewHolder, float dX, float dY, int actionState, bool isCurrentlyActive)
        {
            base.OnChildDraw(c, recyclerView, viewHolder, dX, dY, actionState, isCurrentlyActive);

            if (actionState == ItemTouchHelper.ActionStateDrag && isCurrentlyActive)
            {
                var dragged = viewHolder.ItemView;
                _dragCenterX = dragged.Left + dX + dragged.Width / 2f;
                _dragCenterY = dragged.Top + dY + dragged.Height / 2f;
            }

            if (actionState == ItemTouchHelper.ActionStateSwipe)
            {
                DrawSwipeBackground(c, viewHolder, dX);
            }
        }

        private static void DrawSwipeBackground(Canvas canvas, RecyclerView.ViewHolder viewHolder, float dX)
        {
            var itemView = viewHolder.ItemView;
            using var paint = new Paint
            {
                Color = new Color(AppLayout.AppStyle!.ColorAlert),
                AntiAlias = true
            };
            canvas.DrawRect(itemView.Left, itemView.Top, dX, itemView.Bottom, paint);
        }

        public override void ClearView(RecyclerView recyclerView, RecyclerView.ViewHolder viewHolder)
        {
            base.ClearView(recyclerView, viewHolder);
            (_adapter as IItemDropAdapter)?.OnDragFinished(recyclerView, viewHolder, _dragCenterX, _dragCenterY);

            // Re-enable parent scrolling after drag/swipe ends
            recyclerView.Parent?.RequestDisallowInterceptTouchEvent(false);
        }
    }

    /// <summary>
    /// Custom LinearLayoutManager mit reduzierter Scroll-Geschwindigkeit für smootheres Fullscreen-Scrolling
    /// </summary>
    internal sealed class SmoothLinearLayoutManager : LinearLayoutManager
    {
        private const float ScrollSpeedFactor = 0.6f;  // 60% der normalen Geschwindigkeit = smoother

        public SmoothLinearLayoutManager(Android.Content.Context? context, int orientation, bool reverseLayout) 
            : base(context, orientation, reverseLayout)
        {
        }

        public override void SmoothScrollToPosition(RecyclerView? recyclerView, RecyclerView.State? state, int position)
        {
            if (recyclerView?.Context == null) return;

            var smoothScroller = new SmoothScrollerWithSpeed(recyclerView.Context, ScrollSpeedFactor);
            smoothScroller.TargetPosition = position;
            StartSmoothScroll(smoothScroller);
        }

        /// <summary>
        /// Custom SmoothScroller mit konfigurierbarer Geschwindigkeit
        /// </summary>
        private sealed class SmoothScrollerWithSpeed : LinearSmoothScroller
        {
            private readonly float _speedFactor;

            public SmoothScrollerWithSpeed(Android.Content.Context? context, float speedFactor) 
                : base(context)
            {
                _speedFactor = speedFactor;
            }

            protected override int CalculateTimeForScrolling(int dx)
            {
                // Erhöhe die Zeit = langsameres Scrolling
                int baseTime = base.CalculateTimeForScrolling(dx);
                return (int)(baseTime / _speedFactor);  // Mehr Zeit = langsamer
            }

            protected override float CalculateSpeedPerPixel(Android.Util.DisplayMetrics? displayMetrics)
            {
                if (displayMetrics == null) return 25f;
                
                // Standard ist 25ms pro Pixel, wir machen es langsamer
                return 40f / (float)displayMetrics.DensityDpi;  // 40ms statt 25ms = 60% langsamer
            }
        }
    }
}
