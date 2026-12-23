using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Service.Notification;
using Android.Views;
using static Launcher21.AppDimension;

namespace Launcher21
{
    /// <summary>
    /// Shows the active notifications of one category (from <see cref="NLService"/>).
    /// Tap opens the notification, the close button dismisses it.
    /// </summary>
    public sealed class NotificationListDialog
    {
        private readonly Context _context;
        private readonly string _category;
        private AndroidX.AppCompat.App.AlertDialog? _alertDialog;
        private LinearLayout? _list;

        public NotificationListDialog(Context context, string category)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _category = category;
        }

        private float Density => _context.Resources?.DisplayMetrics?.Density ?? 1f;
        private int Dp(int value) => (int)(value * Density);

        public void Show()
        {
            try
            {
                var dialog = new Dialogs(_context).CreateStyledDialog(_context.GetString(Resource.String.Notifications), out var closeButton);

                int pad = Dp(16);
                var root = new LinearLayout(_context) { Orientation = Android.Widget.Orientation.Vertical };
                _list = new LinearLayout(_context) { Orientation = Android.Widget.Orientation.Vertical };
                var scroll = new ScrollView(_context);
                scroll.AddView(_list);
                root.AddView(scroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));

                var buttons = new LinearLayout(_context) { Orientation = Android.Widget.Orientation.Horizontal };
                buttons.SetPadding(pad, pad / 2, pad, pad / 2);
                AddButton(buttons, _context.GetString(Resource.String.LayoutClose), () => _alertDialog?.Dismiss());
                AddButton(buttons, _context.GetString(Resource.String.NotificationsDismissAll), () =>
                {
                    if (NLService.Instance is { } service)
                    {
                        foreach (var sbn in service.GetNotifications(_category).Where(n => n.IsClearable))
                            service.Dismiss(sbn.Key);
                    }
                    _alertDialog?.Dismiss();
                });
                root.AddView(buttons);

                dialog.SetView(root);
                _alertDialog = dialog.Create();
                closeButton.Click += (_, _) => _alertDialog.Dismiss();

                FillList();
                _alertDialog.Show();
                AppLayout.SetPopUpLayout(_alertDialog, PopUpDialogSize.NoSize);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void AddButton(LinearLayout host, string text, Action onClick)
        {
            var button = new Button(_context) { Text = text };
            button.SetMinHeight(0);
            button.SetMinimumHeight(0);
            button.SetPadding(Dp(8), 0, Dp(8), 0);
            AppLayout.SetButtonStyle(button, false);
            var lp = new LinearLayout.LayoutParams(0, Dp(36), 1f);
            lp.SetMargins(Dp(4), 0, Dp(4), 0);
            host.AddView(button, lp);
            button.Click += (_, _) => onClick();
        }

        private void FillList()
        {
            if (_list is null)
                return;

            _list.RemoveAllViews();
            var notifications = NLService.Instance?.GetNotifications(_category) ?? [];
            if (notifications.Count == 0)
            {
                _alertDialog?.Dismiss();
                return;
            }

            foreach (var sbn in notifications)
                _list.AddView(CreateRow(sbn));

            AppLayout.AppLayoutApply(_list);
        }

        private View CreateRow(StatusBarNotification sbn)
        {
            int pad = Dp(16);
            var row = new LinearLayout(_context) { Orientation = Android.Widget.Orientation.Horizontal };
            row.SetGravity(GravityFlags.CenterVertical);
            row.SetPadding(pad, pad / 2, pad / 2, pad / 2);

            var icon = new ImageView(_context) { Tag = "nostyle" };
            try { icon.SetImageDrawable(_context.PackageManager?.GetApplicationIcon(sbn.PackageName ?? string.Empty)); }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            row.AddView(icon, new LinearLayout.LayoutParams(Dp(36), Dp(36)));

            var extras = sbn.Notification?.Extras;
            string title = extras?.GetCharSequence(Android.App.Notification.ExtraTitle)?.ToString() ?? AppLabel(sbn.PackageName);
            string text = extras?.GetCharSequence(Android.App.Notification.ExtraBigText)?.ToString()
                ?? extras?.GetCharSequence(Android.App.Notification.ExtraText)?.ToString()
                ?? string.Empty;
            DateTime posted = DateTimeOffset.FromUnixTimeMilliseconds(sbn.PostTime).LocalDateTime;
            string time = Android.Text.Format.DateFormat.GetTimeFormat(_context).Format(new Java.Util.Date(sbn.PostTime));
            if (posted.Date != DateTime.Today) time = posted.ToShortDateString() + " " + time;

            var texts = new LinearLayout(_context) { Orientation = Android.Widget.Orientation.Vertical };
            texts.SetPadding(pad, 0, pad / 2, 0);
            var header = new TextView(_context) { Text = $"{AppLabel(sbn.PackageName)} · {time}" };
            header.SetTextSize(Android.Util.ComplexUnitType.Sp, 12);
            header.Alpha = 0.7f;
            var titleView = new TextView(_context) { Text = title };
            titleView.SetTypeface(titleView.Typeface, TypefaceStyle.Bold);
            titleView.SetMaxLines(1);
            titleView.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            var textView = new TextView(_context) { Text = text };
            textView.SetMaxLines(3);
            textView.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            texts.AddView(header);
            texts.AddView(titleView);
            if (!string.IsNullOrWhiteSpace(text))
                texts.AddView(textView);
            row.AddView(texts, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

            if (sbn.IsClearable)
            {
                var dismiss = new ImageButton(_context) { Tag = "ColorForeground" };
                dismiss.SetImageResource(Resource.Drawable.FABClose);
                dismiss.SetScaleType(ImageView.ScaleType.CenterInside);
                dismiss.SetBackgroundColor(Color.Transparent);
                row.AddView(dismiss, new LinearLayout.LayoutParams(Dp(36), Dp(36)));
                dismiss.Click += (_, _) =>
                {
                    NLService.Instance?.Dismiss(sbn.Key);
                    _list?.RemoveView(row);
                    if (_list?.ChildCount == 0)
                        _alertDialog?.Dismiss();
                };
            }

            row.Click += (_, _) => Open(sbn);
            return row;
        }

        private void Open(StatusBarNotification sbn)
        {
            try
            {
                var notification = sbn.Notification;
                bool started = false;
                if (notification?.ContentIntent is { } intent)
                {
                    try
                    {
                        // Android 14+: the sender must explicitly allow the PendingIntent to start an activity.
                        Bundle? options = null;
                        if (Build.VERSION.SdkInt >= BuildVersionCodes.UpsideDownCake)
                        {
                            var activityOptions = Android.App.ActivityOptions.MakeBasic();
                            activityOptions.SetPendingIntentBackgroundActivityStartMode(Android.App.BackgroundActivityStartMode.Allowed);
                            options = activityOptions.ToBundle();
                        }
                        intent.Send(_context, 0, null, null, null, null, options);
                        started = true;
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                    if (started && (notification.Flags & Android.App.NotificationFlags.AutoCancel) != 0)
                        NLService.Instance?.Dismiss(sbn.Key);
                }
                if (!started && _context.PackageManager?.GetLaunchIntentForPackage(sbn.PackageName ?? string.Empty) is { } launch)
                {
                    launch.AddFlags(ActivityFlags.NewTask);
                    _context.StartActivity(launch);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            finally { _alertDialog?.Dismiss(); }
        }

        private string AppLabel(string? packageName)
        {
            try
            {
                if (string.IsNullOrEmpty(packageName) || _context.PackageManager is not { } pm)
                    return packageName ?? string.Empty;
                var info = pm.GetApplicationInfo(packageName, Android.Content.PM.PackageInfoFlags.MetaData);
                return pm.GetApplicationLabel(info)?.ToString() ?? packageName;
            }
            catch { return packageName ?? string.Empty; }
        }
    }
}
