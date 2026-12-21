using Android.App;
using Android.Content;
using Android.OS;

namespace Launcher21.Helpers
{
    /// <summary>
    /// Liefert einen Leistungsindex (0..10) für das aktuelle Gerät, basierend auf
    /// RAM, CPU-Kernen, Memory-Class und Android-Version.
    /// Wird genutzt um z.B. ViewPager OffscreenPageLimit oder Caching dynamisch zu steuern.
    /// </summary>
    public static class DevicePerformance
    {
        private static int? _cachedIndex;
        private static long? _cachedTotalRamMb;

        /// <summary>
        /// Leistungsindex von 0 (sehr schwach) bis 10 (sehr stark).
        /// Wert wird beim ersten Aufruf berechnet und gecached.
        /// </summary>
        public static int Index => _cachedIndex ??= GetForcedIndex() ?? CalculateIndex();

        /// <summary>
        /// Ermöglicht das Simulieren schwächerer Geräte zum Testen:
        /// adb shell setprop debug.launcher21.perfindex 3  (zurücksetzen: "")
        /// </summary>
        private static int? GetForcedIndex()
        {
            try
            {
                using var sysProp = Java.Lang.Class.ForName("android.os.SystemProperties");
                var get = sysProp.GetMethod("get", Java.Lang.Class.FromType(typeof(Java.Lang.String)));
                var value = get?.Invoke(null, new Java.Lang.String("debug.launcher21.perfindex"))?.ToString();
                if (int.TryParse(value, out int forced)) return Math.Clamp(forced, 0, 10);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            return null;
        }

        /// <summary>
        /// True, wenn das System Speicherknappheit gemeldet hat (OnTrimMemory RunningLow).
        /// Neue Pager verwenden dann das minimale OffscreenPageLimit.
        /// </summary>
        public static bool MemoryPressure { get; set; }

        /// <summary>
        /// OffscreenPageLimit für den Haupt-Pager (Home, Info, Media, Navigation, Devices, Apps).
        /// </summary>
        public static int RecommendedMainOffscreenPageLimit => RecommendedOffscreenPageLimit;

        /// <summary>
        /// OffscreenPageLimit für innere Pager (Unterseiten der Module).
        /// </summary>
        public static int RecommendedInnerOffscreenPageLimit => RecommendedOffscreenPageLimit;

        /// <summary>
        /// Gesamter RAM in MB. -1 falls nicht ermittelbar.
        /// </summary>
        public static long TotalRamMb => _cachedTotalRamMb ??= GetTotalRamMb();

        /// <summary>
        /// Empfohlenes ViewPager.OffscreenPageLimit anhand des Leistungsindex.
        /// Werte: 1 (schwach) .. 6 (sehr stark).
        /// Hinweis: Seiten dürfen derzeit nicht abgebaut werden, da die Fragment-Instanzen
        /// im Adapter wiederverwendet werden und ihren Inhalt nach OnDestroyView nicht neu aufbauen.
        /// </summary>
        public static int RecommendedOffscreenPageLimit => Index switch
        {
            <= 2 => 1,
            <= 4 => 2,
            <= 6 => 3,
            <= 8 => 4,
            _    => 6
        };

        /// <summary>
        /// Empfohlene maximale Anzahl Nachrichtenartikel pro News-Quelle.
        /// </summary>
        public static int RecommendedNewsCacheSize => Index switch
        {
            <= 2 => 10,
            <= 4 => 20,
            <= 6 => 30,
            <= 8 => 50,
            _    => 80
        };

        /// <summary>
        /// Empfohlene Anzahl gleichzeitig im Speicher gehaltener Slideshow-Bilder
        /// (Vorab-Decode für sanftes Übergangs-Erlebnis).
        /// </summary>
        public static int RecommendedSlideshowPreloadCount => Index switch
        {
            <= 2 => 1,
            <= 4 => 2,
            <= 6 => 3,
            <= 8 => 4,
            _    => 6
        };

        /// <summary>
        /// Soll WebView (z.B. Karte) bereits beim App-Start vorgeladen werden?
        /// Nur bei leistungsfähigen Geräten sinnvoll.
        /// </summary>
        public static bool ShouldPreloadWebView => Index >= 7;

        /// <summary>
        /// Platzhalter für künftige Begrenzung inhaltsabhängiger OffscreenPageLimits.
        /// </summary>
        public static int LimitInnerOffscreen(int desired) => Math.Max(1, desired);

        /// <summary>
        /// Soll Vollanimationsqualität (z.B. Übergänge, Effekte) genutzt werden?
        /// </summary>
        public static bool UseHighQualityAnimations => Index >= 5;

        private static int CalculateIndex()
        {
            try
            {
                int score = 0;
                var context = Android.App.Application.Context;

                // 1) RAM (max 4 Punkte)
                long ramMb = GetTotalRamMb();
                score += ramMb switch
                {
                    >= 8000 => 4,
                    >= 6000 => 3,
                    >= 4000 => 2,
                    >= 2000 => 1,
                    _       => 0
                };

                // 2) CPU-Kerne (max 3 Punkte)
                int cores;
                using (var runtime = Java.Lang.Runtime.GetRuntime())
                    cores = runtime?.AvailableProcessors() ?? 1;
                score += cores switch
                {
                    >= 8 => 3,
                    >= 6 => 2,
                    >= 4 => 1,
                    _    => 0
                };

                // 3) Android Memory-Class (max 2 Punkte)
                if (context.GetSystemService(Context.ActivityService) is ActivityManager am)
                {
                    int memClass = am.LargeMemoryClass; // MB pro App
                    score += memClass switch
                    {
                        >= 512 => 2,
                        >= 256 => 1,
                        _      => 0
                    };

                    // Low-RAM-Gerät: harter Malus
                    if (am.IsLowRamDevice) score = Math.Max(0, score - 2);
                }

                // 4) Aktuelle Android-Version (max 1 Punkt)
                if (Build.VERSION.SdkInt >= BuildVersionCodes.S) // Android 12+
                    score += 1;

                return Math.Clamp(score, 0, 10);
            }
            catch (Exception)
            {
                return 5; // Mittlerer Default bei Fehler
            }
        }

        private static long GetTotalRamMb()
        {
            try
            {
                var context = Android.App.Application.Context;
                if (context.GetSystemService(Context.ActivityService) is not ActivityManager am)
                    return -1;

                var memInfo = new ActivityManager.MemoryInfo();
                am.GetMemoryInfo(memInfo);
                return memInfo.TotalMem / (1024 * 1024);
            }
            catch (Exception)
            {
                return -1;
            }
        }
    }
}
