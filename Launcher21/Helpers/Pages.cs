using Android.Graphics.Drawables;

namespace Launcher21
{
    public sealed class Page
    {
        public int Id { get; init; }
        public string Name { get; set; }
        public int Style { get; set; }
        public int IconId { get; set; }
        public Drawable Icon { get; set; }
        public int Position { get; set; }
        public bool Visible { get; set; }

        public Page(int id, string name, int iconId, Drawable icon, int style, int position, bool visible)
        {
            Id = id;
            Name = name;
            IconId = iconId;
            Icon = icon;
            Style = style;
            Position = position;
            Visible = visible;
        }
    }

    public sealed class Pages
    {
        private static readonly Dictionary<int, int> DefaultPageIcons = new()
        {
            [100] = 1,
            [200] = 2,
            [300] = 3,
            [400] = 4,
            [500] = 5,
            [600] = 6
        };

        private static readonly Dictionary<int, int> IconResourceMapping = new()
        {
            [1] = Resource.Drawable.FABHome,
            [2] = Resource.Drawable.AppNews,
            [3] = Resource.Drawable.FABMedia,
            [4] = Resource.Drawable.FABNavigation,
            [5] = Resource.Drawable.FABApps,
            [6] = Resource.Drawable.FABSmartHome,
            [7] = Resource.Drawable.FABClock,
            [8] = Resource.Drawable.FABCalendar,
            [9] = Resource.Drawable.FABAlarm,
            [10] = Resource.Drawable.FABEmail,
            [11] = Resource.Drawable.FABMessage,
            [12] = Resource.Drawable.FABNotes,
            [13] = Resource.Drawable.FABPhone,
            [14] = Resource.Drawable.FABSocialNotes,
            [15] = Resource.Drawable.FABWeather,
            [16] = Resource.Drawable.FABRadio,
            [17] = Resource.Drawable.FABTV,
            [18] = Resource.Drawable.FABImage,
            [19] = Resource.Drawable.FABMap,
            [20] = Resource.Drawable.FABRoute,
            [21] = Resource.Drawable.FABCompass,
            [22] = Resource.Drawable.FABCar,
            [23] = Resource.Drawable.FABBike,
            [24] = Resource.Drawable.FABWalk,
            [25] = Resource.Drawable.FABBus,
            [26] = Resource.Drawable.FABTools,
            [27] = Resource.Drawable.FABWeb,
            [28] = Resource.Drawable.FABSearch,
            [29] = Resource.Drawable.FABFlashlight,
            [30] = Resource.Drawable.FABCamera,
            [31] = Resource.Drawable.FABSettings,
            [32] = Resource.Drawable.FABFavorites,
            [33] = Resource.Drawable.FABInfo,
            [34] = Resource.Drawable.FABTransit,
            [35] = Resource.Drawable.FABLight,
            [36] = Resource.Drawable.FABClimate,
            [37] = Resource.Drawable.FABSpotify,
            [38] = Resource.Drawable.FABWhatsApp,
            [39] = Resource.Drawable.FABWifi,
            [40] = Resource.Drawable.FABBluetooth,
            [41] = Resource.Drawable.FABBattery100,
            [42] = Resource.Drawable.FABPower,
            [43] = Resource.Drawable.FABKey,
            [44] = Resource.Drawable.FABWallpaper,
            [45] = Resource.Drawable.FABShare,
            [46] = Resource.Drawable.FABLink,
            [47] = Resource.Drawable.FABGroup,
            [48] = Resource.Drawable.FABGauge,
            [49] = Resource.Drawable.FABBrightness,
            [50] = Resource.Drawable.FABStatus,
            [51] = Resource.Drawable.FABAlert,
            [52] = Resource.Drawable.FABWindow
        };

        private static readonly Dictionary<int, int> DefaultPageNames = new()
        {
            [100] = Resource.String.Home,
            [200] = -1, // "Info" - hardcoded string
            [300] = -1, // "Media" - hardcoded string
            [400] = -1, // "Navigation" - hardcoded string
            [500] = -1, // "Apps" - hardcoded string
            [600] = -1  // "Devices" - hardcoded string
        };

        public List<Page> PageList { get; private set; } = [];

