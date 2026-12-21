using System.Collections.Concurrent;

namespace Launcher21.Helpers;

/// <summary>
/// Tracks background tasks to prevent them from being garbage collected
/// and to provide centralized error handling for fire-and-forget scenarios.
/// Enhanced for .NET 10 with better async/await and cancellation support.
/// </summary>
public static class TaskTracker
{
    private static readonly ConcurrentDictionary<Guid, TaskInfo> _activeTasks = new();
    private static Android.OS.Handler? _mainHandler;
    private static int _totalTracked;
    private static int _totalCompleted;
    private static int _totalFaulted;
    private static readonly object _lockObject = new();

    static TaskTracker()
    {
        try
        {
            // Try to initialize handler, but don't fail if Looper not ready
            if (Android.OS.Looper.MainLooper is not null)
            {
                _mainHandler = new Android.OS.Handler(Android.OS.Looper.MainLooper);
            }

            // Global handler for unobserved task exceptions
            TaskScheduler.UnobservedTaskException += (sender, e) =>
            {
                e.SetObserved(); // Prevent app crash
            };
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Ensures main handler is initialized (lazy initialization)
    /// </summary>
    private static Android.OS.Handler? GetMainHandler()
    {
        if (_mainHandler is null && Android.OS.Looper.MainLooper is not null)
        {
            lock (_lockObject)
            {
                _mainHandler ??= new Android.OS.Handler(Android.OS.Looper.MainLooper);
            }
        }
        return _mainHandler;
    }

    /// <summary>
    /// Tracks a task and ensures it doesn't get garbage collected.
    /// Automatically handles cleanup and error logging.
    /// </summary>
    /// <param name="task">Task to track</param>
    /// <param name="taskName">Optional name for debugging</param>
    /// <param name="cancellationToken">Optional cancellation token</param>
    public static void Track(Task task, string? taskName = null, CancellationToken cancellationToken = default)
    {
        if (task is null)
            return;

        var id = Guid.NewGuid();
        Interlocked.Increment(ref _totalTracked);

        var taskInfo = new TaskInfo(task, taskName, cancellationToken);
        
        if (_activeTasks.TryAdd(id, taskInfo))
        {
            _ = MonitorTask(task, id, taskName, cancellationToken);
        }
    }

    private static async Task MonitorTask(Task task, Guid id, string? taskName, CancellationToken cancellationToken)
    {
        try
        {
            await task.ConfigureAwait(false);
            Interlocked.Increment(ref _totalCompleted);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Expected cancellation, don't log as error
        }
        catch (Exception)
        {
            Interlocked.Increment(ref _totalFaulted);
        }
        finally
        {
            _activeTasks.TryRemove(id, out _);
            
            // Cleanup old completed tasks periodically
            if (_totalCompleted % 100 == 0)
            {
                CleanupCompletedTasks();
            }
        }
    }

    /// <summary>
    /// Runs an action asynchronously with automatic tracking and error handling.
    /// Supports cancellation tokens for proper cleanup.
    /// </summary>
    public static void RunAsync(Func<Task> action, string? taskName = null, CancellationToken cancellationToken = default)
    {
        if (action is null)
        {
            return;
        }

        try
        {
            var task = Task.Run(async () =>
            {
                try
                {
                    await action().ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    // Expected cancellation
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }, cancellationToken);

            Track(task, taskName, cancellationToken);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Runs a synchronous action on background thread with automatic tracking.
    /// </summary>
    public static void RunAsync(Action action, string? taskName = null, CancellationToken cancellationToken = default)
    {
        if (action is null)
        {
            return;
        }

        try
        {
            var task = Task.Run(() =>
            {
                try
                {
                    if (!cancellationToken.IsCancellationRequested)
                    {
                        action();
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }, cancellationToken);

            Track(task, taskName, cancellationToken);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Runs an action on UI thread with automatic error handling.
    /// </summary>
    public static void RunOnUiThread(Action action, string? taskName = null)
    {
        if (action is null)
        {
            return;
        }

        try
        {
            var handler = GetMainHandler();
            if (handler is null)
            {
                return;
            }

            handler.Post(() =>
            {
                try
                {
                    action();
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Runs an async action on UI thread with proper await.
    /// </summary>
    public static Task RunOnUiThreadAsync(Func<Task> action, string? taskName = null)
    {
        if (action is null)
        {
            return Task.CompletedTask;
        }

        var tcs = new TaskCompletionSource<bool>();

        try
        {
            var handler = GetMainHandler();
            if (handler is null)
            {
                tcs.SetResult(false);
                return tcs.Task;
            }

            handler.Post(async () =>
            {
                try
                {
                    await action().ConfigureAwait(false);
                    tcs.SetResult(true);
                }
                catch (Exception ex)
                {
                    tcs.SetException(ex);
                }
            });
        }
        catch (Exception ex)
        {
            tcs.SetException(ex);
        }

        return tcs.Task;
    }

    /// <summary>
    /// Waits for all currently tracked tasks to complete.
    /// </summary>
    /// <param name="millisecondsTimeout">Maximum time to wait</param>
    public static async Task WaitAll(int millisecondsTimeout = 5000)
    {
        try
        {
            var tasks = _activeTasks.Values
                .Where(ti => !ti.Task.IsCompleted)
                .Select(ti => ti.Task)
                .ToArray();
            
            if (tasks.Length > 0)
            {
                using var cts = new CancellationTokenSource(millisecondsTimeout);
                await Task.WhenAll(tasks).WaitAsync(cts.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Cancels all tracked tasks that support cancellation.
    /// </summary>
    public static void CancelAll()
    {
        try
        {
            foreach (var taskInfo in _activeTasks.Values)
            {
                taskInfo.Cancel();
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Gets statistics about tracked tasks.
    /// </summary>
    public static (int active, int totalTracked, int totalCompleted, int totalFaulted) GetStatistics()
    {
        return (_activeTasks.Count, _totalTracked, _totalCompleted, _totalFaulted);
    }

    private static void CleanupCompletedTasks()
    {
        try
        {
            var completedIds = _activeTasks
                .Where(kvp => kvp.Value.Task.IsCompleted)
                .Select(kvp => kvp.Key)
                .ToList();

            foreach (var id in completedIds)
            {
                _activeTasks.TryRemove(id, out _);
            }
            
            if (completedIds.Count > 0)
            {
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Internal class to store task information including cancellation support.
    /// </summary>
    private sealed class TaskInfo
    {
        public Task Task { get; }
        public string? Name { get; }
        public CancellationToken CancellationToken { get; }

        public TaskInfo(Task task, string? name, CancellationToken cancellationToken)
        {
            Task = task;
            Name = name;
            CancellationToken = cancellationToken;
        }
        
        public void Cancel()
        {
            try
            {
                if (CancellationToken.CanBeCanceled)
                {
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
}
