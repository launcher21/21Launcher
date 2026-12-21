using Android.Content.Res;
using Android.OS;
using Android.Views;
using Launcher21.Models.Apps;
using System.Drawing;

namespace Launcher21
{
    public class HomeStartClockNotifications : AndroidX.Fragment.App.Fragment
    {
        public event EventHandler<string>? JumpToAppsWithNotifications;
        private View myView = null!;
        private Size myViewSize;
        private bool myViewIsDrawn = false;

        private const int UpdateInterval = 1; //Minutes
        private DateTime UpdateLastTime = DateTime.MinValue;
        private bool UpdateRunning = false;

        private bool VisibleToUser = false;

        // Cached view references - avoids repeated JNI allocations on every 1-minute data refresh
        private Android.Widget.LinearLayout? _llMain;
        private Android.Widget.LinearLayout? _llLoading;
        private NeoRectView? _cvCalls;
        private NeoRectView? _cvNotes;
        private NeoRectView? _cvAlarm;
        private NeoRectView? _cvMessages;
        private NeoRectView? _cvSocial;
        private NeoRectView? _cvEmail;
        private NeoRectView? _cvNone;
        private Android.Widget.TextView? _tvCalls;
        private Android.Widget.TextView? _tvNotes;
        private Android.Widget.TextView? _tvAlarm;
        private Android.Widget.TextView? _tvMessages;
        private Android.Widget.TextView? _tvSocial;
        private Android.Widget.TextView? _tvEmail;
        private Handler? _mainHandler;  // cached - avoids a new JNI wrapper per PostDelayed
        public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
        {
            try
            {
                //base.OnCreateView(inflater, container, savedInstanceState);

                myView = inflater.Inflate(Resource.Layout.HomeStartClockNotifications, null)!;
                try { myView.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.AddGlobalLayout(ViewTreeObserver_GlobalLayout); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                CacheViews();
                if (Looper.MainLooper is { } looper)
                    _mainHandler = new Handler(looper);

                InitEvents();

                return myView;
            }
            catch (Exception) { return null; }
        }

        public override void OnCreate(Bundle? savedInstanceState)
        {
            try
            {
                base.OnCreate(savedInstanceState);

                myViewIsDrawn = false;
                VisibleToUser = false;
                UpdateLastTime = DateTime.MinValue;
                UpdateRunning = false;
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

        private void CacheViews()
        {
            _llMain    = myView.FindViewById<Android.Widget.LinearLayout>(Resource.Id.linearLayoutHomeNotificationMain);
            _llLoading = myView.FindViewById<Android.Widget.LinearLayout>(Resource.Id.viewLoadingHomeStartNotifications);
            _cvCalls    = myView.FindViewById<NeoRectView>(Resource.Id.cardViewHomeNotificationCalls);
            _cvNotes    = myView.FindViewById<NeoRectView>(Resource.Id.cardViewHomeNotificationNotes);
            _cvAlarm    = myView.FindViewById<NeoRectView>(Resource.Id.cardViewHomeNotificationAlarm);
            _cvMessages = myView.FindViewById<NeoRectView>(Resource.Id.cardViewHomeNotificationMessages);
            _cvSocial   = myView.FindViewById<NeoRectView>(Resource.Id.cardViewHomeNotificationSocial);
            _cvEmail    = myView.FindViewById<NeoRectView>(Resource.Id.cardViewHomeNotificationEmail);
            _cvNone     = myView.FindViewById<NeoRectView>(Resource.Id.cardViewHomeNotificationNone);
            _tvCalls    = myView.FindViewById<Android.Widget.TextView>(Resource.Id.textViewHomeNotificationCallsValue);
            _tvNotes    = myView.FindViewById<Android.Widget.TextView>(Resource.Id.textViewHomeNotificationNotesValue);
            _tvAlarm    = myView.FindViewById<Android.Widget.TextView>(Resource.Id.textViewHomeNotificationAlarmValue);
            _tvMessages = myView.FindViewById<Android.Widget.TextView>(Resource.Id.textViewHomeNotificationMessagesValue);
            _tvSocial   = myView.FindViewById<Android.Widget.TextView>(Resource.Id.textViewHomeNotificationSocialValue);
            _tvEmail    = myView.FindViewById<Android.Widget.TextView>(Resource.Id.textViewHomeNotificationEmailValue);
        }

        private void SetLayout()
        {
            try
            {
                if (_llMain is not null)
                    AppLayout.AppLayoutApply(_llMain);
                myView.RequestLayout();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void InitEvents()
        {
            try
            {
                BindClick(Resource.Id.cardViewHomeNotificationNotes, JumpToNotificationApps);
                BindClick(Resource.Id.cardViewHomeNotificationCalls, JumpToNotificationApps);
                BindClick(Resource.Id.cardViewHomeNotificationAlarm, JumpToNotificationApps);
                BindClick(Resource.Id.cardViewHomeNotificationMessages, JumpToNotificationApps);
                BindClick(Resource.Id.cardViewHomeNotificationSocial, JumpToNotificationApps);
                BindClick(Resource.Id.cardViewHomeNotificationEmail, JumpToNotificationApps);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void BindClick(int resourceId, EventHandler handler)
        {
            if (myView.FindViewById<NeoRectView>(resourceId) is not { } card) return;
            card.Click -= handler;
            card.Click += handler;
        }

        private void JumpToNotificationApps(object? sender, EventArgs e)
        {
            try
            {
                string noteCategory = "";
                if (sender is not NeoRectView myCardView) return;
                switch (myCardView.Id)
                {
                    case Resource.Id.cardViewHomeNotificationNotes: noteCategory = "notes"; break;
                    case Resource.Id.cardViewHomeNotificationCalls: noteCategory = "call"; break;
                    case Resource.Id.cardViewHomeNotificationAlarm: noteCategory = "alarm"; break;
                    case Resource.Id.cardViewHomeNotificationMessages: noteCategory = "message"; break;
                    case Resource.Id.cardViewHomeNotificationSocial: noteCategory = "socialmedia"; break;
                    case Resource.Id.cardViewHomeNotificationEmail: noteCategory = "email"; break;
                }
                if (Activity is not null && NLService.Instance is { } service && service.GetNotifications(noteCategory).Count > 0)
                {
                    new NotificationListDialog(Activity, noteCategory).Show();
                    return;
                }
                JumpToAppsWithNotifications?.Invoke(this, noteCategory);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void InitData()
        {
            try
            {
                if (Activity is not null && myView is not null)
                {
                    (_mainHandler ?? new Handler(Looper.MainLooper!)).PostDelayed(delegate
                    {
                        try
                        {
                            Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            if (!UpdateRunning)
                            {
                                UpdateRunning = true;

                                UpdateLastTime = DateTime.Now;

                                int AppNotesCalls = 0;
                                int AppNotesNotes = 0;
                                int AppNotesAlarm = 0;
                                int AppNotesMessages = 0;
                                int AppNotesSocial = 0;
                                int AppNotesEmail = 0;

                                int visisbleCount = 0;

                                AppNotifications myAppNotifications = new AppNotifications();
                                List<AppNotification> myNotes = NLService.Instance is { } service
                                    ? service.GetNotificationCounts()
                                    : myAppNotifications.LoadAppNotifications();
                                foreach (AppNotification note in myNotes)
                                {
                                    if (DataPoolApps.AppIsVisible(note.App))
                                    {
                                        switch (note.Category)
                                        {
                                            case "call": AppNotesCalls += note.Notifications; break;
                                            case "notes": AppNotesNotes += note.Notifications; break;
                                            case "alarm": AppNotesAlarm += note.Notifications; break;
                                            case "message": AppNotesMessages += note.Notifications; break;
                                            case "socialmedia": AppNotesSocial += note.Notifications; break;
                                            case "email": AppNotesEmail += note.Notifications; break;
                                        }
                                    }
                                    else
                                    {
                                        myAppNotifications.RemoveNotifications(note.App);
                                    }
                                }

                                if (_llMain is not null) _llMain.Visibility = ViewStates.Visible;

                                if (AppNotesCalls > 0)
                                {
                                    if (_cvCalls is not null) _cvCalls.Visibility = ViewStates.Visible;
                                    if (_tvCalls is not null) _tvCalls.Text = AppNotesCalls.ToString();
                                    visisbleCount += 1;
                                }
                                else
                                {
                                    if (_cvCalls is not null) _cvCalls.Visibility = ViewStates.Gone;
                                }
                                if (AppNotesNotes > 0)
                                {
                                    if (_cvNotes is not null) _cvNotes.Visibility = ViewStates.Visible;
                                    if (_tvNotes is not null) _tvNotes.Text = AppNotesNotes.ToString();
                                    visisbleCount += 1;
                                }
                                else
                                {
                                    if (_cvNotes is not null) _cvNotes.Visibility = ViewStates.Gone;
                                }
                                if (AppNotesAlarm > 0)
                                {
                                    if (_cvAlarm is not null) _cvAlarm.Visibility = ViewStates.Visible;
                                    if (_tvAlarm is not null) _tvAlarm.Text = AppNotesAlarm.ToString();
                                    visisbleCount += 1;
                                }
                                else
                                {
                                    if (_cvAlarm is not null) _cvAlarm.Visibility = ViewStates.Gone;
                                }
                                if (AppNotesMessages > 0)
                                {
                                    if (_cvMessages is not null) _cvMessages.Visibility = ViewStates.Visible;
                                    if (_tvMessages is not null) _tvMessages.Text = AppNotesMessages.ToString();
                                    visisbleCount += 1;
                                }
                                else
                                {
                                    if (_cvMessages is not null) _cvMessages.Visibility = ViewStates.Gone;
                                }
                                if (AppNotesSocial > 0)
                                {
                                    if (_cvSocial is not null) _cvSocial.Visibility = ViewStates.Visible;
                                    if (_tvSocial is not null) _tvSocial.Text = AppNotesSocial.ToString();
                                    visisbleCount += 1;
                                }
                                else
                                {
                                    if (_cvSocial is not null) _cvSocial.Visibility = ViewStates.Gone;
                                }
                                if (AppNotesEmail > 0)
                                {
                                    if (_cvEmail is not null) _cvEmail.Visibility = ViewStates.Visible;
                                    if (_tvEmail is not null) _tvEmail.Text = AppNotesEmail.ToString();
                                    visisbleCount += 1;
                                }
                                else
                                {
                                    if (_cvEmail is not null) _cvEmail.Visibility = ViewStates.Gone;
                                }

                                if (visisbleCount == 0)
                                {
                                    if (_cvNone is not null) _cvNone.Visibility = ViewStates.Visible;
                                }
                                else
                                {
                                    if (_cvNone is not null) _cvNone.Visibility = ViewStates.Gone;
                                }

                                if (_llLoading is not null) _llLoading.Visibility = ViewStates.Invisible;

                                SetLayout();

                                if (_llMain is not null) _llMain.Invalidate();

                                UpdateRunning = false;
                            }
                        }
                        catch (Exception)
                        {
                            UpdateRunning = false;
                            if (_llLoading is not null) _llLoading.Visibility = ViewStates.Invisible;
                        }
                    });
                        }
                        catch (Exception)
                        {
                            UpdateRunning = false;
                            if (_llLoading is not null) _llLoading.Visibility = ViewStates.Invisible;
                        }
                    }, 250);
                }
            }
            catch (Exception) { UpdateRunning = false; }
        }
        public void Reload()
        {
            try
            {
                if (Activity != null && myView != null)
                {
                    Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            UpdateRunning = false; // Force reset - explicit reload overrides any stuck state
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
                if (Activity != null && myView != null)
                {
                    Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            if (SettingsChange) { UpdateLastTime = DateTime.MinValue; InitData(); }
                            SetLayout();
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void SetVisibleToUser(bool visible)
        {
            try
            {
                if (Activity != null && myView != null)
                {
                    VisibleToUser = visible;
                    Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            if (VisibleToUser) SetLayout();
                            if (VisibleToUser) { UpdateRunning = false; InitData(); }
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void CheckNotifications()
        {
            try
            {
                if (Activity != null && myView != null)
                {
                    Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            UpdateRunning = false;
                            InitData();
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void TimerSwitchTick()
        {
            try
            {
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
}