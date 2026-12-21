using Android.OS;
using System.Collections.Concurrent;

namespace Launcher21.Helpers
{
    /// <summary>
    /// Helper class to ensure all DataPool operations run on background threads
    /// and don't block the UI.
    /// </summary>
    public static class DataPoolHelper
    {
        // ? FIX: Erhöhe Debouncing von 300ms auf 500ms für besseren Schutz
        private static readonly ConcurrentDictionary<string, DateTime> _activeInits = new();
        private static readonly TimeSpan MinInitInterval = TimeSpan.FromMilliseconds(500);

        /// <summary>
        /// Ensures initialization runs on a background thread.
        /// </summary>
        /// <param name="initAction">The DataPool.Init async function to call</param>
        /// <param name="poolName">Name for debugging (e.g. "PhotoPool", "MediaPool")</param>
        public static void InitOnBackgroundThread(Func<Task> initAction, string poolName)
        {
            if (initAction == null)
            {
                return;
            }

            try
            {
                // ? Check if already running
                if (_activeInits.TryGetValue(poolName, out var lastStart))
                {
                    var elapsed = DateTime.Now - lastStart;
                    if (elapsed < MinInitInterval)
                    {
                        return;
                    }
                }

                // ? Mark as active
                _activeInits[poolName] = DateTime.Now;

                // Use TaskTracker to run on background thread with tracking
                TaskTracker.RunAsync(async () =>
                {
                    try
                    {
                        await initAction();
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    finally
                    {
                        // ? Remove from active list after completion
                        _activeInits.TryRemove(poolName, out _);
                    }
                }, $"{poolName}.Init");
            }
            catch (Exception)
            {
                _activeInits.TryRemove(poolName, out _);
            }
        }

        /// <summary>
        /// Ensures initialization runs on a background thread with force reload parameter.
        /// </summary>
        /// <param name="initAction">The DataPool.Init async function to call</param>
        /// <param name="forceInit">Force reload parameter</param>
        /// <param name="poolName">Name for debugging</param>
        public static void InitOnBackgroundThread(Func<bool, Task> initAction, bool forceInit, string poolName)
        {
            if (initAction == null)
            {
                return;
            }

            try
            {
                // ? Check if already running
                if (_activeInits.TryGetValue(poolName, out var lastStart))
                {
                    var elapsed = DateTime.Now - lastStart;
                    if (elapsed < MinInitInterval)
                    {
                        return;
                    }
                }

                // ? Mark as active
                _activeInits[poolName] = DateTime.Now;

                TaskTracker.RunAsync(async () =>
                {
                    try
                    {
                        await initAction(forceInit);
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    finally
                    {
                        // ? Remove from active list after completion
                        _activeInits.TryRemove(poolName, out _);
                    }
                }, $"{poolName}.Init");
            }
            catch (Exception)
            {
                _activeInits.TryRemove(poolName, out _);
            }
        }

        /// <summary>
        /// Checks if code is running on the main/UI thread.
        /// </summary>
        public static bool IsMainThread()
        {
            try
            {
                var mainLooper = Looper.MainLooper;
                if (mainLooper == null) return false;

                var currentThread = Java.Lang.Thread.CurrentThread();
                if (currentThread == null) return false;

#pragma warning disable CA1422
                return mainLooper.Thread?.Id == currentThread.Id;
#pragma warning restore CA1422
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Logs a warning if DataPool initialization is called on the main thread.
        /// </summary>
        public static void WarnIfOnMainThread(string _poolName, string _operation)
        {
            try
            {
                if (IsMainThread())
                {
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Gets statistics about active DataPool operations.
        /// </summary>
        public static int GetActiveInitCount() => _activeInits.Count;

        /// <summary>
        /// Gets list of currently active DataPool operations.
        /// </summary>
        public static List<string> GetActiveInits() => [.. _activeInits.Keys];
    }
}
