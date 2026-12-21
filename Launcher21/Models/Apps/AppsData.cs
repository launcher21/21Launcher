using Android.Content;
using Android.Content.PM;
using Android.Graphics.Drawables;
using Android.OS;
using Microsoft.Maui.ApplicationModel;
using SysEnvironment = System.Environment;

namespace Launcher21.Models.Apps
{
    // Configuration records for better organization
    internal sealed record CategoryInfo(int SortPosition, int LabelResourceId, int IconResourceId);
    internal sealed record DefaultAppConfig(string Category, bool Favorite);

    public sealed class AppSystemItem(string name, string label, Drawable icon)
    {
        public string PackageName { get; } = name ?? throw new ArgumentNullException(nameof(name));
        public string Label { get; } = label ?? throw new ArgumentNullException(nameof(label));
        public Drawable Icon { get; } = icon ?? throw new ArgumentNullException(nameof(icon));
    }

    public sealed class AppItem(
        int id,
        string label,
        string packageName,
        string category,
        int sortPosition,
        int sortPositionDefault,
        bool favorite,
        bool favoriteDefault,
        int favoritSortPosition,
        int favoritSortPositionDefault,
        bool favoriteButtonShow,
        int categorySortPosition,
        int calls,
        int notifications,
        bool isSelected)
    {
        public int ID { get; } = id;
        public string Label { get; } = label ?? string.Empty;
        public string PackageName { get; } = packageName ?? string.Empty;
        public string Category { get; set; } = category ?? "none";
        public int SortPosition { get; set; } = sortPosition;
        public int SortPositionDefault { get; set; } = sortPositionDefault;
        public bool Favorite { get; set; } = favorite;
        public bool FavoriteDefault { get; set; } = favoriteDefault;
        public int FavoriteSortPosition { get; set; } = favoritSortPosition;
        public int FavoriteSortPositionDefault { get; set; } = favoritSortPositionDefault;
        public bool FavoriteButtonShow { get; set; } = favoriteButtonShow;
        public int CategorySortPosition { get; set; } = categorySortPosition;
        public int Calls { get; set; } = calls;
        public int Notifications { get; set; } = notifications;
        public bool IsSelected { get; set; } = isSelected;
        [Newtonsoft.Json.JsonIgnore]
        public string FolderKey { get; init; } = string.Empty;
        [Newtonsoft.Json.JsonIgnore]
        public List<AppItem> FolderMembers { get; init; } = [];
        /// <summary>Member whose place the folder tile takes in every sort order.</summary>
        [Newtonsoft.Json.JsonIgnore]
        public AppItem? FolderAnchor { get; init; }
        [Newtonsoft.Json.JsonIgnore]
        public bool IsFolder => !string.IsNullOrEmpty(FolderKey);
    }

    public sealed class AppNotification(string app, string category, int notifications)
    {
        public string App { get; set; } = app ?? string.Empty;
        public string Category { get; set; } = category ?? string.Empty;
        public int Notifications { get; set; } = notifications;
    }

    public sealed class AppNotifications
    {
        private const string StorageName = "AppNotifications";
        private const string NotificationsKey = "Notifications";
        private const string LastChangeKey = "lastChange";

