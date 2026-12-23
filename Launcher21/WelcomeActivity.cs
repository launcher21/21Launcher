using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Runtime;
using Android.Views;
using Android.Widget;
using AndroidX.AppCompat.App;

namespace Launcher21;

[Activity(
    Label = "@string/WelcomeTitle",
    Theme = "@style/AppThemeLauncher",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.UiMode,
    ScreenOrientation = ScreenOrientation.FullUser)]
public class WelcomeActivity : AppCompatActivity
{
    private PermissionCheck.AppStartFlow? _startFlow;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Window?.SetFlags(WindowManagerFlags.Fullscreen, WindowManagerFlags.Fullscreen);
        SetContentView(Resource.Layout.Welcome);

        BuildPermissionList();

        var btnContinue = FindViewById<Button>(Resource.Id.welcomeButtonContinue);
        if (btnContinue is not null)
        {
            btnContinue.Click += (_, _) =>
            {
                new SimpleStorage("AppFlow").Put("WelcomeShown", true);
                btnContinue.Visibility = ViewStates.Gone;
                CreateStartFlow().Start();
            };
        }

        // Recreated while a system page was open: "Continue" was already pressed, so carry on in OnResume
        if (new SimpleStorage("AppFlow").Get("WelcomeShown", false))
        {
            if (btnContinue is not null)
                btnContinue.Visibility = ViewStates.Gone;
            CreateStartFlow();
        }
    }

    private PermissionCheck.AppStartFlow CreateStartFlow() =>
        _startFlow ??= new PermissionCheck.AppStartFlow(this, () => RunOnUiThread(Finish));

    protected override void OnResume()
    {
        base.OnResume();
        _startFlow?.Start();
    }

    protected override void OnPause()
    {
        _startFlow?.OnActivityPaused();
        base.OnPause();
    }

    protected override void OnDestroy()
    {
        _startFlow?.Dispose();
        base.OnDestroy();
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, [GeneratedEnum] Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        _startFlow?.PermissionManager?.OnRequestPermissionsResult(requestCode, permissions, grantResults);
    }

    private void BuildPermissionList()
    {
        var container = FindViewById<LinearLayout>(Resource.Id.welcomePermissionList);
        if (container is null) return;

        (int titleRes, int detailRes)[] items =
        [
            (Resource.String.PermissionLoation,                   Resource.String.PermissionLoationMessage),
            (Resource.String.PermissionCalendar,                  Resource.String.PermissionCalendarMessage),
            (Resource.String.PermissionNearbyWifi,                Resource.String.PermissionNearbyWifiMessage),
            (Resource.String.PermissionMediaImages,               Resource.String.PermissionMediaImagesMessage),
            (Resource.String.PermissionLauncher,                  Resource.String.PermissionLauncherMessage),
            (Resource.String.PermissionNotificationsCreateButton, Resource.String.PermissionNotificationsCreateMessage),
            (Resource.String.PermissionNotifications,             Resource.String.PermissionNotificationsMessage),
            (Resource.String.PermissionBatteryOptimization,       Resource.String.PermissionBatteryOptimizationMessage),
        ];

        foreach (var (titleRes, detailRes) in items)
            AddPermissionItem(container, GetString(titleRes), GetString(detailRes));
    }

    private void AddPermissionItem(LinearLayout container, string title, string detail)
    {
        int dp2  = DpToPx(2);
        int dp8  = DpToPx(8);
        int dp12 = DpToPx(12);

        // Wrapper adds a small gap between items
        var wrapper = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical,
            LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.WrapContent) { BottomMargin = dp2 }
        };

        // Clickable header row
        var header = new LinearLayout(this)
        {
            Orientation = Orientation.Horizontal,
            LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.WrapContent)
        };
        header.SetBackgroundColor(Android.Graphics.Color.ParseColor("#FF1A1A1A"));
        header.SetPadding(dp12, dp12, dp12, dp12);

        var titleView = new TextView(this)
        {
            Text = title,
            TextSize = 14f,
            LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)
        };
        titleView.SetTextColor(Android.Graphics.Color.White);

        var chevron = new TextView(this)
        {
            Text = "▼",
            TextSize = 11f,
            LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent,
                ViewGroup.LayoutParams.WrapContent) { LeftMargin = dp8 }
        };
        chevron.SetTextColor(Android.Graphics.Color.ParseColor("#FFFFC107"));

        header.AddView(titleView);
        header.AddView(chevron);

        // Detail text, initially hidden
        var detailView = new TextView(this)
        {
            Text = detail,
            TextSize = 13f,
            Visibility = ViewStates.Gone,
            LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.WrapContent)
        };
        detailView.SetPadding(dp12, dp8, dp12, dp12);
        detailView.SetTextColor(Android.Graphics.Color.ParseColor("#FFAAAAAA"));
        detailView.SetBackgroundColor(Android.Graphics.Color.ParseColor("#FF111111"));

        header.Click += (_, _) =>
        {
            bool isExpanded = detailView.Visibility == ViewStates.Visible;
            detailView.Visibility = isExpanded ? ViewStates.Gone : ViewStates.Visible;
            chevron.Text = isExpanded ? "▼" : "▲";
        };

        wrapper.AddView(header);
        wrapper.AddView(detailView);
        container.AddView(wrapper);
    }

    private int DpToPx(int dp) =>
        (int)(dp * (Resources?.DisplayMetrics?.Density ?? 1f) + 0.5f);
}