        public Pages()
        {
            try
            {
                LoadPages();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void LoadPages()
        {
            var context = Android.App.Application.Context!;
            var resources = context.Resources!;

            for (int i = 1; i <= 6; i++)
            {
                int pageId = i * 100;
                var pageSettings = new SimpleStorage($"SettingsPage{pageId}");

                int iconId = GetPageIconResourceID(pageId, pageSettings.Get("Icon", -1));
                var icon = Android.App.Application.Context!.GetDrawable(iconId)!;
                string pageName = GetDefaultPageName(pageId, resources);
                pageName = pageSettings.Get("Name", pageName);

                PageList.Add(new Page(
                    pageId,
                    pageName,
                    iconId,
                    icon,
                    pageSettings.Get("Style", 1),
                    pageSettings.Get("Position", GetDefaultPosition(pageId)),
                    pageSettings.Get("Visibility", true)
                ));
            }

            PageList.Sort((x, y) => x.Position.CompareTo(y.Position));
        }

        private static int GetDefaultPosition(int pageId) => pageId switch
        {
            100 => 0, // Home
            200 => 1, // Info
            300 => 2, // Media
            400 => 3, // Navigation
            500 => 5, // Apps
            600 => 4, // Devices
            _ => 99
        };

        private static string GetDefaultPageName(int pageId, Android.Content.Res.Resources resources)
        {
            return pageId switch
            {
                100 => resources.GetString(Resource.String.Home)!,
                200 => "Info",
                300 => "Media",
                400 => "Navigation",
                500 => "Apps",
                600 => "Devices",
                _ => string.Empty
            };
        }

        public int GetPageIconResourceID(int pageId, int pageIconNumber)
        {
            try
            {
                // Custom Icon already selected
                if (pageIconNumber > 100)
                    return pageIconNumber;

                // Get default icon if not set
                if (pageIconNumber == -1)
                {
                    pageIconNumber = DefaultPageIcons.GetValueOrDefault(pageId, 1);
                }

                // Map icon number to resource ID
                return IconResourceMapping.GetValueOrDefault(pageIconNumber, Resource.Drawable.FABHome);
            }
            catch { return Resource.Drawable.FABHome; }
        }

        public int GetVisiblePageCount() =>
            PageList.Count(page => page.Visible);

        public Page? GetPage(int pageId) =>
            PageList.FirstOrDefault(page => page.Id == pageId);

        public void SetPagePosition(int pageId, int position)
        {
            try
            {
                foreach (var page in PageList)
                {
                    if (page.Id == pageId)
                    {
                        page.Position = position;
                    }
                    else if (page.Position >= position)
                    {
                        page.Position++;
                    }
                }

                PageList.Sort((x, y) => x.Position.CompareTo(y.Position));
                SavePageSettings();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void SetPageVisibility(int pageId, bool visibility)
        {
            try
            {
                var page = GetPage(pageId);
                if (page is not null)
                {
                    page.Visible = visibility;
                    SavePageSettings(pageId);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void SetPageStyle(int pageId, int style)
        {
            try
            {
                var page = GetPage(pageId);
                if (page is not null)
                {
                    page.Style = style;
                    SavePageSettings(pageId);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void SetPageIcon(int pageId, int iconId)
        {
            try
            {
                var page = GetPage(pageId);
                if (page is not null)
                {
                    page.IconId = iconId;
                    page.Icon = Android.App.Application.Context!
                        .GetDrawable(GetPageIconResourceID(pageId, iconId))!;
                    SavePageSettings(pageId);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void SetPageName(int pageId, string name)
        {
            try
            {
                var page = GetPage(pageId);
                if (page is not null)
                {
                    page.Name = name;
                    SavePageSettings(pageId);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void SavePageSettings()
        {
            try
            {
                foreach (var page in PageList)
                {
                    SavePageSettingsInternal(page);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void SavePageSettings(int pageId)
        {
            try
            {
                var page = GetPage(pageId);
                if (page is not null)
                {
                    SavePageSettingsInternal(page);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void SavePageSettingsInternal(Page page)
        {
            var pageSettings = new SimpleStorage($"SettingsPage{page.Id}");
            pageSettings.Put("Name", page.Name);
            pageSettings.Put("Icon", page.IconId);
            pageSettings.Put("Style", page.Style);
            pageSettings.Put("Position", page.Position);
            pageSettings.Put("Visibility", page.Visible);
        }
    }
}