        public void RemoveNotifications(string app)
        {
            if (string.IsNullOrEmpty(app)) return;

            try
            {
                var notes = LoadAppNotifications();
                int originalCount = notes.Count;
                
                notes.RemoveAll(n => n.App == app);
                
                if (notes.Count != originalCount)
                    SaveAppNotifications(notes);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public List<AppNotification> LoadAppNotifications()
        {
            try
            {
                var storage = new SimpleStorage(StorageName);
                string notesJson = storage.Get(NotificationsKey, string.Empty);
                
                return string.IsNullOrEmpty(notesJson) 
                    ? [] 
                    : Newtonsoft.Json.JsonConvert.DeserializeObject<List<AppNotification>>(notesJson) ?? [];
            }
            catch (Exception)
            {
                return [];
            }
        }

        public void SaveAppNotifications(List<AppNotification> notificationList)
        {
            if (notificationList is null) return;

            try
            {
                var storage = new SimpleStorage(StorageName);
                string saveString = Newtonsoft.Json.JsonConvert.SerializeObject(notificationList);
                string currentSaved = storage.Get(NotificationsKey, string.Empty);
                
                if (currentSaved != saveString)
                {
                    storage.Put(NotificationsKey, saveString);
                    storage.Put(LastChangeKey, DateTime.Now);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public List<AppNotification> GetAppsWithNotifications(string forCategory) =>
            string.IsNullOrEmpty(forCategory) 
                ? LoadAppNotifications() 
                : LoadAppNotifications().Where(note => note.Category == forCategory).ToList();

        public List<string> GetAppNamesWithNotifications(string forCategory) =>
            GetAppsWithNotifications(forCategory).Select(note => note.App).ToList();

        public void ResetAllNotificationCounts()
        {
            try
            {
                var storage = new SimpleStorage(StorageName);
                storage.Delete(NotificationsKey);
                storage.Put(LastChangeKey, DateTime.Now);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }

    public static class DataPoolApps
    {
        private const int UpdateIntervalHours = 24;
        private const int UpdateIntervalMinutes = 1;
        private const int PoolID = 1;
        private const string DataFileName = "Apps.json";
        private const bool DoReset = false;

        public static event EventHandler<DataPoolInitEventArgs>? InitFinished;
        
        // ? Thread-Safe Properties mit backing fields
        private static DateTime _updateLastTime = DateTime.MinValue;
        private static bool _isInitialized;
        
        public static DateTime UpdateLastTime
        {
            get { lock (_lockObject) { return _updateLastTime; } }
            private set { lock (_lockObject) { _updateLastTime = value; } }
        }
        
        public static bool IsInitialized
        {
            get { lock (_lockObject) { return _isInitialized; } }
            private set { lock (_lockObject) { _isInitialized = value; } }
        }
        
        public static List<AppItem>? Apps { get; private set; }
        public static List<AppSystemItem>? SystemApps { get; private set; }

        private static readonly SemaphoreSlim _initSemaphore = new(1, 1);
        private static bool _isBlocked;
        private static DateTime _updateLastTry = DateTime.MinValue;
        private static bool _isDataChanged;
        private static bool _saveRequired;
        private static Context? _context;
        private static readonly Lock _lockObject = new();
        private static readonly Android.OS.Handler _mainHandler = new(Android.OS.Looper.MainLooper!);
        private static readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(10) };

        // Dictionary-based category mapping for O(1) lookups
        private static readonly Dictionary<string, CategoryInfo> CategoryMap = new(StringComparer.OrdinalIgnoreCase)
        {
            ["notes"] = new(100, Resource.String.NotificationsNotes, Resource.Drawable.FABNotes),
            ["alarm"] = new(100, Resource.String.NotificationsAlarms, Resource.Drawable.FABAlarm),
            ["call"] = new(100, Resource.String.NotificationsCalls, Resource.Drawable.FABPhone),
            ["message"] = new(100, Resource.String.NotificationsMessages, Resource.Drawable.FABMessage),
            ["email"] = new(100, Resource.String.NotificationsEmail, Resource.Drawable.FABEmail),
            ["socialmedia"] = new(100, Resource.String.NotificationsSocial, Resource.Drawable.FABSocialNotes),
            ["all"] = new(1, Resource.String.AppAll, Resource.Drawable.AppAll),
            ["communication"] = new(2, Resource.String.AppCommunication, Resource.Drawable.AppCommunication),
            ["productivity"] = new(3, Resource.String.AppProductivity, Resource.Drawable.AppProductivity),
            ["social"] = new(4, Resource.String.AppSocial, Resource.Drawable.AppSocial),
            ["lifestyle"] = new(5, Resource.String.AppLifestyle, Resource.Drawable.AppLifestyle),
            ["house_and_home"] = new(6, Resource.String.AppHome, Resource.Drawable.AppHome),
            ["maps_and_navigation"] = new(7, Resource.String.AppNavigation, Resource.Drawable.AppNavigation),
            ["travel_and_local"] = new(8, Resource.String.AppTravel, Resource.Drawable.AppTravel),
            ["health_and_fitness"] = new(9, Resource.String.AppHealth, Resource.Drawable.AppHealth),
            ["sports"] = new(10, Resource.String.AppSport, Resource.Drawable.AppSport),
            ["medical"] = new(11, Resource.String.AppMedical, Resource.Drawable.AppMedical),
            ["food_and_drink"] = new(12, Resource.String.AppFood, Resource.Drawable.AppFood),
            ["video_players"] = new(13, Resource.String.AppVideo, Resource.Drawable.AppVideo),
            ["music_and_audio"] = new(14, Resource.String.AppMusic, Resource.Drawable.AppMusic),
            ["entertainment"] = new(15, Resource.String.AppEntertain, Resource.Drawable.AppEntertain),
            ["photography"] = new(16, Resource.String.AppPhoto, Resource.Drawable.AppPhoto),
            ["games"] = new(17, Resource.String.AppGame, Resource.Drawable.AppGame),
            ["comics"] = new(18, Resource.String.AppComic, Resource.Drawable.AppComic),
            ["art_and_design"] = new(19, Resource.String.AppArt, Resource.Drawable.AppArt),
            ["news_and_magazines"] = new(20, Resource.String.AppNews, Resource.Drawable.AppNews),
            ["business"] = new(21, Resource.String.AppOffice, Resource.Drawable.AppOffice),
            ["education"] = new(22, Resource.String.AppLearning, Resource.Drawable.AppLearning),
            ["finance"] = new(23, Resource.String.AppFinance, Resource.Drawable.AppFinance),
            ["shopping"] = new(24, Resource.String.AppShopping, Resource.Drawable.AppShopping),
            ["dating"] = new(25, Resource.String.AppDating, Resource.Drawable.AppDating),
            ["events"] = new(26, Resource.String.AppEvent, Resource.Drawable.AppEvent),
            ["parenting"] = new(27, Resource.String.AppParent, Resource.Drawable.AppParent),
            ["personalization"] = new(28, Resource.String.AppPersonal, Resource.Drawable.AppPersonal),
            ["weather"] = new(29, Resource.String.AppWeather, Resource.Drawable.AppWeather),
            ["auto_and_vehicles"] = new(30, Resource.String.AppCar, Resource.Drawable.AppCar),
            ["beauty"] = new(31, Resource.String.AppBeauty, Resource.Drawable.AppBeauty),
            ["books_and_reference"] = new(32, Resource.String.AppBook, Resource.Drawable.AppBook),
            ["libraries_and_demo"] = new(33, Resource.String.AppLibrary, Resource.Drawable.AppLibrary),
            ["tools"] = new(34, Resource.String.AppTools, Resource.Drawable.AppTools)
        };

        // Dictionary for default app configurations
        private static readonly Dictionary<string, DefaultAppConfig> DefaultAppConfigs = new(StringComparer.OrdinalIgnoreCase)
        {
            // Business
            ["com.linkedin.android"] = new("business", false),
            ["com.microsoft.teams"] = new("business", true),
            ["us.zoom.videomeetings"] = new("business", true),
            ["com.Slack"] = new("business", true),

            // Communication
            ["com.android.chrome"] = new("communication", true),
            ["com.discord"] = new("communication", true),
            ["com.facebook.mlite"] = new("communication", true),
            ["com.facebook.orca"] = new("communication", true),
            ["com.google.android.apps.messaging"] = new("communication", true),
            ["com.google.android.apps.tachyon"] = new("communication", false),
            ["com.google.android.gm"] = new("communication", true),
            ["com.samsung.android.dialer"] = new("communication", true),
            ["com.samsung.android.messaging"] = new("communication", true),
            ["com.android.dialer"] = new("communication", true),
            ["com.google.android.dialer"] = new("communication", true),
            ["com.android.contacts"] = new("communication", true),
            ["com.android.phone"] = new("communication", true),
            ["com.android.mms"] = new("communication", true),
            ["com.huawei.contacts"] = new("communication", true),
            ["com.huawei.message"] = new("communication", true),
            ["com.oneplus.dialer"] = new("communication", true),
            ["com.oneplus.mms"] = new("communication", true),
            ["com.coloros.contacts"] = new("communication", true),
            ["com.coloros.mms"] = new("communication", true),
            ["com.miui.contacts"] = new("communication", true),
            ["com.android.incallui"] = new("communication", true),
            ["com.sonyericsson.android.socialphonebook"] = new("communication", true),
            ["com.lge.phone"] = new("communication", true),
            ["com.motorola.dialer"] = new("communication", true),
            ["com.motorola.messaging"] = new("communication", true),
            ["com.sec.android.app.sbrowser"] = new("communication", false),
            ["org.telegram.messenger"] = new("communication", true),
            ["org.thoughtcrime.securesms"] = new("communication", true),
            ["ch.threema.app"] = new("communication", true),
            ["com.whatsapp"] = new("communication", true),
            ["com.wire"] = new("communication", true),
            ["com.skype.raider"] = new("communication", false),
            ["com.viber.voip"] = new("communication", false),
            ["jp.naver.line.android"] = new("communication", false),
            ["com.tencent.mm"] = new("communication", true),
            ["com.kakao.talk"] = new("communication", true),
            ["im.vector.app"] = new("communication", true),
            ["com.google.android.apps.dynamite"] = new("communication", false),
            ["com.imo.android.imoim"] = new("communication", false),
            ["org.mozilla.firefox"] = new("communication", true),

            // Education
            ["com.pluralsight"] = new("education", false),
            ["com.samsung.sree"] = new("education", false),
            ["com.duolingo"] = new("education", true),

            // Entertainment
            ["com.amazon.avod.thirdpartyclient"] = new("entertainment", true),
            ["com.disney.disneyplus"] = new("entertainment", true),
            ["com.hbo.hbonow"] = new("entertainment", false),
            ["com.netflix.mediaclient"] = new("entertainment", true),
            ["com.samsung.android.app.spage"] = new("entertainment", false),
            ["com.samsung.android.tvplus"] = new("entertainment", false),
            ["tv.twitch.android.app"] = new("entertainment", false),
            ["com.zhiliaoapp.musically"] = new("entertainment", true),

            // Finance
            ["com.paypal.android.p2pmobile"] = new("finance", true),
            ["com.samsung.android.spay"] = new("finance", false),

            // Health & Fitness
            ["com.google.android.apps.fitness"] = new("health_and_fitness", false),
            ["com.sec.android.app.shealth"] = new("health_and_fitness", false),
            ["com.strava"] = new("health_and_fitness", true),
            ["com.myfitnesspal.android"] = new("health_and_fitness", false),

            // House & Home (Smart Home)
            ["com.amazon.dee.app"] = new("house_and_home", true),
            ["com.arlo.app"] = new("house_and_home", true),
            ["com.philips.lighting.hue2"] = new("house_and_home", true),
            ["com.osram.lightify"] = new("house_and_home", false),
            ["com.tuya.smartlife"] = new("house_and_home", true),
            ["com.samsung.android.oneconnect"] = new("house_and_home", true),
            ["cloud.shelly.smartcontrol"] = new("house_and_home", true),
            ["allterco.bg.shelly"] = new("house_and_home", true),
            ["ca.cgagnier.wlednativeandroid"] = new("house_and_home", true),

            // Tools (Voice Assistant)
            ["com.samsung.android.bixby.agent"] = new("tools", false),

            // Music & Audio
            ["com.amazon.mp3"] = new("music_and_audio", false),
            ["com.google.android.apps.youtube.music"] = new("music_and_audio", true),
            ["com.google.android.music"] = new("music_and_audio", false),
            ["com.outloud.outloud"] = new("music_and_audio", false),
            ["com.shazam.android"] = new("music_and_audio", false),
            ["com.spotify.music"] = new("music_and_audio", true),
            ["tunein.player"] = new("music_and_audio", false),

            // Photography
            ["com.google.android.apps.photos"] = new("photography", true),
            ["com.sec.android.gallery3d"] = new("photography", true),
            ["com.sec.android.app.camera"] = new("photography", true),

            // Productivity
            ["com.adobe.reader"] = new("productivity", false),
            ["com.google.android.calendar"] = new("productivity", true),
            ["com.google.android.apps.docs"] = new("productivity", false),
            ["com.google.android.keep"] = new("productivity", true),
            ["com.microsoft.office.excel"] = new("productivity", false),
            ["com.microsoft.office.officehubrow"] = new("productivity", false),
            ["com.microsoft.office.outlook"] = new("productivity", true),
            ["com.microsoft.office.word"] = new("productivity", false),
            ["com.microsoft.skydrive"] = new("productivity", false),
            ["com.samsung.android.calendar"] = new("productivity", true),
            ["com.samsung.android.app.notes"] = new("productivity", false),
            ["works.jubilee.timetree"] = new("productivity", false),

            // Shopping
            ["com.amazon.mShop.android.shopping"] = new("shopping", false),
            ["com.ebay.mobile"] = new("shopping", false),

            // Social
            ["com.facebook.katana"] = new("social", true),
            ["com.instagram.android"] = new("social", true),
            ["com.pinterest"] = new("social", false),
            ["com.reddit.frontpage"] = new("social", false),
            ["com.samsung.android.app.contacts"] = new("social", true),
            ["com.snapchat.android"] = new("social", true),
            ["com.twitter.android"] = new("social", true),

            // Tools
            ["com.android.settings"] = new("tools", false),
            ["com.android.vending"] = new("tools", true),
            ["com.google.android.apps.authenticator2"] = new("tools", false),
            ["com.google.android.googlequicksearchbox"] = new("tools", false),
            ["com.samsung.android.app.watchmanager"] = new("tools", false),
            ["com.samsung.android.game.gamehome"] = new("tools", false),
            ["com.samsung.android.samsungpass"] = new("tools", false),
            ["com.samsung.android.voc"] = new("tools", false),
            ["com.sec.android.app.clockpackage"] = new("tools", false),
            ["com.sec.android.app.myfiles"] = new("tools", false),
            ["com.sec.android.app.popupcalculator"] = new("tools", true),
            ["com.sec.android.app.samsungapps"] = new("tools", false),
            ["com.sec.android.app.voicenote"] = new("tools", false),
            ["com.samsung.android.arzone"] = new("tools", false),
            ["com.samsung.android.app.tips"] = new("tools", false),

            // Travel & Local
            ["com.google.android.apps.maps"] = new("travel_and_local", true),
            ["com.waze"] = new("travel_and_local", true),
            ["com.ubercab"] = new("travel_and_local", true),
            ["com.booking"] = new("travel_and_local", false),
            ["com.airbnb.android"] = new("travel_and_local", false),

            // Video Players
            ["com.google.android.videos"] = new("video_players", false),
            ["com.google.android.youtube"] = new("video_players", true),

            // Dating
            ["com.tinder"] = new("dating", true),
            ["com.bumble.app"] = new("dating", false),

            // Books & Reference
            ["com.amazon.kindle"] = new("books_and_reference", true)
        };

        // Optimized category methods using Dictionary
        private static int GetCategorySortPosition(string category) =>
            CategoryMap.TryGetValue(category, out var info) ? info.SortPosition : 100;

        public static string GetCategoryLabel(string category)
        {
            var ctx = _context ?? Android.App.Application.Context;
            if (CategoryMap.TryGetValue(category, out var info))
                return ctx.GetString(info.LabelResourceId);
            return CustomAppCategories.Load().FirstOrDefault(c => c.Key == category)?.Name
                ?? ctx.GetString(Resource.String.AppTools);
        }

        public static Drawable GetCategoryIcon(string category)
        {
            var ctx = _context ?? Android.App.Application.Context;
            return CategoryMap.TryGetValue(category, out var info)
                ? ctx.GetDrawable(info.IconResourceId)!
                : ctx.GetDrawable(Resource.Drawable.AppTools)!;
        }

        public static int GetCategoryIconResourceId(string category)
        {
            return CategoryMap.TryGetValue(category, out var info)
                ? info.IconResourceId
                : Resource.Drawable.AppTools;
        }

        // Optimized GetCategorySelectionBoxList using LINQ
        public static List<SimpleSelectionBoxItem> GetCategorySelectionBoxList(bool includeAll = true)
        {
            var items = new List<SimpleSelectionBoxItem>();

            if (includeAll)
                items.Add(new SimpleSelectionBoxItem(1, GetCategoryLabel("all"), "all", false, GetCategoryIcon("all")));

            var appCategories = CategoryMap
                .Where(kvp => kvp.Value.SortPosition < 100 && kvp.Key != "all")
                .OrderBy(kvp => kvp.Value.SortPosition);

            foreach (var (key, value) in appCategories)
            {
                items.Add(new SimpleSelectionBoxItem(
                    value.SortPosition,
                    GetCategoryLabel(key),
                    key,
                    false,
                    GetCategoryIcon(key)));
            }

            items.AddRange(CustomAppCategories.Load().Select(category => new SimpleSelectionBoxItem(
                category.Id, category.Name, category.Key, image: GetCategoryIcon(category.Key))));
            return items;
        }

        public static List<AppCategory> GetDefaultCategories()
        {
            return CategoryMap
                .Where(kvp => kvp.Value.SortPosition < 100)
                .OrderBy(kvp => kvp.Value.SortPosition)
                .Select(kvp => new AppCategory(
                    kvp.Value.SortPosition,
                    kvp.Key,
                    GetCategoryLabel(kvp.Key),
                    GetCategoryIconResourceId(kvp.Key)))
                .ToList();
        }

        // Optimized SetDefaultFavoriteAndCategory using Dictionary
        private static void SetDefaultFavoriteAndCategory(AppItem forApp)
        {
            if (DefaultAppConfigs.TryGetValue(forApp.PackageName, out var config))
            {
                forApp.Category = config.Category;
                forApp.Favorite = config.Favorite;
            }
            else
            {
                forApp.Category = "none";
                forApp.Favorite = false;
            }
        }

        // Async File I/O
        private static async Task SaveData(string fileName, List<AppItem> listToSave)
        {
            if (listToSave is not { Count: > 0 }) return;

            try
            {
                foreach (var app in listToSave)
                    app.IsSelected = false;

                string data = Newtonsoft.Json.JsonConvert.SerializeObject(listToSave);
                string filePath = Path.Combine(SysEnvironment.GetFolderPath(SysEnvironment.SpecialFolder.ApplicationData), fileName);

                await File.WriteAllTextAsync(filePath, data);
                
                // ? Thread-Safe: Reset _saveRequired under lock
                lock (_lockObject)
                {
                    _saveRequired = false;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static async Task<List<AppItem>> ReadDataAsync(string fileName, bool resetToDefault = false)
        {
            try
            {
                if (resetToDefault || !IsFilePresent(fileName))
                {
                    var retList = GetCurrentApps();
                    await SaveData(fileName, retList);
                    return retList;
                }

                string filePath = Path.Combine(SysEnvironment.GetFolderPath(SysEnvironment.SpecialFolder.ApplicationData), fileName);
                string response = await File.ReadAllTextAsync(filePath);
                
                return Newtonsoft.Json.JsonConvert.DeserializeObject<List<AppItem>>(response) ?? [];
            }
            catch (Exception)
            {
                return [];
            }
        }

        // Optimized IsDataChanged for better compatibility
        private static bool IsDataChanged(List<AppItem>? oldList, List<AppItem>? newList)
        {
            if (oldList is null || newList is null || oldList.Count != newList.Count)
                return true;

            for (int i = 0; i < oldList.Count; i++)
            {
                if (oldList[i].PackageName != newList[i].PackageName)
                    return true;
            }

            return false;
        }

        // Simplified AppIsVisible
        public static bool AppIsVisible(string packageName) =>
            Apps?.Find(x => x.PackageName == packageName) is not null;

        public static async Task Init(bool forceInit = false)
        {
            if (!await _initSemaphore.WaitAsync(0))
            {
                // A pending reload (e.g. app installed/uninstalled) must not be dropped just because
                // another init is running: the running one may already have read the flag.
                if (!new SimpleStorage("Apps").Get("AppsChanged", false))
                {
                    // Already initializing - trigger event with current state
                    TriggerInitFinishedEvent();
                    return;
                }

                await _initSemaphore.WaitAsync();
            }

            try
            {
                _context = Android.App.Application.Context;
                
                var settings = new SimpleStorage("Apps");
                bool reloadRequired = settings.Get("AppsChanged", false);
                
                if (ShouldReload(forceInit, reloadRequired))
                {
                    // ? Thread-Safe: Set _updateLastTry
                    lock (_lockObject)
                    {
                        _updateLastTry = DateTime.Now;
                    }
                    
                    settings.Put("AppsChanged", false);
                    await LoadApps();
                }
                else if (Apps is null)
                {
                    // First time - load apps even without forceInit
                    await LoadApps();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            finally
            {
                TriggerInitFinishedEvent();
                _initSemaphore.Release();
            }
        }

        private static bool ShouldReload(bool forceInit, bool reloadRequired)
        {
            // ? Thread-Safe: Read state variables under lock
            bool isInitialized;
            DateTime updateLastTry;
            DateTime updateLastTime;
            lock (_lockObject)
            {
                isInitialized = _isInitialized;
                updateLastTry = _updateLastTry;
                updateLastTime = _updateLastTime;
            }
            
            // ? FIX: Improved update logic (same as Weather/News)
            // 1. Always update if not initialized or reload required
            // 2. Update if more than UpdateIntervalHours since LAST SUCCESSFUL update
            // 3. Allow forced updates with cooldown
            // FIX: Use _updateLastTry for cooldown ("when did we last check?"),
            // not _updateLastTime ("when did data last change?").
            var hoursSinceLastTry = (DateTime.Now - updateLastTry).TotalHours;
            var minutesSinceLastTry = (DateTime.Now - updateLastTry).TotalMinutes;

            bool shouldUpdate = !isInitialized || 
                             reloadRequired ||
                             hoursSinceLastTry >= UpdateIntervalHours ||
                             (forceInit && minutesSinceLastTry >= UpdateIntervalMinutes);
            
            
            return shouldUpdate;
        }

        private static void TriggerInitFinishedEvent()
        {
            try
            {
                bool initResult;
                bool dataChanged;
                DateTime lastUpdate;
                
                // ? Thread-Safe: Read all state under ONE lock
                lock (_lockObject)
                {
                    _isInitialized = Apps?.Count > 0;
                    initResult = _isInitialized;
                    dataChanged = _isDataChanged;
                    lastUpdate = _updateLastTime;
                    _isDataChanged = false; // Reset after reading
                }
                
                // Always invoke on UI thread for consistency
                _mainHandler.Post(() =>
                {
                    try
                    {
                        InitFinished?.Invoke(Android.App.Application.Context, 
                            new DataPoolInitEventArgs(PoolID, "apps", initResult, dataChanged, lastUpdate));
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static void Dispose()
        {
            bool acquired = false;
            try
            {
                acquired = _initSemaphore.Wait(TimeSpan.FromSeconds(5));
                CheckToSave();

                lock (_lockObject)
                {
                    Apps?.Clear();
                    Apps = null;
                    SystemApps?.Clear();
                    SystemApps = null;
                    _isInitialized = false;
                    _updateLastTime = DateTime.MinValue;
                    _updateLastTry = DateTime.MinValue;
                    _isDataChanged = false;
                    _saveRequired = false;
                    _isBlocked = false;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            finally
            {
                if (acquired)
                    _initSemaphore.Release();
            }
        }

        public static void CheckToSave()
        {
            // ? Thread-Safe: Check state under lock
            bool isInitialized;
            bool saveRequired;
            lock (_lockObject)
            {
                isInitialized = _isInitialized;
                saveRequired = _saveRequired;
            }
            
            if (isInitialized && saveRequired && Apps is not null)
            {
                try
                {
                    SaveDataSync(DataFileName, Apps);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
        }

        // Synchronous wrapper for CheckToSave to avoid fire-and-forget issues
        private static void SaveDataSync(string fileName, List<AppItem> listToSave)
        {
            if (listToSave is not { Count: > 0 }) return;

            try
            {
                foreach (var app in listToSave)
                    app.IsSelected = false;

                string data = Newtonsoft.Json.JsonConvert.SerializeObject(listToSave);
                string filePath = Path.Combine(SysEnvironment.GetFolderPath(SysEnvironment.SpecialFolder.ApplicationData), fileName);

                File.WriteAllText(filePath, data);
                
                // ? Thread-Safe: Reset _saveRequired under lock
                lock (_lockObject)
                {
                    _saveRequired = false;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static List<AppSystemItem> GetAppsFromSystem()
        {
            try
            {
                var context = Android.App.Application.Context;
                var packageManager = context.PackageManager;
                var intent = new Intent(Intent.ActionMain, null);
                intent.AddCategory(Intent.CategoryLauncher);

                var launchableApps = packageManager?.QueryIntentActivities(intent, 0);
                if (launchableApps is null) return [];

                string? launcherPackage = context.PackageName;
                if (launcherPackage is null) return [];

                var appItems = new List<AppSystemItem>(launchableApps.Count);
                int iconSize = Launcher21.Helpers.IconRasterizer.AppIconSize;
                var cacheKeys = new List<(string, long)>(launchableApps.Count);

                foreach (var app in launchableApps)
                {
                    if (app.ActivityInfo?.PackageName != launcherPackage && packageManager is not null)
                    {
                        try
                        {
                            var packageName = app.ActivityInfo?.PackageName;
                            var label = app.LoadLabel(packageManager);
                            if (packageName is null || label is null) continue;

                            long stamp = GetPackageStamp(packageManager, packageName);
                            cacheKeys.Add((packageName, stamp));

                            // Small rasterized copy from the disk cache; LoadIcon (and its large
                            // AdaptiveIconDrawable layers) is only needed after install/update.
                            var smallIcon = Launcher21.Helpers.IconRasterizer.GetCachedAppIcon(
                                packageName, stamp, iconSize, () => app.LoadIcon(packageManager));
                            if (smallIcon is not null)
                                appItems.Add(new AppSystemItem(packageName, label, smallIcon));
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    }
                }

                Launcher21.Helpers.IconRasterizer.CleanupAppIconCache(cacheKeys, iconSize);
                return appItems;
            }
            catch (Exception)
            {
                return [];
            }
        }

        private static long GetPackageStamp(PackageManager packageManager, string packageName)
        {
            try
            {
                var info = packageManager.GetPackageInfo(packageName, 0);
                return info?.LastUpdateTime ?? 0;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        private static List<AppItem> GetCurrentApps()
        {
            try
            {
                SystemApps = GetAppsFromSystem();
                var appList = new List<AppItem>(SystemApps.Count);

                for (int i = 0; i < SystemApps.Count; i++)
                {
                    var systemApp = SystemApps[i];
                    var appItem = new AppItem(i + 1, systemApp.Label, systemApp.PackageName, 
                        "none", 0, 0, false, false, 0, 0, true, 0, 0, 0, false);
                    SetDefaultFavoriteAndCategory(appItem);
                    appList.Add(appItem);
                }

                return appList;
            }
            catch (Exception)
            {
                return [];
            }
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Drawable> FallbackIconCache = new();
        private static List<AppSystemItem>? _iconIndexSource;
        private static Dictionary<string, Drawable> _iconIndex = [];

        public static Drawable? GetAppIcon(string packageName)
        {
            try
            {
                var systemApps = SystemApps;
                if (systemApps is not null)
                {
                    if (!ReferenceEquals(_iconIndexSource, systemApps) || _iconIndex.Count != systemApps.Count)
                    {
                        var index = new Dictionary<string, Drawable>(systemApps.Count);
                        foreach (var item in systemApps.ToArray())
                            index.TryAdd(item.PackageName, item.Icon);
                        _iconIndex = index;
                        _iconIndexSource = systemApps;
                    }
                    if (_iconIndex.TryGetValue(packageName, out var indexed))
                        return indexed;
                }

                if (FallbackIconCache.TryGetValue(packageName, out var cached))
                    return cached;

                var raw = _context?.PackageManager?.GetApplicationIcon(packageName);
                var icon = raw is null ? null : Launcher21.Helpers.IconRasterizer.Rasterize(raw, Launcher21.Helpers.IconRasterizer.AppIconSize);
                if (icon is not null)
                    FallbackIconCache[packageName] = icon;
                return icon;
            }
            catch (Exception)
            {
                return _context?.GetDrawable(Resource.Drawable.AppTools);
            }
        }

        private static async Task LoadApps()
        {
            try
            {
                var newApps = await ReadDataAsync(DataFileName, DoReset).ConfigureAwait(false);
                bool dataChanged = IsDataChanged(Apps, newApps);

                // Atomare List-Ersetzung unter EINEM Lock
                lock (_lockObject)
                {
                    _isDataChanged = dataChanged;

                    if (Apps is null)
                    {
                        Apps = newApps;
                    }
                    else
                    {
                        Apps.Clear();
                        Apps.AddRange(newApps);
                    }

                    _isInitialized = Apps?.Count > 0;
                    if (dataChanged)
                    {
                        _updateLastTime = DateTime.Now;
                    }
                    _isBlocked = false;
                }

                await CheckAppsStillAvailableAndCategories(false).ConfigureAwait(false);
            }
            catch (Exception)
            {
                lock (_lockObject)
                {
                    _isBlocked = false;
                }
            }
        }

        public static List<AppItem> GetApps()
        {
            // ? Thread-Safe: Return defensive copy instead of direct reference
            lock (_lockObject)
            {
                if (_isBlocked || Apps is null)
                    return [];
                
                return new List<AppItem>(Apps);
            }
        }

        public static void SortOrderSet(List<int> sortedIDs, bool forFavorites = false, string forCategory = "")
        {
            bool isBlocked;
            lock (_lockObject)
            {
                isBlocked = _isBlocked;
            }
            
            if (isBlocked || Apps is null || sortedIDs is null) return;

            try
            {
                if (forFavorites)
                    SetFavoriteSortOrder(sortedIDs);
                else if (!string.IsNullOrEmpty(forCategory))
                    SetCategorySortOrder(sortedIDs, forCategory);
                else
                    SetGeneralSortOrder(sortedIDs);

                // ? Thread-Safe: Update state under lock
                lock (_lockObject)
                {
                    _updateLastTime = DateTime.Now;
                    _saveRequired = true;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void SetFavoriteSortOrder(List<int> sortedIDs)
        {
            // Create lookup dictionary for O(1) access instead of O(n) Find()
            var idToPosition = sortedIDs
                .Select((id, index) => (id, index))
                .ToDictionary(x => x.id, x => x.index);

            List<AppItem> snapshot;
            lock (_lockObject)
            {
                if (Apps is null) return;
                snapshot = new List<AppItem>(Apps);
            }

            foreach (var app in snapshot)
            {
                app.FavoriteSortPosition = idToPosition.TryGetValue(app.ID, out var pos) ? pos : 1000;
            }
        }

        private static void SetCategorySortOrder(List<int> sortedIDs, string category)
        {
            string categoryLower = category.ToLower();

            // Create lookup dictionary for O(1) access
            var idToPosition = sortedIDs
                .Select((id, index) => (id, index))
                .ToDictionary(x => x.id, x => x.index);

            List<AppItem> snapshot;
            lock (_lockObject)
            {
                if (Apps is null) return;
                snapshot = new List<AppItem>(Apps);
            }

            foreach (var app in snapshot.Where(a => a.Category.Equals(categoryLower, StringComparison.OrdinalIgnoreCase)))
            {
                app.CategorySortPosition = idToPosition.TryGetValue(app.ID, out var pos) ? pos : 1000;
            }
        }

        private static void SetGeneralSortOrder(List<int> sortedIDs)
        {
            // Create lookup dictionary for O(1) access
            var idToPosition = sortedIDs
                .Select((id, index) => (id, index))
                .ToDictionary(x => x.id, x => x.index);

            List<AppItem> snapshot;
            lock (_lockObject)
            {
                if (Apps is null) return;
                snapshot = new List<AppItem>(Apps);
            }

            foreach (var app in snapshot)
            {
                app.SortPosition = idToPosition.TryGetValue(app.ID, out var pos) ? pos : 1000;
            }
        }

        public static void SortOrderReset(bool onlyForFavorites = false, bool onlyForCategories = false)
        {
            bool isBlocked;
            lock (_lockObject)
            {
                isBlocked = _isBlocked;
            }
            
            if (isBlocked || Apps is null) return;

            try
            {
                if (onlyForFavorites)
                {
                    foreach (var app in Apps)
                        app.FavoriteSortPosition = app.FavoriteSortPositionDefault;
                }
                else if (onlyForCategories)
                {
                    foreach (var app in Apps)
                        app.CategorySortPosition = app.SortPositionDefault;
                }
                else
                {
                    foreach (var app in Apps)
                    {
                        app.SortPosition = app.SortPositionDefault;
                        app.CategorySortPosition = app.SortPositionDefault;
                        app.FavoriteSortPosition = app.FavoriteSortPositionDefault;
                    }
                }

                // ? Thread-Safe: Update state under lock
                lock (_lockObject)
                {
                    _updateLastTime = DateTime.Now;
                    _saveRequired = true;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static bool FavoriteSet(int appID, bool isFavorite)
        {
            bool isBlocked;
            lock (_lockObject)
            {
                isBlocked = _isBlocked;
            }
            
            if (isBlocked || Apps is null) return false;

            try
            {
                var app = Apps.Find(x => x.ID == appID);
                if (app is not null)
                {
                    app.Favorite = isFavorite;
                    
                    // ? Thread-Safe: Update state under lock
                    lock (_lockObject)
                    {
                        _updateLastTime = DateTime.Now;
                        _saveRequired = true;
                    }
                    
                    return app.Favorite;
                }
                return false;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static void FavoritesReset()
        {
            bool isBlocked;
            lock (_lockObject)
            {
                isBlocked = _isBlocked;
            }
            
            if (isBlocked || Apps is null) return;

            try
            {
                foreach (var app in Apps)
                    app.Favorite = app.FavoriteDefault;
                
                // ? Thread-Safe: Update state under lock
                lock (_lockObject)
                {
                    _updateLastTime = DateTime.Now;
                    _saveRequired = true;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static int CallsIncrement(int appID, bool checkInfluenceOnSortOrder, ref bool changeToSortOrderByUsage)
        {
            if (Apps is null) return 0;

            try
            {
                int currentPosition = checkInfluenceOnSortOrder ? GetAppPositionByUsage(appID) : 0;

                var app = Apps.Find(x => x.ID == appID);
                if (app is null) return 0;

                app.Calls++;
                
                // ? Thread-Safe: Update _saveRequired under lock
                lock (_lockObject)
                {
                    _saveRequired = true;
                }

                if (checkInfluenceOnSortOrder)
                {
                    int newPosition = GetAppPositionByUsage(appID);
                    changeToSortOrderByUsage = currentPosition != newPosition;
                }

                return app.Calls;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        private static int GetAppPositionByUsage(int appID) =>
            Apps!.Select(a => new { a.ID, a.Calls })
                .OrderByDescending(a => a.Calls)
                .ToList()
                .FindIndex(x => x.ID == appID);

        public static void CallsReset()
        {
            if (Apps is null) return;

            try
            {
                foreach (var app in Apps)
                    app.Calls = 0;
                
                // ? Thread-Safe: Update state under lock
                lock (_lockObject)
                {
                    _updateLastTime = DateTime.Now;
                    _saveRequired = true;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static void CategorySet(int appID, string newCategory)
        {
            bool isBlocked;
            lock (_lockObject)
            {
                isBlocked = _isBlocked;
            }
            
            if (isBlocked || Apps is null) return;

            try
            {
                var app = Apps.Find(x => x.ID == appID);
                if (app is not null)
                {
                    app.Category = newCategory;
                    
                    // ? Thread-Safe: Update _saveRequired under lock
                    lock (_lockObject)
                    {
                        _saveRequired = true;
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static int GetNextID() =>
            Apps is null || Apps.Count == 0 ? 1 : Apps.Max(x => x.ID) + 1;

        public static List<AppCategory> GetAppCategoriesAvailable()
        {
            try
            {
                var customCategories = CustomAppCategories.Load();
                if (Apps is null || Apps.Count == 0)
                {
                    var defaults = GetDefaultCategories();
                    defaults.AddRange(customCategories.Select(c => new AppCategory(c.Id, c.Key, c.Name, Resource.Drawable.AppTools)));
                    return defaults;
                }

                // Start with "all" category
                var retList = new List<AppCategory> 
                { 
                    new(GetCategorySortPosition("all"), "all", GetCategoryLabel("all"), GetCategoryIconResourceId("all"), true) 
                };

                // Get unique categories from apps using LINQ
                var uniqueCategories = Apps
                    .Select(app => string.IsNullOrEmpty(app.Category) || app.Category == "none" ? "all" : app.Category.ToLower())
                    .Where(cat => cat != "all" && !customCategories.Any(c => c.Key == cat))
                    .Distinct()
                    .OrderBy(GetCategorySortPosition)
                    .Select(cat => new AppCategory(
                        GetCategorySortPosition(cat),
                        cat,
                        GetCategoryLabel(cat),
                        GetCategoryIconResourceId(cat),
                        false));

                retList.AddRange(uniqueCategories);
                if (retList.Count == 1) retList = GetDefaultCategories();
                retList.AddRange(customCategories.Select(c => new AppCategory(c.Id, c.Key, c.Name, Resource.Drawable.AppTools)));
                return retList;
            }
            catch (Exception ex)
            {
                AppLog.Swallowed(ex);
                throw;
            }
        }

        public static async Task<int> CheckAppsStillAvailableAndCategories(bool immediately = false)
        {
            try
            {
                int retVal = 0;
                bool doCategoryCheck = false;
                bool listChanged = false;
                var storageAppsSettings = new SimpleStorage("Apps");
                DateTime LastCatCheck = storageAppsSettings.Get("AppLastCategoryCheck", DateTime.MinValue);

                SystemApps = GetAppsFromSystem();

                // Check for new Apps
                if (SystemApps.Count > 0)
                {
                    foreach (var myApp in SystemApps)
                    {
                        if (Apps!.Find(x => x.PackageName == myApp.PackageName) is null)
                        {
                            var newApp = new AppItem(GetNextID(), myApp.Label, myApp.PackageName, 
                                "none", 0, 0, false, false, 0, 0, true, 0, 0, 0, false);
                            SetDefaultFavoriteAndCategory(newApp);
                            Apps.Add(newApp);
                            listChanged = true;

                            // ? Thread-Safe: Update _saveRequired unter lock
                            lock (_lockObject)
                            {
                                _saveRequired = true;
                            }
                        }
                    }
                }

                // Check for unset Categories
                if (immediately || LastCatCheck.AddDays(1) < DateTime.Now)
                {
                    doCategoryCheck = true;

                    if (ConnectivityCheck.GetNetworkStatus() != ConnectivityCheck.CurrentNetworkState.WiFi)
                        doCategoryCheck = false;
                }

                if (doCategoryCheck && immediately)
                {
                    Platform.CurrentActivity?.RunOnUiThread(() =>
                    {
                        Toast.MakeText(Android.App.Application.Context, 
                            Android.App.Application.Context.Resources?.GetString(Resource.String.AppGroupAutoReasignBackgroundMessage), 
                            ToastLength.Long)?.Show();
                    });
                }
                else
                {
                    retVal = 1;
                }

                // Check for uninstalled Apps
                for (int i = Apps!.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        if (SystemApps.Find(x => x.PackageName == Apps[i].PackageName) is null)
                        {
                            Apps.RemoveAt(i);
                            listChanged = true;

                            // ? Thread-Safe: Update _saveRequired unter lock
                            lock (_lockObject)
                            {
                                _saveRequired = true;
                            }
                        }
                        else
                        {
                            // Stufe 2+3: Offline – immer für Apps ohne Kategorie
                            if (Apps[i].Category == "none")
                            {
                                string offlineCategory = GetAppCategoryOffline(Apps[i].PackageName);
                                if (offlineCategory != "none")
                                {
                                    Apps[i].Category = offlineCategory;
                                    listChanged = true;
                                    lock (_lockObject)
                                    {
                                        _updateLastTime = DateTime.Now;
                                        _saveRequired = true;
                                    }
                                }
                            }

                            // Stufe 4+5: Online – nur bei WLAN + täglichem Check
                            if (doCategoryCheck && (immediately || Apps[i].Category == "none"))
                            {
                                string onlineCategory = await GetAppCategoryOnlineAsync(Apps[i].PackageName);
                                if (onlineCategory != "none" && onlineCategory != Apps[i].Category)
                                {
                                    Apps[i].Category = onlineCategory;
                                    listChanged = true;
                                    lock (_lockObject)
                                    {
                                        _updateLastTime = DateTime.Now;
                                        _saveRequired = true;
                                    }
                                }
                            }
                        }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }

                if (doCategoryCheck && _saveRequired)
                    storageAppsSettings.Put("AppLastCategoryCheck", DateTime.Today);
                
                // ? Thread-Safe: Check _saveRequired under lock before saving
                bool shouldSave;
                lock (_lockObject)
                {
                    shouldSave = _saveRequired;
                }
                
                if (shouldSave)
                {
                    await SaveData(DataFileName, Apps);
                    
                    lock (_lockObject)
                    {
                        _updateLastTime = DateTime.Now;
                    }
                }

                // LoadApps compares against the saved file, which still contains removed apps;
                // only this check detects them, so it must report the change to the listeners.
                if (listChanged)
                {
                    lock (_lockObject)
                    {
                        _isDataChanged = true;
                        _updateLastTime = DateTime.Now;
                    }
                }

                return retVal;
            }
            catch (Exception)
            {
                return -1;
            }
        }

        // Stufe 2+3: Offline-Kategorisierung (kein Netzwerk nötig)
        private static string GetAppCategoryOffline(string packageName)
        {
            // Stufe 2: Android PackageManager (Category + Permissions)
            string category = GetCategoryFromPackageManager(packageName);
            if (category != "none") return category;

            // Stufe 3: Lokale Heuristik (Package-Name-Muster)
            return GetCategoryFromHeuristic(packageName);
        }

        // Stufe 4+5: Online-Kategorisierung (Netzwerk erforderlich)
        private static async Task<string> GetAppCategoryOnlineAsync(string packageName)
        {
            try
            {
                // Stufe 4: F-Droid JSON API
                string category = await GetCategoryFromFDroid(packageName);
                if (category != "none") return category;

                // Stufe 5: Google Play Store HTML (letzter Ausweg)
                return await GetCategoryFromGooglePlayWeb(packageName);
            }
            catch (Exception)
            {
                return "none";
            }
        }

        private static string GetCategoryFromPackageManager(string appName)
        {
            try
            {
                var context = Android.App.Application.Context;
                if (context?.PackageManager is null)
                    return "none";

                var appInfo = context.PackageManager.GetApplicationInfo(appName, 0);
                if (appInfo is null)
                    return "none";

                // Category property might not be set (returns -1 or Undefined)
                if (appInfo.Category < 0 || appInfo.Category == ApplicationCategories.Undefined)
                    return "none";

                string categoryFromEnum = appInfo.Category switch
                {
                    ApplicationCategories.Accessibility when Build.VERSION.SdkInt >= BuildVersionCodes.S => "tools",
                    ApplicationCategories.Audio => "music_and_audio",
                    ApplicationCategories.Game => "games",
                    ApplicationCategories.Image => "photography",
                    ApplicationCategories.Maps => "maps_and_navigation",
                    ApplicationCategories.News => "news_and_magazines",
                    ApplicationCategories.Productivity => "productivity",
                    ApplicationCategories.Social => "social",
                    ApplicationCategories.Video => "video_players",
                    _ => "none"
                };

                if (categoryFromEnum != "none") return categoryFromEnum;

                // Permissions als zusätzliche Kategorie-Hinweise
                try
                {
                    var packageInfo = context.PackageManager.GetPackageInfo(appName, PackageInfoFlags.Permissions);
                    return GetCategoryFromPermissions(packageInfo?.RequestedPermissions?.ToArray());
                }
                catch (Exception)
                {
                    return "none";
                }
            }
            catch (Exception)
            {
                return "none";
            }
        }

        private static string GetCategoryFromPermissions(string[]? permissions)
        {
            if (permissions is null || permissions.Length == 0) return "none";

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

        private static string GetCategoryFromHeuristic(string packageName)
        {
            string p = packageName.ToLower();

            bool Has(params string[] keywords) => keywords.Any(p.Contains);

            if (Has("camera", "photo", "gallery", "scanner", "selfie")) return "photography";
            if (Has("music", "audio", "radio", "podcast", "sound", "tune", "spotify", "player")) return "music_and_audio";
            if (Has("video", "movie", "stream", "tube", "flix", "netflix", "youtube")) return "video_players";
            if (Has("game", "chess", "puzzle", "arcade", "casino", "rpg")) return "games";
            if (Has(".map", "navigation", ".gps", "route", "transit", "uber", "taxi", "maps")) return "maps_and_navigation";
            if (Has("mail", "email", "gmail", "outlook", "inbox")) return "communication";
            if (Has("chat", "messenger", ".sms", "dialer", "phone", "whatsapp", "telegram", "signal", "viber")) return "communication";
            if (Has("news", "magazine", ".rss", "feed", "article", "journal")) return "news_and_magazines";
            if (Has("weather", "forecast", "meteo")) return "weather";
            if (Has("bank", "finance", "money", "wallet", "budget", "stock", "invest", "paypal", "pay")) return "finance";
            if (Has("shop", "store", "market", "amazon", "ebay", "kaufen")) return "shopping";
            if (Has("health", "fitness", "workout", "gym", ".run", "sport", "training", "diet", "calorie")) return "health_and_fitness";
            if (Has("calendar", ".note", ".todo", "task", "reminder", "office", ".doc", ".pdf")) return "productivity";
            if (Has("facebook", "instagram", "twitter", "tiktok", "snapchat", "reddit", "pinterest")) return "social";
            if (Has("travel", "hotel", "flight", "booking", "airbnb", "trip")) return "travel_and_local";
            if (Has("food", "recipe", "restaurant", "delivery", "cook", "drink")) return "food_and_drink";
            if (Has("book", "read", "ebook", "kindle", "library")) return "books_and_reference";
            if (Has("education", "learn", "school", "study", "language", "course")) return "education";
            if (Has("smart", ".iot", ".hue", "nest", "thermostat", "homekit")) return "house_and_home";
            if (Has("setting", ".tool", "util", "manager", "cleaner", "antivir", ".vpn", "backup", "security")) return "tools";

            return "none";
        }

        // F-Droid Kategorie-Mapping auf unsere internen Kategorien
        private static readonly Dictionary<string, string> FDroidCategoryMap = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Connectivity"] = "communication",
            ["Development"] = "tools",
            ["Games"] = "games",
            ["Graphics"] = "photography",
            ["Internet"] = "communication",
            ["Money"] = "finance",
            ["Multimedia"] = "entertainment",
            ["Navigation"] = "maps_and_navigation",
            ["Office"] = "productivity",
            ["Phone & SMS"] = "communication",
            ["Reading"] = "books_and_reference",
            ["Science & Education"] = "education",
            ["Security"] = "tools",
            ["Sports & Health"] = "health_and_fitness",
            ["System"] = "tools",
            ["Theming"] = "personalization",
            ["Time"] = "productivity",
            ["Writing"] = "productivity"
        };

        private static async Task<string> GetCategoryFromFDroid(string packageName)
        {
            try
            {
                var uri = new Uri($"https://f-droid.org/api/v1/packages/{packageName}");
                _httpClient.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Launcher21/1.0");

                var response = await _httpClient.GetAsync(uri);
                if (!response.IsSuccessStatusCode) return "none";

                var content = await response.Content.ReadAsStringAsync();
                var json = Newtonsoft.Json.Linq.JObject.Parse(content);

                var categories = json["categories"]?.ToObject<List<string>>();
                if (categories is null || categories.Count == 0) return "none";

                foreach (var cat in categories)
                {
                    if (FDroidCategoryMap.TryGetValue(cat, out string? mapped))
                        return mapped;
                }

                return "none";
            }
            catch (Exception)
            {
                return "none";
            }
        }

        private static async Task<string> GetCategoryFromGooglePlayWeb(string appName)
        {
            try
            {
                const string GOOGLE_URL = "https://play.google.com/store/apps/details?id=";
                const string searchStrStart = "\"ANDROID\",\"applicationCategory\":\"";
                const string searchStrEnd = "\",\"image\"";

                var uri = new Uri($"{GOOGLE_URL}{appName}&hl=en");
                _httpClient.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36");

                var response = await _httpClient.GetAsync(uri);
                if (!response.IsSuccessStatusCode)
                    return "tools";

                var content = await response.Content.ReadAsStringAsync();
                int startPos = content.IndexOf(searchStrStart, StringComparison.Ordinal);

                if (startPos <= 0)
                    return "tools";

                startPos += searchStrStart.Length;
                int endPos = content.IndexOf(searchStrEnd, startPos, StringComparison.Ordinal);

                if (endPos <= 1 || endPos - startPos is <= 0 or >= 40)
                    return "tools";

                string category = content[startPos..endPos].ToLower();
                
                // Handle special cases
                if (category.StartsWith("game_", StringComparison.OrdinalIgnoreCase))
                    category = "games";

                // Validate category exists in our mapping
                return GetCategorySortPosition(category) < 100 ? category : "tools";
            }
            catch (Exception)
            {
                return "tools";
            }
        }

        public static bool IsFilePresent(string fileName)
        {
            string path = Path.Combine(SysEnvironment.GetFolderPath(SysEnvironment.SpecialFolder.ApplicationData), fileName);
            return File.Exists(path);
        }
    }
}
