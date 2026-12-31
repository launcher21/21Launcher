using Android.Content;
using Android.Graphics;
using Android.Media;
using Android.OS;
using Android.Text.Format;
using Android.Util;
using Android.Views;
using AndroidX.Core.App;
using AndroidX.RecyclerView.Widget;
using AndroidX.ViewPager2.Adapter;
using AndroidX.ViewPager2.Widget;
using Google.Android.Material.BottomSheet;
using Google.Android.Material.Tabs;
using Launcher21.Models.Apps;
using static Android.App.ActivityManager;

namespace Launcher21
{

    public sealed class DataPoolInitEventArgs(int poolID, string poolName, bool success, bool dataChanged, DateTime lastUpdate) 
        : EventArgs
    {
        public int PoolID { get; } = poolID;
        public string PoolName { get; } = poolName;
        public bool Success { get; } = success;
        public bool DataChanged { get; } = dataChanged;
        public DateTime LastUpdate { get; } = lastUpdate;
    }

    public sealed class PageContainerInfo(PageContainer container, int id, int viewPagerPosition)
    {
        public PageContainer Container { get; } = container;
        public int ID { get; } = id;
        public int ViewPagerPosition { get; } = viewPagerPosition;
    }

    public sealed class ModuleInfo(int id, string type)
    {
        public int ID { get; } = id;
        public string Type { get; } = type; // home, info, media, navigation, application
    }

