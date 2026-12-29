namespace Launcher21.Models.Apps
{
    /// <summary>Offline guesses for apps that neither declare a category nor take over a system role.</summary>
    internal static class AppCategoryRules
    {
        // Checked in this order, the first match wins. Keywords are matched inside the package name,
        // so avoid short words that occur in unrelated names (e.g. "read" in "spreadsheet").
        private static readonly (string Category, string[] Keywords)[] PackageNameRules =
        [
            ("weather", ["weather", "wetter", "forecast", "meteo"]),
            ("photography", ["camera", "photo", "gallery", "scanner", "selfie"]),
            ("music_and_audio", ["music", "audio", "radio", "podcast", "sound", "spotify", "tunein", "deezer"]),
            ("video_players", ["video", "movie", "stream", "tube", "flix", "mediathek"]),
            ("games", ["game", "chess", "puzzle", "arcade", "casino", "sudoku", "rpg"]),
            ("maps_and_navigation", [".map", "maps", "navigation", ".gps", "routeplan", "transit", "transport", "oepnv", "taxi"]),
            ("communication", ["mail", "inbox", "outlook", "chat", "messenger", ".sms", "dialer", ".phone", "whatsapp", "telegram", "signal", "viber"]),
            ("news_and_magazines", ["news", "magazin", "zeitung", ".rss"]),
            ("finance", ["bank", "sparkasse", "finance", "money", "wallet", "budget", "stock", "invest", "pay"]),
            ("shopping", ["shop", "market", "amazon", "ebay", "kaufen"]),
            ("health_and_fitness", ["health", "fitness", "workout", "gym", "running", "sport", "training", "diet", "calorie"]),
            ("productivity", ["calendar", ".note", ".todo", "task", "reminder", "office", ".doc", ".pdf"]),
            ("social", ["facebook", "instagram", "twitter", "tiktok", "snapchat", "reddit", "pinterest", "mastodon"]),
            ("travel_and_local", ["travel", "hotel", "flight", "booking", "airbnb", "trip", "bahn"]),
            ("food_and_drink", ["food", "recipe", "rezept", "restaurant", "delivery", "cook", "drink"]),
            ("books_and_reference", ["book", "kindle", "library"]),
            ("education", ["education", "learn", "school", "study", "language", "course"]),
            ("house_and_home", ["smarthome", ".iot", ".hue", ".nest", "thermostat", "homekit", "homeassistant"]),
            ("tools", ["setting", ".tool", "util", "manager", "cleaner", "antivir", ".vpn", "backup", "security", "router", "password", "calculator", "flashlight"])
        ];

        public static string FromPackageName(string packageName)
        {
            string name = packageName.ToLowerInvariant();
            foreach (var (category, keywords) in PackageNameRules)
            {
                if (keywords.Any(name.Contains))
                    return category;
            }

            return "none";
        }

        // Weakest hint: many apps request permissions unrelated to their purpose
        public static string FromPermissions(IReadOnlyCollection<string>? permissions)
        {
            if (permissions is null || permissions.Count == 0) return "none";

            bool Has(string keyword) => permissions.Any(p => p.Contains(keyword, StringComparison.OrdinalIgnoreCase));

            if (Has("CALL_PHONE") || Has("READ_CALL_LOG") || Has("PROCESS_OUTGOING_CALLS")) return "communication";
            if (Has("SEND_SMS") || Has("RECEIVE_SMS") || Has("READ_SMS")) return "communication";
            if (Has("READ_CONTACTS") || Has("WRITE_CONTACTS")) return "social";
            if (Has("BODY_SENSORS") || Has("ACTIVITY_RECOGNITION")) return "health_and_fitness";
            if (Has("READ_CALENDAR") || Has("WRITE_CALENDAR")) return "productivity";
            if (Has("RECORD_AUDIO") && Has("CAMERA")) return "video_players";
            if (Has("RECORD_AUDIO")) return "music_and_audio";
            if (Has("CAMERA")) return "photography";
            if (Has("ACCESS_FINE_LOCATION") || Has("ACCESS_COARSE_LOCATION")) return "maps_and_navigation";

            return "none";
        }
    }
}
