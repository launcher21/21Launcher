using Android.OS;
using Android.Runtime;

namespace Launcher21.Helpers;

/// <summary>
/// Writes unhandled exceptions and periodic heartbeats to plain-text files on
/// the device so that crashes that only occur after hours of usage can be
/// diagnosed without an attached debugger.
///
/// Log location — readable WITHOUT root, WITHOUT debug build:
///   /sdcard/Android/data/de.launcher21.launcher21/files/crashes/
///
/// Retrieve all logs at once (debug OR release build):
///   adb pull /sdcard/Android/data/de.launcher21.launcher21/files/crashes  C:\Temp\launcher_logs
///
/// Or read a single file:
///   adb shell cat /sdcard/Android/data/de.launcher21.launcher21/files/crashes/heartbeat.txt
/// </summary>
public static class CrashLogger
{
    private const string FolderName   = "crashes";
    private const int    MaxLogFiles  = 10; // keep the 10 most-recent crash logs
    private const int    HeartbeatMaxLines = 200; // rolling buffer in heartbeat.txt

    private static string? _logDir;
    private static bool    _installed;
    private static readonly object _lock = new();

    // Marks when this process/session started, so the heartbeat can report how
    // long the app had been running before a crash ("nach einiger Zeit").
    private static readonly DateTime _sessionStartUtc = DateTime.UtcNow;

    // ── Heartbeat state ────────────────────────────────────────────────────
    private static readonly System.Collections.Generic.Queue<string> _heartbeatLines = new();
    private static readonly object _heartbeatLock = new();
    private const int HeartbeatRetentionDays = 7; // daily files heartbeat_day_yyyy-MM-dd.txt
    private static DateTime _heartbeatCurrentDay = DateTime.MinValue;

    /// <summary>
    /// Installs the global unhandled-exception handlers.
    /// Safe to call multiple times — only installs once per process.
    /// Must be called on the main thread during Application/Activity.OnCreate.
    /// </summary>
    public static void Install(Android.Content.Context context)
    {
        lock (_lock)
        {
            if (_installed) return;
            _installed = true;
        }

        try
        {
            // Prefer external app-specific storage so logs are readable via
            //   adb pull /sdcard/Android/data/de.launcher21.launcher21/files/crashes
            // without root and without needing a debug build.
            // Falls back to internal FilesDir if external storage is unavailable.
            string? externalBase = context.GetExternalFilesDir(null)?.AbsolutePath;
            string baseDir = externalBase ?? context.FilesDir?.AbsolutePath
                             ?? "/data/data/de.launcher21.launcher21/files";
            _logDir = Path.Combine(baseDir, FolderName);
            Directory.CreateDirectory(_logDir);

            // Preserve the heartbeat from the previous run (= last known state before
            // a crash) by renaming it to a timestamped file before this session starts.
            // Without this the first Heartbeat() call of the new session would overwrite
            // the pre-crash breadcrumbs and make them unreadable.
            string heartbeatPath = Path.Combine(_logDir, "heartbeat.txt");
            if (File.Exists(heartbeatPath))
            {
                try
                {
                    string ts = File.GetLastWriteTime(heartbeatPath).ToString("yyyy-MM-dd_HH-mm-ss");
                    string archive = Path.Combine(_logDir, $"heartbeat_{ts}.txt");
                    File.Move(heartbeatPath, archive, overwrite: true);
                }
                catch { /* rename failed — just leave it; the new session will overwrite */ }
            }
        }
        catch { /* if we can't create the dir, the handlers still install but won't write */ }

        // .NET / Mono unhandled exceptions (most managed crashes)
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            WriteCrash("AppDomain.UnhandledException",
                args.ExceptionObject as Exception,
                args.ExceptionObject?.ToString());

        // async void / Task exceptions that were never observed
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            WriteCrash("TaskScheduler.UnobservedTaskException", args.Exception, null);
            // Mark as observed so the GC finalizer thread does NOT re-throw this as
            // an UnhandledException. Without SetObserved(), every fire-and-forget Task
            // that throws (e.g. DataPool refresh, network calls) would crash the app —
            // behaviour that was silently swallowed before the logger was installed.
            args.SetObserved();
        };

        // JNI / Java-side uncaught exceptions (native crashes forwarded to Mono)
        AndroidEnvironment.UnhandledExceptionRaiser += (_, args) =>
        {
            WriteCrash("AndroidEnvironment.UnhandledExceptionRaiser", args.Exception, null);
            args.Handled = false; // let it propagate and terminate normally
        };

