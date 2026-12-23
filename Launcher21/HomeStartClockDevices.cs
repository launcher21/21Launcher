using Android.Content;
using Android.Content.Res;
using Android.OS;
using Android.Views;
using Launcher21.Helpers;
using Launcher21.Models.Devices;
using System.Drawing;
using DeviceAlbumAdapter = Launcher21.Models.Devices.DeviceAlbumAdapter;
using SensorTypes = Launcher21.Models.Devices.SensorTypes;

namespace Launcher21
{
    /// <summary>One tile of a HomeStart device page; Badges (icon + count) replace the single icon when set.</summary>
    public record HomeDeviceTile(string Title, int IconRes, string Value, string ColorTag, Action<View>? OnClick = null, Action<View>? OnLongClick = null, IReadOnlyList<HomeBadge>? Badges = null);

    /// <summary>Small icon with a count below it.</summary>
    public record HomeBadge(int IconRes, string Text, string ColorTag);

    /// <summary>Shared fragment for the HomeStart pages that show three device based tiles.</summary>
    public abstract class HomeStartClockDeviceTilesBase : AndroidX.Fragment.App.Fragment
    {
        private const int TileCount = 3;
        private const int RefreshDelayMs = 500;

        private static readonly int[] CardIds = [Resource.Id.cardViewHomeDevicesTile1, Resource.Id.cardViewHomeDevicesTile2, Resource.Id.cardViewHomeDevicesTile3];
        private static readonly int[] TitleIds = [Resource.Id.textViewHomeDevicesTile1Title, Resource.Id.textViewHomeDevicesTile2Title, Resource.Id.textViewHomeDevicesTile3Title];
        private static readonly int[] IconIds = [Resource.Id.imageViewHomeDevicesTile1, Resource.Id.imageViewHomeDevicesTile2, Resource.Id.imageViewHomeDevicesTile3];
        private static readonly int[] BadgeIds = [Resource.Id.linearLayoutHomeDevicesTile1Badges, Resource.Id.linearLayoutHomeDevicesTile2Badges, Resource.Id.linearLayoutHomeDevicesTile3Badges];
        private static readonly int[] ValueIds = [Resource.Id.textViewHomeDevicesTile1Value, Resource.Id.textViewHomeDevicesTile2Value, Resource.Id.textViewHomeDevicesTile3Value];

        private View myView = null!;
        private Size myViewSize;
        private bool myViewIsDrawn = false;
        private bool VisibleToUser = false;
        private bool _refreshPending = false;

        private readonly NeoRectView?[] _cards = new NeoRectView?[TileCount];
        private readonly Android.Widget.TextView?[] _titles = new Android.Widget.TextView?[TileCount];
        private readonly Android.Widget.ImageView?[] _icons = new Android.Widget.ImageView?[TileCount];
        private readonly Android.Widget.LinearLayout?[] _badgeHosts = new Android.Widget.LinearLayout?[TileCount];
        private readonly Android.Widget.TextView?[] _values = new Android.Widget.TextView?[TileCount];
        private Android.Widget.LinearLayout? _llMain;
        private Android.Widget.LinearLayout? _llLoading;
        private IReadOnlyList<HomeDeviceTile> _tiles = [];

        protected abstract IReadOnlyList<HomeDeviceTile> BuildTiles();

        /// <summary>Devices shown on the tiles; reported as visible so rate limited cloud sources (e.g. tado) are polled more often.</summary>
        protected virtual IEnumerable<string> ShownDeviceIds => [];