    public sealed class TabLayoutConfigurationStrategy(List<TabLayoutItem> tabItems) 
        : Java.Lang.Object, TabLayoutMediator.ITabConfigurationStrategy
    {
        private readonly List<TabLayoutItem> _tabItems = tabItems ?? throw new ArgumentNullException(nameof(tabItems));

        public void OnConfigureTab(TabLayout.Tab? tab, int pos)
        {
            if (tab is null || pos < 0 || pos >= _tabItems.Count)
                return;

            try
            {
                tab.SetCustomView(Resource.Layout.TabItem);
                tab.SetText(_tabItems[pos].Title);
                tab.SetTag(new Java.Lang.String(_tabItems[pos].Tag));
                
                if (tab.View is ViewGroup viewGroup)
                {
                    AppLayout.SetTabItemsStyle(viewGroup);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }

    public sealed class TabLayoutItem(int position, string title, string tag)
    {
        public int Position { get; } = position;
        public string Title { get; set; } = title;
        public string Tag { get; } = tag;
    }

    public sealed class FragmentCollection(int id, AndroidX.Fragment.App.Fragment fragment, string name)
    {
        public int ID { get; } = id;
        public AndroidX.Fragment.App.Fragment Fragment { get; set; } = fragment;
        public string Name { get; } = name;
    }

    public sealed class LinearLayoutManagerWrapper : LinearLayoutManager
    {
        public LinearLayoutManagerWrapper(Context context) : base(context) { }
        public LinearLayoutManagerWrapper(Context context, int orientation, bool reverseLayout) 
            : base(context, orientation, reverseLayout) { }
        public LinearLayoutManagerWrapper(Context context, IAttributeSet attrs, int defStyleAttr, int defStyleRes) 
            : base(context, attrs, defStyleAttr, defStyleRes) { }

        public override bool SupportsPredictiveItemAnimations() => false;

        public override void OnLayoutChildren(RecyclerView.Recycler? recycler, RecyclerView.State? state)
        {
            try
            {
                base.OnLayoutChildren(recycler, state);
            }
            catch (Exception)
            {

                // Remove all views to clear inconsistent LayoutManager state,
                // then retry. Without this, every subsequent layout attempt throws
                // the same exception and no children are ever created (items only
                // appear after scrolling which uses a different code path).
                if (recycler is not null)
                {
                    RemoveAndRecycleAllViews(recycler);
                    try
                    {
                        base.OnLayoutChildren(recycler, state);
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }
            }
        }
    }

    public sealed class GroupHeaderSpanSizeLookup : GridLayoutManager.SpanSizeLookup
    {
        private readonly RecyclerView.Adapter _adapter;
        private readonly int _spanCount;

        public GroupHeaderSpanSizeLookup(RecyclerView.Adapter adapter, int spanCount)
        {
            _adapter = adapter;
            _spanCount = spanCount;
        }

        public override int GetSpanSize(int position)
        {
            try
            {
                return _adapter.GetItemViewType(position) == 1 ? _spanCount : 1;
            }
            catch
            {
                return 1;
            }
        }
    }

    public sealed class GridLayoutManagerWrapper : GridLayoutManager
    {
        public GridLayoutManagerWrapper(Context context, int spanCount) : base(context, spanCount) { }
        public GridLayoutManagerWrapper(Context context, int spanCount, int orientation, bool reverseLayout) 
            : base(context, spanCount, orientation, reverseLayout) { }
        public GridLayoutManagerWrapper(Context context, IAttributeSet attrs, int defStyleAttr, int defStyleRes) 
            : base(context, attrs, defStyleAttr, defStyleRes) { }

        public override bool SupportsPredictiveItemAnimations() => false;

        // ? FIX: Prevent ViewPager2 swipe from scrolling departing page to position 0.
        // During page transitions, Android's focus system calls onFocusSearchFailed()
        // which scrolls the RecyclerView to find new focusable views. Returning null
        // prevents this unwanted scroll.
        public override View? OnFocusSearchFailed(View focused, int focusDirection, RecyclerView.Recycler recycler, RecyclerView.State state)
        {
            return null;
        }

        public override void OnLayoutChildren(RecyclerView.Recycler? recycler, RecyclerView.State? state)
        {
            try
            {
                base.OnLayoutChildren(recycler, state);
            }
            catch (Exception)
            {

                if (recycler is not null)
                {
                    RemoveAndRecycleAllViews(recycler);
                    try
                    {
                        base.OnLayoutChildren(recycler, state);
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }
            }
        }
    }

    public sealed class ButtomSheetBehaviorCallback : BottomSheetBehavior.BottomSheetCallback
    {
        public event EventHandler<int>? StateChange;
        public event EventHandler? Sliding;

        public override void OnSlide(View? bottomSheet, float newState)
        {
            try
            {
                Sliding?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public override void OnStateChanged(View? p0, int p1)
        {
            try
            {
                StateChange?.Invoke(this, p1);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }

    public sealed class CustomItemAnimator : DefaultItemAnimator
    {
        public CustomItemAnimator()
        {
            // Alle Animationen deaktivieren um sicherzustellen dass NotifyItemChanged
            // den ViewHolder sofort in-place neu bindet – ohne Cross-Fade-Kopie.
            AddDuration = 0;
            RemoveDuration = 0;
            MoveDuration = 0;
            ChangeDuration = 0;
            SupportsChangeAnimations = false;
        }

        public override bool CanReuseUpdatedViewHolder(RecyclerView.ViewHolder holder) => true;
    }


    public sealed class ViewPagerPageAdapter : FragmentStateAdapter
    {
        // Item IDs must be unique across adapter instances: when a pager gets a new adapter
        // (settings change), reused IDs make ViewPager2 bind stale holders/fragment tags ("f<id>"),
        // which results in blank or partially initialized pages.
        private static int s_nextID;
        private readonly Dictionary<string, int> _fragmentIndexCache = new();
        
        public List<FragmentCollection> AdapterFragments { get; } = [];
        
        public ViewPagerPageAdapter(AndroidX.Fragment.App.FragmentActivity fm) : base(fm)
        {
        }

        // Nested pagers must use the hosting fragment so that page fragments live in its
        // ChildFragmentManager and are destroyed together with the parent fragment.
        public ViewPagerPageAdapter(AndroidX.Fragment.App.Fragment parent) : base(parent)
        {
        }
        
        public override int ItemCount => AdapterFragments?.Count ?? 0;

        public override AndroidX.Fragment.App.Fragment CreateFragment(int position)
        {
            try
                {
                    return position >= 0 && position < AdapterFragments.Count 
                        ? AdapterFragments[position].Fragment 
                        : null!;
                }
                catch (Exception)
                {
                    return null!;
                }
            }

            public override bool ContainsItem(long itemId)
            {
                try
                {
                    // Use LINQ for cleaner code - still O(n) but more readable
                    return AdapterFragments.Any(f => f.ID == itemId);
                }
                catch (Exception)
                {
                    return false;
                }
            }

            public override long GetItemId(int position)
            {
                try
                {
                    return position >= 0 && position < AdapterFragments.Count 
                        ? AdapterFragments[position].ID 
                        : RecyclerView.NoId;
                }
                catch (Exception)
                {
                    return RecyclerView.NoId;
                }
            }

        public void AddFragment(AndroidX.Fragment.App.Fragment? fragment, string name, int position = -1)
        {
            if (fragment is null || string.IsNullOrWhiteSpace(name))
                return;

            try
            {
                // Normalize position
                position = position == -1 ? AdapterFragments.Count : Math.Min(position, AdapterFragments.Count);

                AdapterFragments.Insert(position, new FragmentCollection(Interlocked.Increment(ref s_nextID), fragment, name));
                _fragmentIndexCache[name] = position;
                
                // Update cache for shifted fragments
                for (int i = position + 1; i < AdapterFragments.Count; i++)
                {
                    _fragmentIndexCache[AdapterFragments[i].Name] = i;
                }

                NotifyItemInserted(position);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void RemoveFragment(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return;

            try
            {
                // Use cache for fast lookup
                if (!_fragmentIndexCache.TryGetValue(name, out int index))
                    return;

                if (index >= 0 && index < AdapterFragments.Count && AdapterFragments[index].Name == name)
                {
                    RemoveFragmentAtIndex(index);
                }
                else
                {
                    // Cache was stale, fallback to linear search
                    for (int i = AdapterFragments.Count - 1; i >= 0; i--)
                    {
                        if (AdapterFragments[i].Name == name)
                        {
                            RemoveFragmentAtIndex(i);
                            break;
                        }
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void RemoveFragmentAtIndex(int index)
        {
            try
            {
                var fragmentCollection = AdapterFragments[index];
                var fragment = fragmentCollection.Fragment;

                fragment?.ParentFragmentManager?.BeginTransaction()
                    ?.Remove(fragment)
                    ?.CommitAllowingStateLoss();

                string name = fragmentCollection.Name;
                AdapterFragments.RemoveAt(index);
                _fragmentIndexCache.Remove(name);

                // Update cache for shifted fragments
                for (int i = index; i < AdapterFragments.Count; i++)
                {
                    _fragmentIndexCache[AdapterFragments[i].Name] = i;
                }

                NotifyItemRemoved(index);
                NotifyItemRangeChanged(index, AdapterFragments.Count - index);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void Clear()
        {
            try
            {
                // Just clear
                // Fragment removal and disposal is handled centrally by
                // RemoveAllFragmentsAndDisposeOldResources to ensure correct ordering.
                AdapterFragments.Clear();
                _fragmentIndexCache.Clear();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Removes all fragments currently tracked by this adapter from their
        /// FragmentManager, then clears the internal list.
        /// 
        /// This MUST be used instead of plain Clear() whenever an adapter is being
        /// replaced (e.g. Home/Application/Devices/Navigation/Info re-init, or the
        /// slideshow/clock ViewPager rebuild). Without this, the old fragments stay
        /// attached to the FragmentManager forever, accumulating on every rebuild.
        /// Over time this bloats the saved-instance-state bundle (each fragment
        /// contributes a "fragment_&lt;guid&gt;/viewState" entry) until Android throws
        /// android.os.TransactionTooLargeException on activityStopped.
        /// </summary>
        public void RemoveAllFragments(bool executePending = true)
        {
            try
            {
                if (AdapterFragments.Count > 0)
                {
                    var fragmentManager = AdapterFragments
                        .Where(fc => fc.Fragment is { IsAdded: true })
                        .Select(fc => fc.Fragment!.ParentFragmentManager)
                        .FirstOrDefault(fm => fm is not null);

                    if (fragmentManager is not null && !fragmentManager.IsDestroyed)
                    {
                        var transaction = fragmentManager.BeginTransaction();
                        bool anyRemoved = false;

                        foreach (var fc in AdapterFragments)
                        {
                            if (fc.Fragment is { IsAdded: true } fragment)
                            {
                                transaction.Remove(fragment);
                                anyRemoved = true;
                            }
                        }

                        if (anyRemoved)
                        {
                            transaction.CommitAllowingStateLoss();
                            if (executePending) fragmentManager.ExecutePendingTransactions();
                        }
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            Clear();
        }

        public bool CheckFragmentExists(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return false;

                try
                {
                    return _fragmentIndexCache.ContainsKey(name);
                }
                catch (Exception)
                {
                    return false;
                }
            }

            public int GetFragmentPosition(string name)
            {
                if (string.IsNullOrWhiteSpace(name))
                    return 0;

                try
                {
                    return _fragmentIndexCache.TryGetValue(name, out int position) ? position : 0;
                }
                catch (Exception)
                {
                    return 0;
                }
            }
    }

    public class ViewPagerPageChangeCallBack : ViewPager2.OnPageChangeCallback
    {
        public event EventHandler<int>? PageSelected;
        private readonly int _maxPageNum;

        public ViewPagerPageChangeCallBack(int maxPageNum)
        {
            _maxPageNum = maxPageNum;
        }

        public override void OnPageSelected(int position)
        {
            try
            {
                base.OnPageSelected(position);
                int adjustedPosition = position > _maxPageNum ? -1 : position;
                PageSelected?.Invoke(this, adjustedPosition);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

    }

    public sealed class TimePickerFragment : AndroidX.Fragment.App.DialogFragment, TimePickerDialog.IOnTimeSetListener
    {
        public static readonly string TAG = "Launcher21TimePickerFragment";
        
        private Action<DateTime> _timeSelectedHandler = delegate { };
        
        public DateTime DefaultDate { get; set; } = DateTime.Now;
        
        public static TimePickerFragment? NewInstance(Action<DateTime> onTimeSelected)
        {
            if (onTimeSelected is null)
                return null;

            try
            {
                        return new TimePickerFragment
                        {
                            _timeSelectedHandler = onTimeSelected
                        };
                    }
                    catch (Exception)
                    {
                        return null;
                    }
                }

                public override Dialog OnCreateDialog(Bundle? savedInstanceState)
                {
                    try
                    {
                        if (Activity is null || AppLayout.AppSize is null)
                            return null!;

                        bool is24HourFormat = DateFormat.Is24HourFormat(Activity);
                        var dialog = new TimePickerDialog(
                            Activity, 
                            this, 
                            DefaultDate.Hour, 
                            DefaultDate.Minute, 
                            is24HourFormat);

                        if (dialog.Window is not null)
                            dialog.Window.SetGravity(AppDimension.PopUpWindowGetGravity());

                        AppLayout.StylePickerDialog(dialog);

                            return dialog;
                        }
                        catch (Exception)
                        {
                            return null!;
                        }
                    }

        public void OnTimeSet(TimePicker? view, int hourOfDay, int minute)
        {
            try
            {
                var now = DateTime.Now;
                var selectedTime = new DateTime(now.Year, now.Month, now.Day, hourOfDay, minute, 0);
                _timeSelectedHandler?.Invoke(selectedTime);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }

    [BroadcastReceiver(Enabled = true, Exported = true)]
    public class AppInstallListener : BroadcastReceiver
    {
        public override void OnReceive(Context? context, Intent? intent)
        {
            if (context is null || intent?.Extras is null)
                return;

            try
            {
                // Check if this is a replacement (update) rather than a new install
                bool isReplacing = intent.Extras.ContainsKey(Intent.ExtraReplacing) && 
                                  intent.Extras.GetBoolean(Intent.ExtraReplacing, false);

                if (!isReplacing)
                {
                    var settings = new SimpleStorage("Apps");
                    settings.Put("AppsChanged", true);
                    
                    // Use TaskTracker instead of fire-and-forget
                    Launcher21.Helpers.TaskTracker.RunAsync(() => DataPoolApps.Init(), "AppInstallListener.Init");
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }

    [BroadcastReceiver(Enabled = true, Exported = true, DirectBootAware = true)]
    [IntentFilter(new[]
    {
        Intent.ActionLockedBootCompleted,
        Intent.ActionBootCompleted,
        Intent.ActionMyPackageReplaced,
        Intent.ActionTimeChanged,
        Intent.ActionTimezoneChanged,
        AlarmManager.ActionScheduleExactAlarmPermissionStateChanged
    })]
    public class AutoStartReceiver : BroadcastReceiver
    {
        public override void OnReceive(Context? context, Intent? intent)
        {
            if (context is null)
                return;

            try
            {
                // Pending alarms are lost on reboot/app update and RTC alarms do not follow clock or
                // time zone changes, so everything is re-armed here.
                var systemAlarm = new SystemAlarm();
                systemAlarm.SetNextAlarm(context);

                // Before the first unlock only the alarm clock can be restored; the rest follows with BOOT_COMPLETED.
                if (SystemAlarm.IsUserUnlocked(context))
                {
                    Launcher21.Helpers.ScreenTimeScheduler.Reschedule(context);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }

    [BroadcastReceiver(Enabled = true, Exported = false, DirectBootAware = true)]
    public class AlarmBroadcastReceiver : BroadcastReceiver
    {
        internal const string ActionSnooze = "de.launcher21.launcher21.ALARM_SNOOZE";
        internal const string ActionStop = "de.launcher21.launcher21.ALARM_STOP";

        public override void OnReceive(Context? context, Intent? intent)
        {
            if (context is null || intent is null)
                return;

            try
            {
                if (ActionSnooze.Equals(intent.Action))
                {
                    Alarm.CloseCurrent();
                    SystemAlarm.Snooze(context, intent.GetStringExtra(SystemAlarm.ExtraMessage) ?? string.Empty);
                }
                else if (ActionStop.Equals(intent.Action))
                {
                    Alarm.CloseCurrent();
                    SystemAlarm.Stop(context);
                }
                else
                {
                    HandleAlarm(context, intent);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void HandleAlarm(Context context, Intent intent)
        {
            var title = intent.GetStringExtra(SystemAlarm.ExtraTitle) ?? string.Empty;
            var message = intent.GetStringExtra(SystemAlarm.ExtraMessage) ?? string.Empty;

            // Re-arm the next regular alarm right away so it does not depend on the user reacting to this one.
            if (intent.GetIntExtra(SystemAlarm.ExtraAlarmId, 0) == SystemAlarm.AlarmIdDaily)
            {
                new SystemAlarm().SetNextAlarm(context);
            }

            SystemAlarm.ShowRingingNotification(context, title, message);

            if (!ApplicationIsInTheBackground())
            {
                // While the device is in use the full-screen intent only shows a heads-up, so open the alarm screen directly.
                try
                {
                    context.StartActivity(Alarm.CreateIntent(context, title, message));
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
        }

        private static bool ApplicationIsInTheBackground()
        {
                try
                {
                    var myProcess = new RunningAppProcessInfo();
                    ActivityManager.GetMyMemoryState(myProcess);
                    return myProcess.Importance != Android.App.Importance.Foreground;
                }
                catch (Exception)
                {
                    return true;
                }
            }
    }

    //**********************************************************************************************************



    public sealed class SystemAlarm
    {
        public const int AlarmIdTimer = 2100;
        public const int AlarmIdDaily = 2101;
        public const int AlarmIdSnooze = 2102;
        public const int NotificationId = 2100;

        public const string ExtraTitle = "title";
        public const string ExtraMessage = "message";
        public const string ExtraAlarmId = "alarmId";

        private const string NotificationChannelId = "Launcher21AlarmClock";
        private const string LegacyNotificationChannelId = "Laucher21Alarm";
        private const long RingTimeoutMs = 10 * 60 * 1000;

        // Must match the default shown in HomeTimer, otherwise an alarm switched on without picking a time never rings.
        private static readonly DateTime DefaultAlarmTime = DateTime.MinValue.AddHours(8);

        // Own storage instance (same backing store as AppLayout.storageUserSettings): alarms are also handled by
        // receivers in a cold process (after reboot, when the alarm fires), where AppLayout is not initialized.
        private static readonly SimpleStorage Settings = new("UserSettings");

        // Copy of the alarm settings in device protected storage. The regular settings live in credential
        // encrypted storage, which is not readable after a reboot until the user unlocks the device once.
        private const string BootSettingsName = "Launcher21AlarmBoot";

        private readonly record struct AlarmSettings(List<(int AlarmNum, TimeSpan TimeOfDay)> ActiveAlarms, int SnoozeMinutes);

        public static bool IsUserUnlocked(Context context)
        {
            try
            {
                return (context.GetSystemService(Context.UserService) as UserManager)?.IsUserUnlocked ?? true;
            }
            catch (Exception exSwallowed)
            {
                global::Launcher21.AppLog.Swallowed(exSwallowed);
                return true;
            }
        }

        private static ISharedPreferences? GetBootSettings(Context context)
            => (context.ApplicationContext ?? context).CreateDeviceProtectedStorageContext()?.GetSharedPreferences(BootSettingsName, FileCreationMode.Private);

        private static AlarmSettings LoadSettings(Context context)
        {
            var activeAlarms = new List<(int AlarmNum, TimeSpan TimeOfDay)>();

            if (!IsUserUnlocked(context))
            {
                var bootSettings = GetBootSettings(context);
                for (int alarmNum = 1; alarmNum <= 3; alarmNum++)
                {
                    if (bootSettings?.GetBoolean($"on{alarmNum}", false) == true)
                    {
                        activeAlarms.Add((alarmNum, TimeSpan.FromMinutes(bootSettings.GetInt($"minutes{alarmNum}", (int)DefaultAlarmTime.TimeOfDay.TotalMinutes))));
                    }
                }

                return new AlarmSettings(activeAlarms, bootSettings?.GetInt("snooze", 3) ?? 3);
            }

            var editor = GetBootSettings(context)?.Edit();
            for (int alarmNum = 1; alarmNum <= 3; alarmNum++)
            {
                bool on = Settings.Get($"TimeAlarmOn{alarmNum}", false);
                var timeOfDay = Settings.Get($"TimeAlarm{alarmNum}", DefaultAlarmTime).TimeOfDay;
                if (on)
                {
                    activeAlarms.Add((alarmNum, timeOfDay));
                }

                editor?.PutBoolean($"on{alarmNum}", on);
                editor?.PutInt($"minutes{alarmNum}", (int)timeOfDay.TotalMinutes);
            }

            int snoozeMinutes = Settings.Get("TimeAlarmSnooze", 3);
            editor?.PutInt("snooze", snoozeMinutes);
            editor?.Commit();

            return new AlarmSettings(activeAlarms, snoozeMinutes);
        }

        public bool SetNextAlarm(Context context)
        {
            try
            {
                // Also called by receivers without a running activity; switching the 24-hour setting sends ACTION_TIME_CHANGED.
                Launcher21.Helpers.ClockFormat.Apply(DateFormat.Is24HourFormat(context));

                var next = AlarmSchedule.Earliest(DateTime.Now, LoadSettings(context).ActiveAlarms);
                if (next is null)
                {
                    return CancelAlarm(context, AlarmIdDaily);
                }

                var (nextAlarmNum, nextTime) = next.Value;
                string timeStr = nextTime.ToString("t");

                var title = context.Resources?.GetString(Resource.String.ApplicationName) ?? "Alarm";
                var message = context.Resources?.GetString(
                    nextAlarmNum switch
                    {
                        AlarmSchedule.AlarmDaily => Resource.String.Alarm1Message,
                        AlarmSchedule.AlarmWeekdays => Resource.String.Alarm2Message,
                        _ => Resource.String.Alarm3Message
                    })?.Replace("#1", timeStr) ?? timeStr;

                return SetAlarm(context, AlarmIdDaily, nextTime, title, message);
            }
            catch (Exception exSwallowed)
            {
                global::Launcher21.AppLog.Swallowed(exSwallowed);
                return false;
            }
        }

        public static bool Snooze(Context context, string message)
        {
            StopRinging(context);

            int snoozeMinutes = Math.Clamp(LoadSettings(context).SnoozeMinutes, 1, 60);
            var title = context.Resources?.GetString(Resource.String.ApplicationName) ?? "Alarm";

            return new SystemAlarm().SetAlarm(context, AlarmIdSnooze, DateTime.Now.AddMinutes(snoozeMinutes), title, message);
        }

        public static bool Stop(Context context)
        {
            StopRinging(context);
            return new SystemAlarm().SetNextAlarm(context);
        }

        public static void StopRinging(Context context)
        {
            try
            {
                var notificationManager = (NotificationManager?)context.GetSystemService(Context.NotificationService);
                notificationManager?.Cancel(NotificationId);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Posts the ringing alarm notification. It uses the alarm audio stream, repeats sound and vibration
        /// (insistent) until stopped/snoozed or the timeout is reached, and opens the alarm screen full-screen.
        /// </summary>
        public static void ShowRingingNotification(Context context, string title, string message)
        {
            try
            {
                var resources = context.Resources;
                var notificationManager = (NotificationManager?)context.GetSystemService(Context.NotificationService);
                if (resources is null || notificationManager is null)
                    return;

                EnsureNotificationChannel(context);

                if (string.IsNullOrEmpty(title))
                    title = resources.GetString(Resource.String.ApplicationName) ?? "Alarm";

                var fullScreenPendingIntent = PendingIntent.GetActivity(
                    context, NotificationId, Alarm.CreateIntent(context, title, message),
                    PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

                var snoozeIntent = new Intent(context, typeof(AlarmBroadcastReceiver));
                snoozeIntent.SetAction(AlarmBroadcastReceiver.ActionSnooze);
                snoozeIntent.PutExtra(ExtraMessage, message);
                var snoozePendingIntent = PendingIntent.GetBroadcast(
                    context, NotificationId, snoozeIntent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

                var stopIntent = new Intent(context, typeof(AlarmBroadcastReceiver));
                stopIntent.SetAction(AlarmBroadcastReceiver.ActionStop);
                var stopPendingIntent = PendingIntent.GetBroadcast(
                    context, NotificationId, stopIntent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

                var builder = new NotificationCompat.Builder(context, NotificationChannelId);
                builder.SetSmallIcon(Resource.Drawable.FABAlarm);
                builder.SetLargeIcon(BitmapFactory.DecodeResource(resources, Resource.Drawable.timealarm));
                builder.SetColor(Android.Graphics.Color.DarkOrange);
                builder.SetColorized(true);
                builder.SetContentTitle(title);
                builder.SetContentText(message);
                builder.SetStyle(new NotificationCompat.BigTextStyle().BigText(message));
                builder.SetPriority(NotificationCompat.PriorityMax);
                builder.SetCategory(NotificationCompat.CategoryAlarm);
                builder.SetVisibility(NotificationCompat.VisibilityPublic);
                builder.SetContentIntent(fullScreenPendingIntent);
                builder.SetFullScreenIntent(fullScreenPendingIntent, true);
                builder.SetOngoing(true);
                builder.SetAutoCancel(false);
                builder.SetTimeoutAfter(RingTimeoutMs);
                builder.AddAction(new NotificationCompat.Action(
                    Resource.Drawable.FABAlarmSnooze,
                    resources.GetString(Resource.String.AlarmSnooze) ?? "Snooze",
                    snoozePendingIntent));
                builder.AddAction(new NotificationCompat.Action(
                    Resource.Drawable.FABAlarmOff,
                    resources.GetString(Resource.String.AlarmStop) ?? "Stop",
                    stopPendingIntent));

                var notification = builder.Build();
                notification.Flags |= NotificationFlags.Insistent;
                notificationManager.Notify(NotificationId, notification);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static void EnsureNotificationChannel(Context context)
        {
            try
            {
                var notificationManager = (NotificationManager?)context.GetSystemService(Context.NotificationService);
                if (notificationManager is null)
                    return;

                // Channel settings are immutable once created; the legacy channel played on the notification stream.
                if (notificationManager.GetNotificationChannel(LegacyNotificationChannelId) is not null)
                {
                    notificationManager.DeleteNotificationChannel(LegacyNotificationChannelId);
                }

                if (notificationManager.GetNotificationChannel(NotificationChannelId) is { } existingChannel)
                {
                    existingChannel.Name = context.GetString(Resource.String.Alarmclock);
                    existingChannel.Description = context.GetString(Resource.String.AlarmChannelDescription);
                    notificationManager.CreateNotificationChannel(existingChannel);
                    return;
                }

                var soundUri = RingtoneManager.GetDefaultUri(RingtoneType.Alarm)
                    ?? RingtoneManager.GetDefaultUri(RingtoneType.Ringtone);

                var audioAttributesBuilder = new AudioAttributes.Builder();
                audioAttributesBuilder.SetUsage(AudioUsageKind.Alarm);
                audioAttributesBuilder.SetContentType(AudioContentType.Sonification);
                var audioAttributes = audioAttributesBuilder.Build();

                var channel = new NotificationChannel(
                    NotificationChannelId,
                    context.GetString(Resource.String.Alarmclock) ?? "Launcher21 Alarm",
                    NotificationImportance.High)
                {
                    Description = context.GetString(Resource.String.AlarmChannelDescription),
                    LockscreenVisibility = NotificationVisibility.Public,
                    LightColor = Android.Graphics.Color.Red
                };
                channel.SetSound(soundUri, audioAttributes);
                channel.EnableVibration(true);
                channel.SetVibrationPattern([0, 400, 800, 600, 800, 800, 800, 1000, 1200, 1400, 1600, 1800, 2000]);
                channel.EnableLights(true);
                channel.SetBypassDnd(true);
                channel.SetShowBadge(true);

                notificationManager.CreateNotificationChannel(channel);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public bool SetTimer(Context context)
        {
            try
            {
                var duration = Settings.Get("TimeTimerDuration", DateTime.MinValue.AddMinutes(10));
                var alarmTime = DateTime.Now.Add(duration.TimeOfDay);
                var timeStr = $"{duration.Hour:00}:{duration.Minute:00}:{duration.Second:00}";

                var title = context.Resources?.GetString(Resource.String.ApplicationName) ?? "Timer";
                var message = context.Resources?.GetString(Resource.String.TimerMessage)?.Replace("#1", timeStr) ?? timeStr;

                return SetAlarm(context, AlarmIdTimer, alarmTime, title, message, showAsAlarmClock: false);
            }
            catch (Exception exSwallowed)
            {
                global::Launcher21.AppLog.Swallowed(exSwallowed);
                return false;
            }
        }

        public bool CancelTimer(Context context)
        {
            try
            {
                CancelAlarm(context, AlarmIdTimer);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public bool SetAlarm(Context context, int alarmId, DateTime alarmPoint, string title, string message, bool showAsAlarmClock = true)
        {
            try
            {
                var appContext = context.ApplicationContext ?? context;
                var alarmManager = (AlarmManager?)appContext.GetSystemService(Context.AlarmService);
                if (alarmManager is null)
                    return false;

                var intent = new Intent(appContext, typeof(AlarmBroadcastReceiver));
                intent.PutExtra(ExtraTitle, title);
                intent.PutExtra(ExtraMessage, message);
                intent.PutExtra(ExtraAlarmId, alarmId);

                var pendingIntent = PendingIntent.GetBroadcast(
                    appContext,
                    alarmId,
                    intent,
                    PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

                if (pendingIntent is null)
                    return false;

                long triggerAtMillis = CreateCalendarForAlarm(alarmPoint).TimeInMillis;

                if (!PermissionCheck.PermissionManager.HasExactAlarmPermission())
                {
                    // Exact alarms would throw; an inexact one may ring some minutes late but still rings.
                    alarmManager.SetAndAllowWhileIdle(AlarmType.RtcWakeup, triggerAtMillis, pendingIntent);
                    return false;
                }

                if (showAsAlarmClock)
                {
                    // Alarm clock alarms are never deferred by Doze/OEM battery savers and show up as the system's next alarm.
                    alarmManager.SetAlarmClock(new AlarmManager.AlarmClockInfo(triggerAtMillis, CreateShowAppIntent(appContext)), pendingIntent);
                }
                else
                {
                    alarmManager.SetExactAndAllowWhileIdle(AlarmType.RtcWakeup, triggerAtMillis, pendingIntent);
                }

                return true;
            }
            catch (Exception exSwallowed)
            {
                global::Launcher21.AppLog.Swallowed(exSwallowed);
                return false;
            }
        }

        /// <summary>Exact wake-up alarm, or an inexact one if "Alarms &amp; reminders" is not allowed.</summary>
        internal static void SetWakeup(AlarmManager alarmManager, long triggerAtMillis, PendingIntent pendingIntent)
        {
            if (PermissionCheck.PermissionManager.HasExactAlarmPermission())
                alarmManager.SetExactAndAllowWhileIdle(AlarmType.RtcWakeup, triggerAtMillis, pendingIntent);
            else
                alarmManager.SetAndAllowWhileIdle(AlarmType.RtcWakeup, triggerAtMillis, pendingIntent);
        }

        private static PendingIntent? CreateShowAppIntent(Context context)
        {
            var intent = PermissionCheck.LauncherHelper.CreateShowAppIntent(context);

            return PendingIntent.GetActivity(context, AlarmIdDaily, intent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);
        }

        private static Java.Util.Calendar CreateCalendarForAlarm(DateTime alarmPoint)
        {
            var locale = Java.Util.Locale.Germany ?? Java.Util.Locale.Default;
            var calendar = Java.Util.Calendar.GetInstance(locale)!;
            calendar.FirstDayOfWeek = Java.Util.Calendar.Monday;
            calendar.TimeInMillis = Java.Lang.JavaSystem.CurrentTimeMillis();
            calendar.Set(Java.Util.CalendarField.Year, alarmPoint.Year);
            calendar.Set(Java.Util.CalendarField.Month, alarmPoint.Month - 1);
            calendar.Set(Java.Util.CalendarField.DayOfMonth, alarmPoint.Day);
            calendar.Set(Java.Util.CalendarField.HourOfDay, alarmPoint.Hour);
            calendar.Set(Java.Util.CalendarField.Minute, alarmPoint.Minute);
            calendar.Set(Java.Util.CalendarField.Second, alarmPoint.Second);
            calendar.Set(Java.Util.CalendarField.Millisecond, 0);

            // If alarm time has already passed, increment day by 1
            if (calendar.TimeInMillis <= Java.Lang.JavaSystem.CurrentTimeMillis())
            {
                calendar.Add(Java.Util.CalendarField.DayOfMonth, 1);
            }

            return calendar;
        }

        private bool CancelAlarm(Context context, int alarmId)
        {
            try
            {
                var alarmManager = (AlarmManager?)context.GetSystemService(Context.AlarmService);
                if (alarmManager is null)
                    return false;

                var intent = new Intent(Android.App.Application.Context, typeof(AlarmBroadcastReceiver));
                var pendingIntent = PendingIntent.GetBroadcast(
                    Android.App.Application.Context, 
                    alarmId, 
                    intent, 
                    PendingIntentFlags.NoCreate | PendingIntentFlags.Immutable);

                if (pendingIntent is not null)
                {
                pendingIntent.Cancel();
                alarmManager.Cancel(pendingIntent);
                }

                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        }

    [BroadcastReceiver]
    internal sealed class BroadcastReceiverNotifications : BroadcastReceiver
    {
        public override void OnReceive(Context? context, Intent? intent)
        {
            if (context is null || intent is null)
                return;

            try
            {
                MainActivity.Instance?.AppsCheckNotifications();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }

    /// <summary>
    /// SnapHelper extension that orients items to the top instead of center
    /// </summary>
    public sealed class StartSnapHelper : LinearSnapHelper
    {
        private OrientationHelper? _verticalHelper;
        private OrientationHelper? _horizontalHelper;

        public override void AttachToRecyclerView(RecyclerView? recyclerView)
        {
            try
            {
                if (recyclerView?.GetOnFlingListener() is null)
                {
                    base.AttachToRecyclerView(recyclerView);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public override int[]? CalculateDistanceToFinalSnap(RecyclerView.LayoutManager? layoutManager, View? targetView)
        {
            if (layoutManager is null || targetView is null)
                return null;

            try
            {
                int[] distances = new int[2];

                if (layoutManager.CanScrollHorizontally())
                {
                    var helper = GetHorizontalHelper(layoutManager);
                    distances[0] = helper is not null ? DistanceToStart(targetView, helper) : 0;
                }

                if (layoutManager.CanScrollVertically())
                {
                    var helper = GetVerticalHelper(layoutManager);
                    distances[1] = helper is not null ? DistanceToStart(targetView, helper) : 0;
                }

                return distances;
            }
            catch (Exception)
            {
                return base.CalculateDistanceToFinalSnap(layoutManager, targetView);
            }
        }

        private static int DistanceToStart(View targetView, OrientationHelper helper)
        {
            try
            {
                return helper.GetDecoratedStart(targetView) - helper.StartAfterPadding;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        public override View? FindSnapView(RecyclerView.LayoutManager? layoutManager)
        {
            if (layoutManager is not LinearLayoutManager linearLayoutManager)
                return base.FindSnapView(layoutManager);

            try
            {
                var helper = layoutManager.CanScrollHorizontally() 
                    ? GetHorizontalHelper(layoutManager) 
                    : GetVerticalHelper(layoutManager);

                return helper is not null ? GetStartView(linearLayoutManager, helper) : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static View? GetStartView(LinearLayoutManager layoutManager, OrientationHelper helper)
        {
            try
            {
                int firstChild = layoutManager.FindFirstVisibleItemPosition();
                if (firstChild == RecyclerView.NoPosition)
                    return null;

                bool isLastItem = layoutManager.FindLastCompletelyVisibleItemPosition() == layoutManager.ItemCount - 1;
                if (isLastItem)
                    return null;

                View? child = layoutManager.FindViewByPosition(firstChild);
                if (child is null)
                    return null;

                int decoratedEnd = helper.GetDecoratedEnd(child);
                int decoratedMeasurement = helper.GetDecoratedMeasurement(child);

                // If more than half is visible, snap to this view
                if (decoratedEnd >= decoratedMeasurement / 2 && decoratedEnd > 0)
                {
                    return child;
                }

                // Otherwise snap to next view
                return layoutManager.FindViewByPosition(firstChild + 1);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private OrientationHelper? GetVerticalHelper(RecyclerView.LayoutManager layoutManager)
        {
            try
            {
                return _verticalHelper ??= OrientationHelper.CreateVerticalHelper(layoutManager);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private OrientationHelper? GetHorizontalHelper(RecyclerView.LayoutManager layoutManager)
        {
            try
            {
                return _horizontalHelper ??= OrientationHelper.CreateHorizontalHelper(layoutManager);
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

}
