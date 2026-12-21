using Android.Content;
using Android.Views.Animations;

namespace Launcher21;

[Activity(Label = "Alarm", LaunchMode = Android.Content.PM.LaunchMode.SingleTop, ExcludeFromRecents = true, DirectBootAware = true)]
public class Alarm : Activity
{
    private static WeakReference<Alarm>? _current;

    public static Intent CreateIntent(Context context, string title, string message)
    {
        var intent = new Intent(context, typeof(Alarm));
        intent.SetFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop);
        intent.PutExtra(SystemAlarm.ExtraTitle, title);
        intent.PutExtra(SystemAlarm.ExtraMessage, message);
        return intent;
    }

    /// <summary>
    /// Closes the alarm screen if it is open (e.g. when stop/snooze was pressed in the notification).
    /// </summary>
    public static void CloseCurrent()
    {
        if (_current is not null && _current.TryGetTarget(out var alarm) && !alarm.IsFinishing)
        {
            alarm.Finish();
        }
        _current = null;
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        SetShowWhenLocked(true);
        SetTurnScreenOn(true);
        Window?.AddFlags(Android.Views.WindowManagerFlags.KeepScreenOn);

        SetContentView(Resource.Layout.ViewAlarm);
        _current = new WeakReference<Alarm>(this);

        InitScreen(Intent?.GetStringExtra(SystemAlarm.ExtraTitle) ?? string.Empty, Intent?.GetStringExtra(SystemAlarm.ExtraMessage) ?? string.Empty);
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        if (intent is null)
            return;

        Intent = intent;
        InitScreen(intent.GetStringExtra(SystemAlarm.ExtraTitle) ?? string.Empty, intent.GetStringExtra(SystemAlarm.ExtraMessage) ?? string.Empty);
    }

    private void InitScreen(string title, string message)
    {
        if (string.IsNullOrEmpty(title))
        {
            title = Resources?.GetString(Resource.String.ApplicationName) ?? string.Empty;
        }
        
        if (string.IsNullOrEmpty(message))
        {
            message = Resources?.GetString(Resource.String.Alarm) ?? string.Empty;
        }

        var textView = FindViewById<TextView>(Resource.Id.textViewAlarmText);
        if (textView is not null)
        {
            textView.Text = message;
        }

        var snoozeButton = FindViewById<Button>(Resource.Id.buttonViewAlarmSnooze);
        var stopButton = FindViewById<Button>(Resource.Id.buttonViewAlarmStop);
        var mainView = FindViewById<LinearLayout>(Resource.Id.linearLayoutAlarmMain);

        if (snoozeButton is not null)
        {
            snoozeButton.Click -= ButtonSnoozeClick;
            snoozeButton.Click += ButtonSnoozeClick;
        }

        if (stopButton is not null)
        {
            stopButton.Click -= ButtonStopClick;
            stopButton.Click += ButtonStopClick;
        }

        if (mainView is not null)
        {
            mainView.Click -= ButtonStopClick;
            mainView.Click += ButtonStopClick;

            var anim = new AlphaAnimation(0.2f, 1.0f)
            {
                Duration = 500,
                StartOffset = 20,
                RepeatMode = RepeatMode.Reverse,
                RepeatCount = Animation.Infinite
            };
            mainView.StartAnimation(anim);
        }
    }

    private void ButtonSnoozeClick(object? sender, EventArgs e) 
        => StopAndCloseAlarm(doSnooze: true);

    private void ButtonStopClick(object? sender, EventArgs e) 
        => StopAndCloseAlarm();

    private void StopAndCloseAlarm(bool doSnooze = false)
    {
        try
        {
            if (doSnooze)
            {
                SystemAlarm.Snooze(this, Intent?.GetStringExtra(SystemAlarm.ExtraMessage) ?? string.Empty);
            }
            else
            {
                SystemAlarm.Stop(this);
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        finally
        {
            Finish();
        }
    }

    protected override void OnDestroy()
    {
        if (_current is not null && _current.TryGetTarget(out var alarm) && alarm == this)
        {
            _current = null;
        }

        base.OnDestroy();
    }
}