        private void ReportVisibleDevices(bool visible)
        {
            try { DataPoolDevices.SetVisibleDevices($"HomeTiles_{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this)}", visible ? ShownDeviceIds.ToList() : []); }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
        {
            try
            {
                myView = inflater.Inflate(Resource.Layout.HomeStartClockDevices, null)!;
                try { myView.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.AddGlobalLayout(ViewTreeObserver_GlobalLayout); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                _refreshPending = false;
                Init();

                return myView;
            }
            catch (Exception) { return null; }
        }

        public override void OnCreate(Bundle? savedInstanceState)
        {
            try
            {
                base.OnCreate(savedInstanceState);

                // VisibleToUser is kept: the host may set it before the fragment is created
                myViewIsDrawn = false;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public override void OnConfigurationChanged(Configuration newConfig)
        {
            try
            {
                base.OnConfigurationChanged(newConfig);
                if (!AppLayout.VideoShowingFullScreen) { myViewSize = new Size(0, 0); } //force reload in ViewTreeObserver_GlobalLayout
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public override void OnDestroyView()
        {
            try { myView?.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            Unsubscribe();
            ReportVisibleDevices(false);
            base.OnDestroyView();
        }

        private void ViewTreeObserver_GlobalLayout(object? sender, EventArgs e)
        {
            try
            {
                if (!myViewIsDrawn)
                {
                    myViewIsDrawn = true;
                    myViewSize = new Size(myView.Width, myView.Height);
                    SetLayout();
                    InitData();
                }
                else if (myViewSize.Width != myView.Width || myViewSize.Height != myView.Height)
                {
                    if (!AppLayout.VideoShowingFullScreen)
                    {
                        myViewSize = new Size(myView.Width, myView.Height);
                        SetLayout();
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void Subscribe()
        {
            Unsubscribe();
            DataPoolDevices.ItemUpdated += DataPool_ItemUpdated;
            DataPoolDevices.ItemsBulkUpdated += DataPool_Changed;
            DataPoolDevices.PollCycleCompleted += DataPool_Changed;
            DataPoolDevices.CustomGroupsChanged += DataPool_Changed;
        }

        // Static events root this fragment incl. its view tree until unsubscribed
        private void Unsubscribe()
        {
            try { DataPoolDevices.ItemUpdated -= DataPool_ItemUpdated; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            try { DataPoolDevices.ItemsBulkUpdated -= DataPool_Changed; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            try { DataPoolDevices.PollCycleCompleted -= DataPool_Changed; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            try { DataPoolDevices.CustomGroupsChanged -= DataPool_Changed; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void DataPool_ItemUpdated(object? sender, string e) => ScheduleRefresh();
        private void DataPool_Changed(object? sender, EventArgs e) => ScheduleRefresh();

        // Many device updates arrive in bursts; coalesce them into one redraw
        private void ScheduleRefresh()
        {
            try
            {
                if (!VisibleToUser || _refreshPending || myView is null) return;
                _refreshPending = true;
                myView.PostDelayed(() =>
                {
                    _refreshPending = false;
                    if (VisibleToUser) Refresh();
                }, RefreshDelayMs);
            }
            catch (Exception exSwallowed) { _refreshPending = false; global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void CacheViews()
        {
            for (int i = 0; i < TileCount; i++)
            {
                _cards[i] = myView.FindViewById<NeoRectView>(CardIds[i]);
                _titles[i] = myView.FindViewById<Android.Widget.TextView>(TitleIds[i]);
                _icons[i] = myView.FindViewById<Android.Widget.ImageView>(IconIds[i]);
                _badgeHosts[i] = myView.FindViewById<Android.Widget.LinearLayout>(BadgeIds[i]);
                _values[i] = myView.FindViewById<Android.Widget.TextView>(ValueIds[i]);
            }
            _llMain = myView.FindViewById<Android.Widget.LinearLayout>(Resource.Id.linearLayoutHomeDevicesMain);
            _llLoading = myView.FindViewById<Android.Widget.LinearLayout>(Resource.Id.viewLoadingHomeStartDevices);
        }

        private void SetLayout()
        {
            try
            {
                if (_llMain is not null) AppLayout.AppLayoutApply(_llMain);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void Init()
        {
            try
            {
                CacheViews();

                for (int i = 0; i < TileCount; i++)
                {
                    if (_cards[i] is not { } card) continue;
                    card.Click -= Card_Click;
                    card.Click += Card_Click;
                    card.LongClickable = true;
                    card.LongClick -= Card_LongClick;
                    card.LongClick += Card_LongClick;
                }

                Subscribe();
                Refresh();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private int CardIndex(object? sender)
        {
            for (int i = 0; i < TileCount; i++)
                if (ReferenceEquals(_cards[i], sender) || (sender is View v && _cards[i] is { } c && c.Handle == v.Handle)) return i;
            return -1;
        }

        private void Card_Click(object? sender, EventArgs e)
        {
            try
            {
                int idx = CardIndex(sender);
                if (idx < 0 || idx >= _tiles.Count || sender is not View view) return;
                _tiles[idx].OnClick?.Invoke(view);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void Card_LongClick(object? sender, View.LongClickEventArgs e)
        {
            try
            {
                int idx = CardIndex(sender);
                if (idx < 0 || idx >= _tiles.Count || sender is not View view) return;
                var action = _tiles[idx].OnLongClick;
                if (action is null) return;
                action(view);
                e.Handled = true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        protected void Refresh()
        {
            try
            {
                if (Activity is null || myView is null) return;
                Activity.RunOnUiThread(() =>
                {
                    try { ApplyTiles(); }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ApplyTiles()
        {
            var tiles = BuildTiles();
            _tiles = tiles;
            ReportVisibleDevices(VisibleToUser);

            for (int i = 0; i < TileCount; i++)
            {
                if (i >= tiles.Count) continue;
                var t = tiles[i];
                if (_titles[i] is { } title) title.Text = t.Title;
                if (_icons[i] is { } icon)
                {
                    icon.SetImageResource(t.IconRes);
                    icon.Tag = t.ColorTag;
                    icon.Visibility = t.Badges is { Count: > 0 } ? ViewStates.Gone : ViewStates.Visible;
                }
                if (_badgeHosts[i] is { } badgeHost) ApplyBadges(badgeHost, t.Badges);
                if (_values[i] is { } value) { value.Text = t.Value; value.Tag = t.ColorTag; }
            }

            // Layout first, then the neo card style (AppLayoutApply would overwrite it)
            SetLayout();
            for (int i = 0; i < TileCount; i++)
                if (_cards[i] is { } card) AppLayout.SetNeoShapeStyle(card, AppLayout.AppStyle!.CardColorBackground);
        }

        // One column per badge: icon above, count below; colors come from the tags via AppLayoutApply
        private static void ApplyBadges(Android.Widget.LinearLayout host, IReadOnlyList<HomeBadge>? badges)
        {
            host.RemoveAllViews();
            if (badges is null || badges.Count == 0 || host.Context is not { } ctx)
            {
                host.Visibility = ViewStates.Gone;
                return;
            }
            host.Visibility = ViewStates.Visible;
            int maxTextPx = (int)(ctx.Resources?.GetDimension(Resource.Dimension.fontSizeSmall) ?? 14);

            foreach (var badge in badges)
            {
                var column = new Android.Widget.LinearLayout(ctx) { Orientation = Android.Widget.Orientation.Vertical };
                column.SetGravity(GravityFlags.Center);

                var image = new Android.Widget.ImageView(ctx) { Tag = badge.ColorTag };
                image.SetImageResource(badge.IconRes);
                image.SetScaleType(Android.Widget.ImageView.ScaleType.FitCenter);
                column.AddView(image, new Android.Widget.LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 2f));

                var text = new Android.Widget.TextView(ctx) { Text = badge.Text, Gravity = GravityFlags.Center, Tag = badge.ColorTag };
                text.SetMaxLines(1);
                text.SetAutoSizeTextTypeUniformWithConfiguration(1, maxTextPx, 1, (int)Android.Util.ComplexUnitType.Px);
                column.AddView(text, new Android.Widget.LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));

                host.AddView(column, new Android.Widget.LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f));
            }
        }

        private void InitData()
        {
            try
            {
                if (Activity is not null && myView is not null)
                {
                    Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            ApplyTiles();
                            if (_llMain is not null) _llMain.Visibility = ViewStates.Visible;
                            if (_llLoading is not null) _llLoading.Visibility = ViewStates.Gone;
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        protected static void ShowInfo(Context? ctx, string title, IEnumerable<string> lines)
        {
            try
            {
                if (ctx is null) return;
                string text = string.Join("\n", lines);
                if (string.IsNullOrWhiteSpace(title)) title = "-";
                if (string.IsNullOrWhiteSpace(text)) text = "-";
                _ = new Dialogs(ctx).MessageBox(title, text, ctx.GetString(Resource.String.OK));
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        protected Context? UiContext => (Context?)Activity ?? Context;

        public void Reload()
        {
            try
            {
                if (Activity is not null && myView != null)
                {
                    Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            if (_llMain is not null) _llMain.Visibility = ViewStates.Invisible;
                            if (_llLoading is not null) _llLoading.Visibility = ViewStates.Visible;
                            InitData();
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void Redraw(bool SettingsChange = false)
        {
            try
            {
                if (myView != null)
                {
                    if (SettingsChange) { Refresh(); }
                    SetLayout();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void SetVisibleToUser(bool visible)
        {
            try
            {
                VisibleToUser = visible;
                if (Activity != null && myView != null)
                {
                    if (!visible) ReportVisibleDevices(false);
                    Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            if (VisibleToUser) { SetLayout(); InitData(); }
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void TimerSwitchTick()
        {
        }
    }

    /// <summary>HomeStart page: room climate, house status and energy.</summary>
    public class HomeStartClockHouse : HomeStartClockDeviceTilesBase
    {
        protected override IReadOnlyList<HomeDeviceTile> BuildTiles() => [BuildClimate(), BuildStatus(), BuildEnergy()];

        // Rate limited sources: tado zones (room climate/status) and HA consumption meters (energy)
        protected override IEnumerable<string> ShownDeviceIds => ActiveDevices()
            .Where(d => d.Type == DeviceType.EnergyConsumption || (d.SourceType == DeviceSourceType.Tado && d.Type != DeviceType.Geofence))
            .Select(d => d.ID).ToList();

        private static List<DeviceItem> ActiveDevices() =>
            DataPoolDevices.Devices.Where(d => !d.Hide && !d.ExcludeFromStatusTile).ToList();

        private static string Label(DeviceItem d) => HomeDevicesSlots.DisplayLabel(d);

        private HomeDeviceTile BuildClimate()
        {
            var ctx = UiContext;
            string title = ctx?.GetString(Resource.String.HomeHouseClimate) ?? string.Empty;
            var temps = new List<double>();
            var hums = new List<double>();
            var rows = new List<ClimateRow>();
            bool alert = false, warn = false;

            foreach (var d in ActiveDevices().Where(d => d.IsOnline && !SensorWarningDefaults.IsTechnicalDeviceType(d.Type)))
            {
                string? tempText = null, humText = null;
                int level = 0; // 0 = ok, 1 = warning, 2 = alert
                foreach (var s in d.Sensors)
                {
                    if (s.ExcludeFromStatusTile) continue;
                    bool isTemp = s.Type == SensorTypes.Temperature;
                    if (!isTemp && s.Type != SensorTypes.Humidity) continue;
                    if (s.NumericValue is not double v) continue;

                    if (isTemp) temps.Add(UnitsService.ToCelsius(v, s.Unit)); else hums.Add(v);
                    if (isTemp) tempText ??= s.DisplayValue; else humText ??= s.DisplayValue;
                    if (s.IsWarningActive)
                    {
                        if (s.WarningLevel == SensorWarningLevel.Alert) { alert = true; level = 2; }
                        else { warn = true; level = Math.Max(level, 1); }
                    }
                    else if (s.IsToCheckActive) { warn = true; level = Math.Max(level, 1); }
                }
                if (tempText is not null || humText is not null)
                    rows.Add(new ClimateRow(d.CustomGroupName?.Trim() ?? string.Empty, Label(d), tempText, humText, level));
            }

            var parts = new List<string>();
            if (temps.Count > 0) parts.Add(UnitsService.FormatTemperature(temps.Average()));
            if (hums.Count > 0) parts.Add($"{hums.Average():0}%");
            string value = parts.Count > 0 ? string.Join(" · ", parts) : "—";
            int icon = temps.Count > 0 || hums.Count == 0 ? Resource.Drawable.devicethermometer : Resource.Drawable.devicehumidity;
            string color = alert ? "ColorAlert" : warn ? "ColorWarning" : "ColorForeground";

            return new HomeDeviceTile(title, icon, value, color,
                rows.Count > 0 ? _ => ShowClimateDetails(ctx, title, rows,
                                    temps.Count > 0 ? UnitsService.FormatTemperature(temps.Average()) : null,
                                    hums.Count > 0 ? $"{hums.Average():0}%" : null) : null);
        }

        private sealed record ClimateRow(string Room, string Label, string? Temp, string? Humidity, int Level);

        private static void ShowClimateDetails(Context? ctx, string title, List<ClimateRow> rows, string? avgTemp, string? avgHum)
        {
            try
            {
                if (ctx is null) return;

                var groups = rows.GroupBy(r => r.Room, StringComparer.CurrentCultureIgnoreCase)
                    .OrderBy(g => g.Key.Length == 0 ? 1 : 0)
                    .ThenBy(g => g.Key, NaturalComparer.Instance)
                    .ToList();
                bool showHeaders = groups.Count > 1 || groups[0].Key.Length > 0;
                string noRoom = ctx.GetString(Resource.String.HomeHouseNoRoom);

                var sections = groups.Select(g => new HomeDetailSection(
                    showHeaders ? (g.Key.Length == 0 ? noRoom : g.Key) : null, null,
                    g.OrderBy(r => r.Label, NaturalComparer.Instance)
                        .Select(r => new HomeDetailRow(r.Label, [r.Temp, r.Humidity], r.Level)).ToList())).ToList();

                // Average over all rooms as first line
                HomeDetailRow? summary = rows.Count > 1
                    ? new HomeDetailRow("Ø " + ctx.GetString(Resource.String.HomeHouseAverage), [avgTemp, avgHum])
                    : null;

                HomeDetailTable.Show(ctx, title, sections, [84, 64], summary);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private sealed record StatusItem(string Room, string Label, string Value, int Level);

        // Level: 0 = information, 1 = warning, 2 = alert
        private sealed record Finding(string Label, int Icon, List<StatusItem> Items)
        {
            public int Level => Items.Count == 0 ? 0 : Items.Max(i => i.Level);
        }

        private static string ColorTagOf(int level) => level >= 2 ? "ColorAlert" : level == 1 ? "ColorWarning" : "ColorForeground";

        // Rooms alphabetical (no room last), then devices
        private static List<HomeDetailRow> StatusRows(IEnumerable<StatusItem> items) =>
            items.OrderBy(i => i.Room.Length == 0 ? 1 : 0)
                .ThenBy(i => i.Room, NaturalComparer.Instance)
                .ThenBy(i => i.Label, NaturalComparer.Instance)
                .Select(i => new HomeDetailRow(i.Label, [i.Room, i.Value], i.Level)).ToList();

        private HomeDeviceTile BuildStatus()
        {
            var ctx = UiContext;
            string title = ctx?.GetString(Resource.String.HomeHouseStatus) ?? string.Empty;
            string allOk = ctx?.GetString(Resource.String.HomeHouseAllOk) ?? string.Empty;
            if (ctx is null) return new HomeDeviceTile(title, Resource.Drawable.FABSmartHome, "—", "ColorForeground");

            var devices = ActiveDevices();
            if (devices.Count == 0) return new HomeDeviceTile(title, Resource.Drawable.FABSmartHome, "—", "ColorForeground");

            string[] alarmTypes = [SensorTypes.Flood, SensorTypes.Smoke, SensorTypes.Tampering];
            string[] windowTypes = [SensorTypes.Opening, SensorTypes.Door, SensorTypes.Window, SensorTypes.DoorWindow];
            string[] ignoredTypes = [SensorTypes.Battery, SensorTypes.Motion, SensorTypes.Presence];

            List<(DeviceItem Device, SensorItem Sensor)> Active(Func<SensorItem, bool> filter) =>
                devices.SelectMany(d => d.Sensors.Where(s => !s.ExcludeFromStatusTile && s.IsWarningActive && filter(s)).Select(s => (d, s))).ToList();

            string Room(DeviceItem d) => d.CustomGroupName?.Trim() ?? string.Empty;
            static int LevelOf(SensorItem s) => !s.IsWarningActive ? 0 : s.WarningLevel == SensorWarningLevel.Alert ? 2 : 1;

            // Mixed sensor types ("others") need the sensor name to be distinguishable
            StatusItem MakeItem(DeviceItem d, SensorItem s, bool withSensorName, int? level = null) =>
                new(Room(d), withSensorName ? $"{Label(d)} · {s.DisplayName}" : Label(d), s.DisplayValue, level ?? LevelOf(s));

            var findings = new List<Finding>();

            var alarms = Active(s => alarmTypes.Contains(s.Type));
            if (alarms.Count > 0)
                findings.Add(new Finding(ctx.GetString(Resource.String.StatusTileLabelAlarms), Resource.Drawable.FABAlert,
                    alarms.Select(a => MakeItem(a.Device, a.Sensor, false, 2)).ToList()));

            // All open windows/doors/gates, not only those with an active warning; the warning only sets the color
            var open = new List<StatusItem>();
            foreach (var d in devices.Where(d => d.IsOnline))
            {
                foreach (var s in d.Sensors.Where(s => !s.ExcludeFromStatusTile && windowTypes.Contains(s.Type) && SensorTypes.HasReading(s) && SensorTypes.IsActiveState(s.Value)))
                    open.Add(MakeItem(d, s, false));
                if (d.Type == DeviceType.Cover && d.On && SourceMetadataKeys.IsGateCover(d))
                    open.Add(new StatusItem(Room(d), Label(d), ctx.GetString(Resource.String.Open), 0));
            }
            if (open.Count > 0)
                findings.Add(new Finding(ctx.GetString(Resource.String.HomeHouseWindowsOpen), Resource.Drawable.devicewindowopen, open));

            // Alarm panels are lock devices too but are armed/disarmed, not locked/unlocked
            var unlocked = devices
                .Where(d => d.IsOnline && d.Type == DeviceType.Lock && !d.On && DataPoolDevices.GetDeviceFunction(d) != DeviceFunction.AlarmPanel)
                .Select(d => new StatusItem(Room(d), Label(d), ctx.GetString(Resource.String.HomeHouseUnlocked), 1)).ToList();
            if (unlocked.Count > 0)
                findings.Add(new Finding(ctx.GetString(Resource.String.HomeHouseLocksOpen), Resource.Drawable.devicelockunlocked, unlocked));

            var others = Active(s => !alarmTypes.Contains(s.Type) && !windowTypes.Contains(s.Type) && !ignoredTypes.Contains(s.Type));
            if (others.Count > 0)
                findings.Add(new Finding(ctx.GetString(Resource.String.StatusTileLabelSensorWarnings), Resource.Drawable.devicegauge,
                    others.Select(o => MakeItem(o.Device, o.Sensor, true)).ToList()));

            // Only real alarms and warnings; offline devices and low batteries are not part of the house status
            if (findings.Count == 0)
                return new HomeDeviceTile(title, Resource.Drawable.FABSmartHome, allOk, "ColorForeground");

            var sections = findings.Select(f => new HomeDetailSection(f.Label, f.Items.Count.ToString(), StatusRows(f.Items))).ToList();
            Action<View> click = _ => HomeDetailTable.Show(ctx, title, sections, [84, 80]);
            var badges = findings.Select(f => new HomeBadge(f.Icon, f.Items.Count.ToString(), ColorTagOf(f.Level))).ToList();

            // The most severe finding names the tile; the badges show the rest
            var worst = findings.OrderByDescending(f => f.Level).First();
            return new HomeDeviceTile(title, worst.Icon, $"{worst.Label}: {worst.Items.Count}", ColorTagOf(worst.Level), click, null, badges);
        }

        private static double? Watts(DeviceItem d)
        {
            var s = d.DefaultSensor is { Type: SensorTypes.Power } ds ? ds : d.Sensors.FirstOrDefault(x => x.Type == SensorTypes.Power);
            if (s?.NumericValue is not double w) return null;
            return string.Equals(s.Unit?.Trim(), "kW", StringComparison.OrdinalIgnoreCase) ? w * 1000 : w;
        }

        private static string FormatWatts(double w) => Math.Abs(w) < 1000 ? $"{w:0} W" : $"{w / 1000:0.00} kW";

        private HomeDeviceTile BuildEnergy()
        {
            var ctx = UiContext;
            string consumptionLabel = ctx?.GetString(Resource.String.HomeHouseConsumption) ?? string.Empty;
            string solarLabel = ctx?.GetString(Resource.String.HomeHouseSolar) ?? string.Empty;
            string energyLabel = ctx?.GetString(Resource.String.HomeHouseEnergy) ?? string.Empty;

            var online = ActiveDevices().Where(d => d.IsOnline && d.Type is not (DeviceType.EnergyFlow or DeviceType.Geofence)).ToList();
            bool IsSolar(DeviceItem d) => d.Type == DeviceType.SolarInverter || d.IsSolarProducer;

            var solar = online.Where(d => IsSolar(d) && d.Type != DeviceType.EnergyConsumption)
                .Select(d => (Device: d, Watts: Watts(d))).Where(x => x.Watts.HasValue).ToList();

            // Dedicated meters first; plugs etc. only as fallback so a metered load is not counted twice
            var meters = online.Where(d => !IsSolar(d) && d.Type is DeviceType.PowerMeter or DeviceType.EnergyMeter or DeviceType.EnergyConsumption)
                .Select(d => (Device: d, Watts: Watts(d))).Where(x => x.Watts.HasValue).ToList();
            var consumers = meters.Count > 0
                ? meters
                : online.Where(d => !IsSolar(d) && d.Type is DeviceType.Plug or DeviceType.Switch or DeviceType.Relay or DeviceType.Appliance or DeviceType.Wallbox)
                    .Select(d => (Device: d, Watts: Watts(d))).Where(x => x.Watts.HasValue).ToList();

            double? consumption = consumers.Count > 0 ? consumers.Sum(x => x.Watts!.Value) : null;
            double? solarWatts = solar.Count > 0 ? solar.Sum(x => x.Watts!.Value) : null;

            // Largest loads first; sections only when there is something to show
            HomeDetailSection? Section(string header, double? sum, IEnumerable<(DeviceItem Device, double? Watts)> items) =>
                sum is null ? null : new HomeDetailSection(header, FormatWatts(sum.Value),
                    items.OrderByDescending(x => x.Watts).ThenBy(x => Label(x.Device), NaturalComparer.Instance)
                        .Select(x => new HomeDetailRow(Label(x.Device), [FormatWatts(x.Watts!.Value)])).ToList());
            var sections = new[] { Section(consumptionLabel, consumption, consumers), Section(solarLabel, solarWatts, solar) }
                .OfType<HomeDetailSection>().ToList();
            Action<View>? click = sections.Count > 0 ? _ => HomeDetailTable.Show(ctx, energyLabel, sections, [90]) : null;

            if (consumption is null && solarWatts is null)
                return new HomeDeviceTile(energyLabel, Resource.Drawable.deviceenergy, "—", "ColorForeground");

            string title, value;
            if (consumption is not null && solarWatts is not null)
            {
                title = $"{consumptionLabel} · {solarLabel}";
                value = $"{FormatWatts(consumption.Value)} · {FormatWatts(solarWatts.Value)}";
            }
            else if (consumption is not null)
            {
                title = consumptionLabel;
                value = FormatWatts(consumption.Value);
            }
            else
            {
                title = solarLabel;
                value = FormatWatts(solarWatts!.Value);
            }

            bool producing = solarWatts is > 0;
            return new HomeDeviceTile(title, producing ? Resource.Drawable.devicesolarpanel : Resource.Drawable.deviceelectricity,
                value, "ColorForeground", click);
        }
    }

    public record HomeDetailRow(string Label, string?[] Values, int Level = 0);

    /// <summary>A block of rows with an optional header line; HeaderValue is shown right-aligned in the header.</summary>
    public record HomeDetailSection(string? Header, string? HeaderValue, IReadOnlyList<HomeDetailRow> Rows);

    /// <summary>Shows a label column plus fixed-width value columns in a scrollable dialog.</summary>
    public static class HomeDetailTable
    {
        /// <param name="columnWidthsDp">Width of each value column in dp.</param>
        /// <param name="summary">Optional emphasized first line (accent color, bold).</param>
        public static void Show(Context? ctx, string title, IReadOnlyList<HomeDetailSection> sections, int[] columnWidthsDp, HomeDetailRow? summary = null)
        {
            try
            {
                if (ctx is null || AppLayout.AppStyle is not { } style || sections.Count == 0) return;
                float density = ctx.Resources?.DisplayMetrics?.Density ?? 1f;
                int Dp(int v) => (int)(v * density);

                var root = new Android.Widget.LinearLayout(ctx) { Orientation = Android.Widget.Orientation.Vertical };
                root.SetPadding(Dp(16), Dp(8), Dp(16), Dp(8));

                Android.Widget.TextView Cell(string? text, Android.Graphics.Color color, GravityFlags gravity, float sp, bool bold)
                {
                    // null = value missing ("–"), empty = intentionally blank
                    var tv = new Android.Widget.TextView(ctx) { Text = text ?? "–", Tag = "nostyle", Gravity = gravity };
                    tv.SetTextColor(color);
                    tv.SetTextSize(Android.Util.ComplexUnitType.Sp, sp);
                    if (bold) tv.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
                    tv.SetSingleLine(true);
                    tv.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
                    return tv;
                }

                void AddDivider()
                {
                    var line = new View(ctx);
                    line.SetBackgroundColor(style.ColorSubText);
                    line.Alpha = 0.3f;
                    root.AddView(line, new Android.Widget.LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Math.Max(1, Dp(1))));
                }

                void AddRow(HomeDetailRow r, bool emphasis)
                {
                    var row = new Android.Widget.LinearLayout(ctx) { Orientation = Android.Widget.Orientation.Horizontal };
                    row.SetGravity(GravityFlags.CenterVertical);
                    row.SetPadding(0, Dp(5), 0, Dp(5));

                    var labelColor = emphasis ? style.ColorAccent : style.ColorText;
                    var lbl = Cell(r.Label, labelColor, GravityFlags.CenterVertical | GravityFlags.Start, 16, emphasis);
                    row.AddView(lbl, new Android.Widget.LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

                    for (int i = 0; i < columnWidthsDp.Length; i++)
                    {
                        var normal = emphasis ? style.ColorAccent : (i == 0 ? style.ColorText : style.ColorSubText);
                        var color = emphasis ? normal : r.Level >= 2 ? style.ColorAlert : r.Level == 1 ? style.ColorWarning : normal;
                        string? text = i < r.Values.Length ? r.Values[i] : null;
                        int width = Dp(columnWidthsDp[i]);
                        row.AddView(Cell(text, color, GravityFlags.CenterVertical | GravityFlags.End, 16, emphasis),
                            new Android.Widget.LinearLayout.LayoutParams(width, ViewGroup.LayoutParams.WrapContent));
                    }
                    root.AddView(row);
                }

                if (summary is not null)
                {
                    AddRow(summary, true);
                    AddDivider();
                }

                foreach (var section in sections)
                {
                    if (!string.IsNullOrEmpty(section.Header))
                    {
                        var header = new Android.Widget.LinearLayout(ctx) { Orientation = Android.Widget.Orientation.Horizontal };
                        header.SetPadding(0, Dp(12), 0, Dp(2));
                        var name = Cell(section.Header, style.ColorSubText, GravityFlags.Start, 13, true);
                        header.AddView(name, new Android.Widget.LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                        if (!string.IsNullOrEmpty(section.HeaderValue))
                            header.AddView(Cell(section.HeaderValue, style.ColorSubText, GravityFlags.End, 13, true),
                                new Android.Widget.LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
                        root.AddView(header);
                        AddDivider();
                    }
                    foreach (var r in section.Rows) AddRow(r, false);
                }

                _ = new Dialogs(ctx).ViewBox(title, root, ctx.GetString(Resource.String.OK));
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }

    /// <summary>Storage format and lookup of the freely selectable tiles ("d:&lt;deviceId&gt;" or "g:&lt;room&gt;").</summary>
    public static class HomeDevicesSlots
    {
        public const int SlotCount = 3;

        public sealed record Choice(string Value, string Text);

        // Device IDs and rooms exist only within one location, so the selection is stored per location
        private static string LocationSuffix => "_" + DeviceLocations.ActiveLocationId;
        public static string Key(int slot) => "HomeDevicesSlot" + slot + LocationSuffix;
        public static string DeviceValue(string deviceId) => "d:" + deviceId;
        public static string GroupValue(string group) => "g:" + group;
        public static string NameKey(int slot) => Key(slot) + "Name";

        /// <summary>Counts for the on/off state of a group tile: real switchable devices only (no sensors, covers, ...).</summary>
        public static bool IsGroupSwitchable(DeviceItem d) => DataPoolDevices.SupportsAllPower(d) && DataPoolDevices.IncludeInGroupPower(d);

        /// <summary>Visible devices of the active location only (also the source of all selectable rooms).</summary>
        public static List<DeviceItem> LocationDevices()
        {
            string active = DeviceLocations.ActiveLocationId;
            return DataPoolDevices.GetDevices()
                .Where(d => !d.Hide && DeviceLocations.NormalizeId(d.LocationId) == active).ToList();
        }

        /// <summary>Rooms/groups of the active location that contain at least one of its devices.</summary>
        public static List<string> LocationGroups(IReadOnlyCollection<DeviceItem> devices) =>
            DataPoolDevices.CustomGroups.Where(g => !string.IsNullOrWhiteSpace(g)
                && devices.Any(d => string.Equals(d.CustomGroupName, g, StringComparison.OrdinalIgnoreCase))).ToList();

        public static string DisplayLabel(DeviceItem d) =>
            !string.IsNullOrWhiteSpace(d.Label) ? d.Label : !string.IsNullOrWhiteSpace(d.NetworkName) ? d.NetworkName : d.ID;

        /// <summary>Readable name of a slot value, or null if its device is currently not available.</summary>
        private static string? ResolveName(string value)
        {
            if (!TryParse(value, out bool isGroup, out string name)) return null;
            if (isGroup) return name;
            var d = DataPoolDevices.GetDevice(name);
            return d is null ? null : DisplayLabel(d);
        }

        /// <summary>
        /// Stores the slot and its readable name. Devices exist only for the active location, so the name is kept
        /// to still show something meaningful while the device is not loaded.
        /// </summary>
        public static void SaveSlot(SimpleStorage settings, int slot, string value)
        {
            settings.Put(Key(slot), value);
            settings.Put(NameKey(slot), ResolveName(value) ?? string.Empty);
        }

        /// <summary>Set once the tiles were filled automatically (or the user configured them), so they are never overwritten later.</summary>
        public static string AutoAssignedKey => "HomeDevicesAutoAssigned" + LocationSuffix;

        /// <summary>
        /// Fills empty tiles once with favorites, then rooms, then switchable devices.
        /// Waits for the first device scan: without devices nothing is written and the next refresh tries again.
        /// Returns true if slots were written.
        /// </summary>
        public static bool EnsureDefaults(SimpleStorage settings)
        {
            try
            {
                if (settings.Get(AutoAssignedKey, false)) return false;

                bool anyAssigned = false;
                for (int slot = 1; slot <= SlotCount; slot++)
                    anyAssigned |= !string.IsNullOrEmpty(settings.Get(Key(slot), string.Empty));
                if (anyAssigned)
                {
                    // Configured by the user before: keep as is
                    settings.Put(AutoAssignedKey, true);
                    return false;
                }

                if (!DataPoolDevices.IsInitialized) return false;
                var devices = LocationDevices();
                if (devices.Count == 0) return false;

                var values = new List<string>(SlotCount);
                void Add(string value)
                {
                    if (values.Count < SlotCount && !values.Contains(value)) values.Add(value);
                }

                foreach (var d in devices.Where(d => d.Favorite).OrderBy(d => d.FavoriteSortPosition).ThenBy(d => d.Label, StringComparer.CurrentCultureIgnoreCase))
                    Add(DeviceValue(d.ID));

                var rooms = LocationGroups(devices)
                    .Select(g => (Room: g, Count: devices.Count(d => string.Equals(d.CustomGroupName, g, StringComparison.OrdinalIgnoreCase) && IsGroupSwitchable(d))))
                    .Where(r => r.Count > 0)
                    .OrderByDescending(r => r.Count).ThenBy(r => r.Room, StringComparer.CurrentCultureIgnoreCase);
                foreach (var r in rooms)
                    Add(GroupValue(r.Room));

                bool IsSensor(DeviceItem d) => string.Equals(d.Category, "sensor", StringComparison.OrdinalIgnoreCase);
                foreach (var d in devices.OrderBy(IsSensor).ThenBy(d => d.SortPosition).ThenBy(d => d.Label, StringComparer.CurrentCultureIgnoreCase))
                    Add(DeviceValue(d.ID));

                for (int slot = 1; slot <= SlotCount; slot++)
                    SaveSlot(settings, slot, slot <= values.Count ? values[slot - 1] : string.Empty);
                settings.Put(AutoAssignedKey, true);
                return true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); return false; }
        }

        public static bool TryParse(string? value, out bool isGroup, out string name)
        {
            isGroup = false;
            name = string.Empty;
            if (string.IsNullOrEmpty(value) || value.Length < 3) return false;
            if (value.StartsWith("d:", StringComparison.Ordinal)) { name = value[2..]; return true; }
            if (value.StartsWith("g:", StringComparison.Ordinal)) { isGroup = true; name = value[2..]; return true; }
            return false;
        }

        /// <summary>All selectable devices and groups; texts are unique so they can be used as dialog options.</summary>
        public static List<Choice> GetChoices(Context ctx)
        {
            var result = new List<Choice>();
            string groupFormat = ctx.GetString(Resource.String.HomeDevicesGroupFormat);

            var devices = LocationDevices().OrderBy(d => DisplayLabel(d), StringComparer.CurrentCultureIgnoreCase).ToList();
            foreach (var g in LocationGroups(devices))
                result.Add(new Choice(GroupValue(g), string.Format(groupFormat, g)));

            var duplicates = devices.GroupBy(d => DisplayLabel(d), StringComparer.CurrentCultureIgnoreCase)
                .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
            foreach (var d in devices)
            {
                string label = DisplayLabel(d);
                if (duplicates.Contains(label)) label += $" ({d.ID})";
                result.Add(new Choice(DeviceValue(d.ID), label));
            }
            return result;
        }

        /// <summary>
        /// Lets the user choose a device or group for a tile. Without any device the device search opens instead.
        /// Returns true if the assignment was changed.
        /// </summary>
        public static async Task<bool> PickAsync(Context ctx, SimpleStorage settings, int slot)
        {
            try
            {
                var choices = GetChoices(ctx);
                if (choices.All(c => c.Value.StartsWith("g:", StringComparison.Ordinal)))
                {
                    new global::Launcher21.Settings.DeviceDiscoveryDialog(ctx).ShowDialog();
                    return false;
                }

                string none = ctx.GetString(Resource.String.HomeDevicesNotAssigned);
                string[] options = [none, .. choices.Select(c => c.Text)];
                string? picked = await new Dialogs(ctx).SelectionBox(
                    string.Format(ctx.GetString(Resource.String.HomeDevicesSelectTitle), slot),
                    ctx.GetString(Resource.String.Cancel), options);
                if (picked is null) return false;

                int index = Array.IndexOf(options, picked);
                if (index < 0) return false;
                SaveSlot(settings, slot, index == 0 ? string.Empty : choices[index - 1].Value);
                // Manual choice (also "not assigned") must not be overwritten by the automatic default assignment
                settings.Put(AutoAssignedKey, true);
                return true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); return false; }
        }

        public static string GetDisplayName(Context ctx, SimpleStorage settings, int slot)
        {
            string value = settings.Get(Key(slot), string.Empty);
            if (!TryParse(value, out bool isGroup, out string name)) return ctx.GetString(Resource.String.HomeDevicesNotAssigned);
            if (isGroup) return string.Format(ctx.GetString(Resource.String.HomeDevicesGroupFormat), name);
            if (DataPoolDevices.GetDevice(name) is { } d) return DisplayLabel(d);
            string stored = settings.Get(NameKey(slot), string.Empty);
            return string.IsNullOrWhiteSpace(stored) ? name : stored;
        }
    }

    /// <summary>HomeStart page: three freely selectable device or group tiles.</summary>
    public class HomeStartClockDevices : HomeStartClockDeviceTilesBase
    {
        public SimpleStorage? Settings { get; set; }

        protected override IEnumerable<string> ShownDeviceIds
        {
            get
            {
                var ids = new List<string>();
                for (int slot = 1; slot <= HomeDevicesSlots.SlotCount; slot++)
                {
                    if (!HomeDevicesSlots.TryParse(Settings?.Get(HomeDevicesSlots.Key(slot), string.Empty), out bool isGroup, out string name)) continue;
                    if (isGroup) ids.AddRange(GroupMembers(name).Select(d => d.ID));
                    else ids.Add(name);
                }
                return ids;
            }
        }

        protected override IReadOnlyList<HomeDeviceTile> BuildTiles()
        {
            if (Settings is not null) HomeDevicesSlots.EnsureDefaults(Settings);
            var tiles = new List<HomeDeviceTile>(HomeDevicesSlots.SlotCount);
            for (int slot = 1; slot <= HomeDevicesSlots.SlotCount; slot++)
            {
                string value = Settings?.Get(HomeDevicesSlots.Key(slot), string.Empty) ?? string.Empty;
                tiles.Add(BuildSlot(slot, value));
            }
            return tiles;
        }

        // Tapping an empty tile or long-pressing any tile opens the device/group selection
        private async void PickSlot(Context ctx, int slot)
        {
            try
            {
                if (Settings is not null && await HomeDevicesSlots.PickAsync(ctx, Settings, slot)) Refresh();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private HomeDeviceTile BuildEmptyTile(Context? ctx, int slot, string title)
        {
            Action<View>? pick = ctx is null ? null : _ => PickSlot(ctx, slot);
            return new HomeDeviceTile(title, Resource.Drawable.FABTileEmpty, "—", "ColorForeground", pick, pick);
        }

        private HomeDeviceTile BuildSlot(int slot, string slotValue)
        {
            var ctx = UiContext;
            string notAssigned = ctx?.GetString(Resource.String.HomeDevicesNotAssigned) ?? string.Empty;
            if (ctx is null || !HomeDevicesSlots.TryParse(slotValue, out bool isGroup, out string name))
                return BuildEmptyTile(ctx, slot, notAssigned);

            return isGroup ? BuildGroupTile(ctx, slot, name) : BuildDeviceTile(ctx, slot, name, notAssigned);
        }

        private static bool IsSensorOnly(DeviceItem d) => string.Equals(d.Category, "sensor", StringComparison.OrdinalIgnoreCase);

        private HomeDeviceTile BuildDeviceTile(Context ctx, int slot, string id, string notAssigned)
        {
            var d = DataPoolDevices.GetDevice(id);
            if (d is null) return BuildEmptyTile(ctx, slot, notAssigned);

            string title = HomeDevicesSlots.DisplayLabel(d);
            bool sensorOnly = IsSensorOnly(d);
            Action<View> click = anchor => OnDeviceTap(ctx, anchor, id);
            Action<View> longClick = _ => PickSlot(ctx, slot);

            if (!d.IsOnline)
                return new HomeDeviceTile(title, Resource.Drawable.FABOffline, ctx.GetString(Resource.String.StatusTileLabelOffline), "ColorWarning", click, longClick);

            string color = "ColorForeground";
            if (d.DefaultSensor is { IsWarningActive: true } warn)
                color = warn.WarningLevel == SensorWarningLevel.Alert ? "ColorAlert" : "ColorWarning";

            if (sensorOnly)
            {
                var s = d.DefaultSensor;
                string text = s is not null ? s.DisplayValue : d.DisplaySensorValue;
                int icon = s is null ? Resource.Drawable.device
                    : s.Type == SensorTypes.Temperature ? DeviceAlbumAdapter.GetTemperatureSensorIcon(s, s.Value)
                    : DeviceAlbumAdapter.GetDynamicSensorIcon(s.Type, s.Value);
                return new HomeDeviceTile(title, icon, string.IsNullOrWhiteSpace(text) ? "—" : text, color, click, longClick);
            }

            if (color == "ColorForeground" && d.On) color = "ColorAccent";
            string state = ctx.GetString(d.On ? Resource.String.On : Resource.String.Off);
            // Heating that is on shows its target temperature (like the device list)
            if (d.HasTargetTemperature && d.On)
            {
                string temp = $"{UnitsService.ToDisplayTemp((int)Math.Round(d.TargetTemperature))}{UnitsService.GetTempUnit()}";
                state = DataPoolDevices.HasPendingCommand(d.ID) ? $"\u231B {temp}" : temp;
            }
            return new HomeDeviceTile(title, DevicesOverview.ResolveDeviceIconResource(d), state, color, click, longClick);
        }

        private static void OnDeviceTap(Context ctx, View anchor, string id)
        {
            var d = DataPoolDevices.GetDevice(id);
            if (d is null) return;
            if (IsSensorOnly(d)) { ShowDeviceInfo(ctx, d); return; }
            // Like the devices overview, but the tap only opens the popup instead of switching first
            FloorPlanViewHolder.HandleDeviceTap(ctx, anchor, id, switchBeforePopup: false);
        }

        private static void ShowDeviceInfo(Context ctx, DeviceItem d)
        {
            var lines = d.Sensors.Where(s => !s.IsUnknown).Select(s => $"{s.DisplayName}: {s.DisplayValue}").ToList();
            if (lines.Count == 0) lines.Add(d.IsOnline ? ctx.GetString(d.On ? Resource.String.On : Resource.String.Off) : ctx.GetString(Resource.String.StatusTileLabelOffline));
            ShowInfo(ctx, HomeDevicesSlots.DisplayLabel(d), lines);
        }

        private static List<DeviceItem> GroupMembers(string room) =>
            HomeDevicesSlots.LocationDevices()
                .Where(d => string.Equals(d.CustomGroupName, room, StringComparison.OrdinalIgnoreCase))
                .ToList();

        private HomeDeviceTile BuildGroupTile(Context ctx, int slot, string room)
        {
            var members = GroupMembers(room);
            if (members.Count == 0) return BuildEmptyTile(ctx, slot, room);
            var power = members.Where(d => d.IsOnline && HomeDevicesSlots.IsGroupSwitchable(d)).ToList();
            int on = power.Count(DataPoolDevices.IsGroupOn);

            string value;
            string color = "ColorForeground";
            if (power.Count > 0)
            {
                value = $"{on}/{power.Count} {ctx.GetString(Resource.String.On)}";
                if (on > 0) color = "ColorAccent";
            }
            else
            {
                var temps = members.Where(d => d.IsOnline)
                    .SelectMany(d => d.Sensors)
                    .Where(s => s.Type == SensorTypes.Temperature && !s.ExcludeFromStatusTile && s.NumericValue.HasValue)
                    .Select(s => UnitsService.ToCelsius(s.NumericValue!.Value, s.Unit)).ToList();
                value = temps.Count > 0 ? UnitsService.FormatTemperature(temps.Average()) : "—";
            }

            // Same group popup as in the devices overview (device list of the room)
            void ShowMembers()
            {
                try
                {
                    var point = new DeviceMapPoint { CustomGroupName = room, PointType = MapPointType.Group };
                    new DeviceGroupDialogFragment(point, null).Show(ParentFragmentManager, "DeviceGroupPopup");
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }

            // Tap opens the group popup (power button, brightness, temperature, color), like the room point in the devices overview
            Action<View> click = anchor => FloorPlanViewHolder.ShowBrightnessOverlayForGroup(ctx, anchor, room,
                onPowerOff: () => SwitchGroup(GroupMembers(room).Where(d => d.IsOnline && HomeDevicesSlots.IsGroupSwitchable(d)).ToList()),
                onOpenGroup: ShowMembers);
            Action<View> longClick = _ => PickSlot(ctx, slot);
            return new HomeDeviceTile(room, Resource.Drawable.FABSmartHome, value, color, click, longClick);
        }

        private static void SwitchGroup(List<DeviceItem> power)
        {
            bool anyOn = power.Any(DataPoolDevices.IsGroupOn);
            foreach (var d in power)
                DataPoolDevices.SetPower(d.ID, DataPoolDevices.GroupPowerTarget(d, !anyOn));
        }
    }
}
