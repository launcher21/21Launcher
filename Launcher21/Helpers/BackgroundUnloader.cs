using Android.OS;

namespace Launcher21.Helpers;

/// <summary>
/// Releases heavy, re-creatable resources (WebViews etc.) when the app stays in the
/// background for a longer time or Android reports memory pressure. A smaller process
/// is less likely to be killed by the low-memory killer while the launcher is idle.
/// Subscribers must be able to rebuild the released parts on their next OnResume.
/// </summary>
internal static class BackgroundUnloader
{
#if DEBUG
    public static readonly TimeSpan Delay = TimeSpan.FromMinutes(5);
#else
    public static readonly TimeSpan Delay = TimeSpan.FromMinutes(30);
#endif

    /// <summary>Raised on the UI thread when heavy resources should be released.</summary>
    public static event EventHandler? Unload;

    public static bool IsUnloaded { get; private set; }

    private static Handler? _handler;
    private static Java.Lang.IRunnable? _pending;

    /// <summary>Call from Activity.OnStop.</summary>
    public static void Schedule()
    {
        try
        {
            Cancel();
            _handler ??= new Handler(Looper.MainLooper!);
            _pending = new Java.Lang.Runnable(() => UnloadNow("timeout"));
            _handler.PostDelayed(_pending, (long)Delay.TotalMilliseconds);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>Call from Activity.OnStart.</summary>
    public static void Cancel()
    {
        try
        {
            if (_pending is not null) _handler?.RemoveCallbacks(_pending);
            _pending = null;
            IsUnloaded = false;
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private static long _lastFullCollectTicks;

    /// <summary>
    /// Full cycle across both runtimes: .NET GC releases dead peers, finalizers drop their
    /// JNI global refs, a second .NET GC frees the finalized objects and the Java GC then
    /// reclaims the Java objects (views, bitmaps) that were only held by those peers.
    /// Runs off the UI thread and at most once per minute unless forced.
    /// </summary>
    public static void FullCollect(bool force = false)
    {
        long now = System.Environment.TickCount64;
        long last = Interlocked.Read(ref _lastFullCollectTicks);
        if (!force && last != 0 && now - last < 60_000) return;
        Interlocked.Exchange(ref _lastFullCollectTicks, now);
        _ = Task.Run(() =>
        {
            try
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                Java.Lang.JavaSystem.Gc();
                Java.Lang.JavaSystem.RunFinalization();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        });
    }

    public static void UnloadNow(string reason)
    {
        try
        {
            if (IsUnloaded) return;
            IsUnloaded = true;
            _pending = null;
            #if DEBUG
            int pssBefore = TotalPssMb();
            CrashLogger.Heartbeat($"BackgroundUnloader.Unload reason={reason} pss={pssBefore}MB {CrashLogger.MemorySnapshot()}");
#else
            CrashLogger.Heartbeat($"BackgroundUnloader.Unload reason={reason}");
#endif

            Unload?.Invoke(null, EventArgs.Empty);
            string popupState = Launcher21.SharedPopupWebView.DestroyIfIdle();
            CrashLogger.Heartbeat($"BackgroundUnloader.PopupWebView {popupState}");
            GlideImageLoader.ClearMemoryCaches();

            FullCollect(force: true);
#if DEBUG
            CrashLogger.Heartbeat($"BackgroundUnloader.Released pssBefore={pssBefore}MB pss={TotalPssMb()}MB {CrashLogger.MemorySnapshot()}");

            // GC/finalizers
            _handler ??= new Handler(Looper.MainLooper!);
            _handler.PostDelayed(() =>
            {
                try { CrashLogger.Heartbeat($"BackgroundUnloader.After10s pss={TotalPssMb()}MB {CrashLogger.MemorySnapshot()}"); }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }, 10_000);
#endif
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    #if DEBUG
        private static int TotalPssMb()
    {
        try
        {
            var info = new Android.OS.Debug.MemoryInfo();
            Android.OS.Debug.GetMemoryInfo(info);
            return info.TotalPss / 1024;
        }
        catch { return -1; }
    }
#endif
}