        // Session-start breadcrumb so heartbeat.txt clearly shows a fresh process
        // start (vs. a soft in-app restart) and anchors the uptime clock.
        Heartbeat($"=== SESSION START (pid={Android.OS.Process.MyPid()}, " +
                  $"Android {Build.VERSION.Release}/API {(int)Build.VERSION.SdkInt}, " +
                  $"{Build.Manufacturer} {Build.Model}) ===");

        LogProcessExitReasons(context);
    }

    // ------------------------------------------------------------------
    // Logs why previous processes ended (crash, native crash, ANR, low memory,
    // killed by system ...). Covers terminations the managed handlers never see.
    // Only reasons newer than the last logged one are written (API 30+).
    // ------------------------------------------------------------------
    private static void LogProcessExitReasons(Android.Content.Context context)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(30)) return;
        try
        {
            if (context.GetSystemService(Android.Content.Context.ActivityService) is not Android.App.ActivityManager am)
                return;
            var reasons = am.GetHistoricalProcessExitReasons(context.PackageName, 0, 10);
            if (reasons == null || reasons.Count == 0) return;

            var prefs = context.GetSharedPreferences("crashlogger", Android.Content.FileCreationMode.Private);
            long lastLogged = prefs?.GetLong("lastExitTimestamp", 0) ?? 0;
            long newest = lastLogged;

            var lines = new System.Collections.Generic.List<string>();
            // List is newest first; write oldest first for chronological order.
            for (int i = reasons.Count - 1; i >= 0; i--)
            {
                var info = reasons[i];
                if (info.Timestamp <= lastLogged) continue;
                newest = Math.Max(newest, info.Timestamp);
                string time = DateTimeOffset.FromUnixTimeMilliseconds(info.Timestamp).LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss");
                lines.Add($"EXIT {time} pid={info.Pid} reason={ExitReasonName(info.Reason)} status={info.Status} " +
                          $"importance={info.Importance} pss={info.Pss / 1024}MB rss={info.Rss / 1024}MB desc={info.Description}");
            }

            if (lines.Count == 0) return;
            foreach (var line in lines)
                Heartbeat(line);

            if (_logDir != null)
            {
                lock (_lock)
                    File.AppendAllLines(Path.Combine(_logDir, "exit_reasons.txt"), lines);
            }

            prefs?.Edit()?.PutLong("lastExitTimestamp", newest)?.Apply();
        }
        catch { /* diagnostics must never break startup */ }
    }

    private static string ExitReasonName(int reason) => reason switch
    {
        1 => "EXIT_SELF",
        2 => "SIGNALED",
        3 => "LOW_MEMORY",
        4 => "CRASH",
        5 => "CRASH_NATIVE",
        6 => "ANR",
        7 => "INITIALIZATION_FAILURE",
        8 => "PERMISSION_CHANGE",
        9 => "EXCESSIVE_RESOURCE_USAGE",
        10 => "USER_REQUESTED",
        11 => "USER_STOPPED",
        12 => "DEPENDENCY_DIED",
        13 => "OTHER",
        14 => "FREEZER",
        15 => "PACKAGE_STATE_CHANGE",
        16 => "PACKAGE_UPDATED",
        _ => $"UNKNOWN({reason})"
    };

    // ------------------------------------------------------------------
    // Returns a compact memory + uptime snapshot suitable for appending to
    // every heartbeat. A steadily shrinking free-heap / growing used-heap over
    // time is the classic signature of the "crashes after a while" leak.
    // ------------------------------------------------------------------
    public static string MemorySnapshot()
    {
        try
        {
            using var runtime = Java.Lang.Runtime.GetRuntime();
            long maxMb   = (runtime?.MaxMemory()   ?? 0) / (1024 * 1024);
            long totalMb = (runtime?.TotalMemory() ?? 0) / (1024 * 1024);
            long freeMb  = (runtime?.FreeMemory()  ?? 0) / (1024 * 1024);
            long usedMb  = totalMb - freeMb;
            long managedMb = GC.GetTotalMemory(false) / (1024 * 1024);
            long nativeMb  = Android.OS.Debug.NativeHeapAllocatedSize / (1024 * 1024);
            int gref       = Java.Interop.JniEnvironment.Runtime.GlobalReferenceCount;
            var up = DateTime.UtcNow - _sessionStartUtc;
            return $"up={(int)up.TotalMinutes}m mem=used{usedMb}/max{maxMb}MB net={managedMb}MB native={nativeMb}MB gref={gref}";
        }
        catch { return "mem=?"; }
    }

    // ------------------------------------------------------------------
    // Public helper: call from catch-blocks in long-running timers / tasks
    // to record "expected but suspicious" exceptions that keep happening.
    // ------------------------------------------------------------------
    public static void LogNonFatal(string context, Exception ex)
    {
        try
        {
            WriteCrash($"NonFatal [{context}]", ex, null);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    // ------------------------------------------------------------------
    // Heartbeat: call this from any periodic timer (e.g. TimerMainEvent)
    // to record a rolling breadcrumb log. After a crash you can read
    // heartbeat.txt to see the last ~200 events before the crash.
    // ------------------------------------------------------------------
    public static void Heartbeat(string message)
    {
        if (_logDir is null) return;
        try
        {
            string line = $"{DateTime.Now:HH:mm:ss}  {message}";
            lock (_heartbeatLock)
            {
                _heartbeatLines.Enqueue(line);
                while (_heartbeatLines.Count > HeartbeatMaxLines)
                    _heartbeatLines.Dequeue();

                // Flush to disk on every call so the file is always fresh
                string path = Path.Combine(_logDir, "heartbeat.txt");
                File.WriteAllLines(path, _heartbeatLines);

                var today = DateTime.Today;
                File.AppendAllText(Path.Combine(_logDir, $"heartbeat_day_{today:yyyy-MM-dd}.txt"),
                    $"{DateTime.Now:yyyy-MM-dd} {line}{System.Environment.NewLine}");
                if (today != _heartbeatCurrentDay)
                {
                    _heartbeatCurrentDay = today;
                    DeleteOldHeartbeatFiles();
                }
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private static void DeleteOldHeartbeatFiles()
    {
        if (_logDir is null) return;
        try
        {
            var cutoff = DateTime.Now.AddDays(-HeartbeatRetentionDays);
            foreach (var file in Directory.GetFiles(_logDir, "heartbeat_*.txt"))
            {
                if (File.GetLastWriteTime(file) < cutoff)
                    File.Delete(file);
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private static void WriteCrash(string source, Exception? ex, string? fallback)
    {
        try
        {
            if (_logDir is null) return;

            string timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
            string fileName  = Path.Combine(_logDir, $"crash_{timestamp}.txt");

            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"=== Launcher21 Crash Report ===");
            sb.AppendLine($"Time    : {DateTime.Now:O}");
            sb.AppendLine($"Source  : {source}");
            sb.AppendLine($"OS      : Android {Build.VERSION.Release} (API {(int)Build.VERSION.SdkInt})");
            sb.AppendLine($"Device  : {Build.Manufacturer} {Build.Model}");
            sb.AppendLine($"Memory  : {MemorySnapshot()}");
            sb.AppendLine();

            if (ex is not null)
            {
                AppendException(sb, ex, 0);
            }
            else if (fallback is not null)
            {
                sb.AppendLine(fallback);
            }

            File.WriteAllText(fileName, sb.ToString());
            PruneOldLogs();
        }
        catch { /* never let the logger itself crash the app */ }
    }

    private static void AppendException(System.Text.StringBuilder sb, Exception ex, int depth)
    {
        string indent = new(' ', depth * 2);
        sb.AppendLine($"{indent}Type    : {ex.GetType().FullName}");
        sb.AppendLine($"{indent}Message : {ex.Message}");
        sb.AppendLine($"{indent}Stack   :");
        foreach (var line in (ex.StackTrace ?? "(no stack)").Split('\n'))
            sb.AppendLine($"{indent}  {line.TrimEnd()}");

        if (ex is AggregateException agg)
        {
            foreach (var inner in agg.InnerExceptions)
            {
                sb.AppendLine($"{indent}--- Inner (AggregateException) ---");
                AppendException(sb, inner, depth + 1);
            }
        }
        else if (ex.InnerException is not null)
        {
            sb.AppendLine($"{indent}--- Inner Exception ---");
            AppendException(sb, ex.InnerException, depth + 1);
        }
    }

    private static void PruneOldLogs()
    {
        try
        {
            if (_logDir is null) return;

            // Keep the 10 most-recent crash_*.txt files
            var crashFiles = Directory.GetFiles(_logDir, "crash_*.txt")
                                      .OrderByDescending(f => f)
                                      .Skip(MaxLogFiles);
            foreach (var f in crashFiles)
                try { File.Delete(f); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            // Keep the 10 most-recent heartbeat_*.txt archives
            var heartbeatFiles = Directory.GetFiles(_logDir, "heartbeat_*.txt")
                                          .OrderByDescending(f => f)
                                          .Skip(MaxLogFiles);
            foreach (var f in heartbeatFiles)
                try { File.Delete(f); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }
}
