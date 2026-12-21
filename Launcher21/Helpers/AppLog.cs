using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace Launcher21
{
    internal static class AppLog
    {
        private const long ThrottleMs = 30000;
        private const int MaxSites = 500;
        private static readonly ConcurrentDictionary<string, (long LastMs, int Suppressed)> _sites = new();

        /// <summary>
        /// Logs an intentionally tolerated exception. Identical errors (same call site and exception type)
        /// are logged at most once per 30 seconds; suppressed repeats are counted and reported with the next entry.
        /// </summary>
        public static void Swallowed(Exception ex,
            [CallerMemberName] string caller = "",
            [CallerFilePath] string file = "",
            [CallerLineNumber] int line = 0)
        {
            try
            {
                var key = $"{file}:{line}:{ex.GetType().Name}";
                var now = Environment.TickCount64;
                int suppressed = 0;

                if (_sites.Count > MaxSites) _sites.Clear();

                if (_sites.TryGetValue(key, out var state))
                {
                    if (now - state.LastMs < ThrottleMs)
                    {
                        _sites[key] = (state.LastMs, state.Suppressed + 1);
                        return;
                    }
                    suppressed = state.Suppressed;
                }
                _sites[key] = (now, 0);

                var extra = suppressed > 0 ? $" (+{suppressed} suppressed)" : "";
                Android.Util.Log.Warn("Launcher21", $"{Path.GetFileNameWithoutExtension(file)}.{caller}:{line} ignored {ex.GetType().Name}: {ex.Message}{extra}");
            }
            catch
            {
                // logging must never throw
            }
        }
    }
}
