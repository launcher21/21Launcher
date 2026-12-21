using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using AndroidX.Activity.Result;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.ViewPager2.Widget;
using Google.Android.Material.Tabs;
using static Launcher21.AppDimension;

namespace Launcher21;

public sealed class SettingsMain : AndroidX.Fragment.App.FragmentActivity
{
    public event EventHandler<SettingResult>? Closed;
    public event EventHandler<int>? ShowModuleSettings;
    public event EventHandler<ModuleInfo>? ShowSingleModuleSettings;
    public Func<int, List<ModuleInfo>>? ModuleProvider { get; set; }
    public event EventHandler? LayoutReloadRequest;
    public event EventHandler? KeepScreenOnTimesChanged;

    private readonly Context _context;
    private readonly ActivityResultLauncher _mainActivityResultLauncher;
    private Dialog? _popupDialog;
    private bool _isDirty;

    private SettingsGeneral? _settingsGeneral;
    private SettingsPage? _settingsPage;
    private ViewPagerPageAdapter? _adapter;

    public SettingsMain(Context context, ActivityResultLauncher mainActivityResultLauncher)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(mainActivityResultLauncher);
        
        _context = context;
        _mainActivityResultLauncher = mainActivityResultLauncher;
    }

    public void ShowDialog()
    {
        _popupDialog = new Dialog(_context);
        _popupDialog.SetContentView(Resource.Layout.SettingsMain);
        AppLayout.SetPopUpLayout(_popupDialog, AppLayout.AppSize?.Orientation == Android.Content.Res.Orientation.Landscape ? PopUpDialogSize.MediumSquare : PopUpDialogSize.Medium);
        _popupDialog.DismissEvent += OnCloseEvent;
        _popupDialog.Show();

        SetLayout();
        Init();
    }

    private void SetLayout()
    {
        if (_popupDialog is null) return;

        AppLayout.AppLayoutApply(_popupDialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutSettingsMain)!);

        _popupDialog.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSettingsMainHeader)
            ?.SetBackgroundColor(AppLayout.AppStyle!.ColorAccentAlternativ);

        if (_popupDialog.FindViewById<TabLayout>(Resource.Id.tablayoutSettingsMain) is { } tabLayout)
        {
            tabLayout.SetBackgroundColor(AppLayout.AppStyle!.ColorAccentAlternativ);
            ApplySettingsTabBorders(tabLayout);
        }

        if (_popupDialog.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsMainClose) is { } closeButton)
            closeButton.Click += (_, _) => _popupDialog.Dismiss();
    }

    private void Init()
    {
        if (_popupDialog?.FindViewById<ViewPager2>(Resource.Id.viewpagerSettingsMain) is not { } viewPager)
            return;

        viewPager.OffscreenPageLimit = Helpers.DevicePerformance.RecommendedOffscreenPageLimit;
        viewPager.NestedScrollingEnabled = false;

        if (_context is not MainActivity mainActivity)
            return;

        _adapter?.RemoveAllFragments();
        var adapter = new ViewPagerPageAdapter(mainActivity);
        _adapter = adapter;
        List<TabLayoutItem> tabItems = [];

        _settingsGeneral = new SettingsGeneral(_context);
        _settingsGeneral.LayoutReloadRequest += LayoutReloadRequestEvent;
        _settingsGeneral.DialogRefreshRequest += DialogRefreshRequestEvent;
        _settingsGeneral.KeepScreenOnTimesChanged += KeepScreenOnTimesChangedEvent;
        _settingsGeneral.RestartRequest += (_, _) => _popupDialog?.Dismiss();
        _settingsGeneral.CloseRequest += (_, _) => _popupDialog?.Dismiss();
        _settingsGeneral.ThemeEditorRequest += ThemeEditorRequestEvent;
        adapter.AddFragment(_settingsGeneral, "SettingsGeneral");
        tabItems.Add(new TabLayoutItem(tabItems.Count, 
            _context.Resources?.GetString(Resource.String.SettingsGeneral) ?? "", 
            "SettingsGeneral"));

        _settingsPage = new SettingsPage(_context);
        _settingsPage.ShowModuleSettings += ShowModuleSettingsEvent;
        _settingsPage.ModuleProvider = ModuleProvider;
        _settingsPage.ShowSingleModuleSettings += (_, m) => ShowSingleModuleSettings?.Invoke(this, m);
        adapter.AddFragment(_settingsPage, "SettingsPages");
        tabItems.Add(new TabLayoutItem(tabItems.Count, 
            _context.Resources?.GetString(Resource.String.SettingsPage) ?? "", 
            "SettingsPages"));

        viewPager.Adapter = adapter;

        if (_popupDialog.FindViewById<TabLayout>(Resource.Id.tablayoutSettingsMain) is { } tabLayout)
        {
            new TabLayoutMediator(tabLayout, viewPager, true, true, 
                new TabLayoutConfigurationStrategy(tabItems)).Attach();
            ApplySettingsTabBorders(tabLayout);
        }

        var pageChangeCallBack = new ViewPagerPageChangeCallBack(tabItems.Count);
        pageChangeCallBack.PageSelected -= ViewPagerPageSelected;
        pageChangeCallBack.PageSelected += ViewPagerPageSelected;
        viewPager.RegisterOnPageChangeCallback(pageChangeCallBack);
    }

    private void ApplySettingsTabBorders(TabLayout tabLayout) => ApplySettingsTabBorders(tabLayout, _context);

    /// <summary>Framed tab buttons with highlighted selection, as used in the settings dialog.</summary>
    internal static void ApplySettingsTabBorders(TabLayout tabLayout, Context context)
    {
        if (AppLayout.AppStyle is not { } style) return;
        if (tabLayout.GetChildAt(0) is not ViewGroup strip) return;

        float density = context.Resources?.DisplayMetrics?.Density ?? 1f;
        int strokePx = Math.Max(1, (int)density);

        for (int i = 0; i < strip.ChildCount; i++)
        {
            if (strip.GetChildAt(i) is not { } tabView) continue;

            var normalBg = new GradientDrawable();
            normalBg.SetShape(ShapeType.Rectangle);
            normalBg.SetCornerRadius(density * 2f);
            normalBg.SetStroke(strokePx, style.ColorText);
            normalBg.SetColor(Color.Transparent);

            var selectedBg = new GradientDrawable();
            selectedBg.SetShape(ShapeType.Rectangle);
            selectedBg.SetCornerRadius(density * 2f);
            selectedBg.SetStroke(strokePx, style.ColorText);
            selectedBg.SetColor(new Color(style.ColorText.R, style.ColorText.G, style.ColorText.B, (byte)60));

            var tabBg = new StateListDrawable();
            tabBg.AddState(new[] { Android.Resource.Attribute.StateSelected }, selectedBg);
            tabBg.AddState(Array.Empty<int>(), normalBg);

            tabView.Background = tabBg;
        }
    }

    private void ShowModuleSettingsEvent(object? sender, int e) =>
        ShowModuleSettings?.Invoke(this, e);

    private void LayoutReloadRequestEvent(object? sender, EventArgs e)
    {
        LayoutReloadRequest?.Invoke(this, EventArgs.Empty);
        SetLayout();
    }

    private void DialogRefreshRequestEvent(object? sender, EventArgs e) => SetLayout();

    private void ThemeEditorRequestEvent(object? sender, AppLayout.AppModeValue startMode)
    {
        _popupDialog?.Dismiss();
        AppLayout.PopUpShowing = true;

        var editor = new ThemeEditorDialog(_context, startMode);
        editor.Closed += (_, applied) =>
        {
            AppLayout.PopUpShowing = false;
            if (!applied) return;
            Closed?.Invoke(this, new SettingResult(0, true, editor.SystemBarsChanged, true, false, false));
        };
    }

    private void KeepScreenOnTimesChangedEvent(object? sender, EventArgs e) => 
        KeepScreenOnTimesChanged?.Invoke(this, EventArgs.Empty);

    private async void OnCloseEvent(object? sender, EventArgs args)
    {
        // Tab fragments live in the Activity's FragmentManager - remove them so they
        // do not accumulate with every opening of the settings dialog.
        _adapter?.RemoveAllFragments(executePending: false);
        _adapter = null;

        // ViewPager2's FragmentStateAdapter registers itself on the Activity lifecycle and only
        // unregisters when it is detached from the RecyclerView. Without this the whole dialog
        // (incl. all settings fragments and views) stays reachable after every opening.
        try
        {
            if (_popupDialog?.FindViewById<ViewPager2>(Resource.Id.viewpagerSettingsMain) is { } viewPager)
                viewPager.Adapter = null;
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

        if (_settingsGeneral is null)
        {
            Closed?.Invoke(this, new SettingResult(0, GetIsDirty(), false));
            return;
        }

        if (_settingsGeneral.modeChangedBySettingDialog && 
            (_settingsGeneral.appModeOnOpen is AppLayout.AppModeSettingsValue.autolight 
                or AppLayout.AppModeSettingsValue.autosystem))
        {
            var oldMode = _settingsGeneral.appModeOnOpen switch
            {
                AppLayout.AppModeSettingsValue.autosystem => 
                    _context.Resources?.GetString(Resource.String.ModeAutoSystem),
                AppLayout.AppModeSettingsValue.autolight => 
                    _context.Resources?.GetString(Resource.String.ModeAutoLight),
                _ => string.Empty
            };

            if (!string.IsNullOrEmpty(oldMode))
            {
                var quotedOldMode = $"'{oldMode}'";
                var dialogs = new Dialogs(_context);
                var title = _context.Resources?.GetString(Resource.String.Settings) ?? "";
                var question = _context.Resources?.GetString(Resource.String.ModeResetQuestion)
                    ?.Replace("#1", quotedOldMode) ?? "";
                var yesText = _context.Resources?.GetString(Resource.String.Yes) ?? "";
                var noText = _context.Resources?.GetString(Resource.String.No) ?? "";

                var response = await dialogs.QuestionBox(title, question, yesText, noText);
                
                if (string.Equals(response, yesText, StringComparison.Ordinal))
                {
                    var layoutMode = _settingsGeneral.appModeOnOpen switch
                    {
                        AppLayout.AppModeSettingsValue.autosystem => "autosystem",
                        AppLayout.AppModeSettingsValue.autolight => "autolight",
                        _ => null
                    };

                    if (layoutMode is not null)
                    {
                        AppLayout.storageUserSettings!.Put("LayoutMode", layoutMode);
                        _isDirty = true;
                    }
                }
            }
        }

        Closed?.Invoke(this, new SettingResult(0, GetIsDirty(), _settingsGeneral.isRestartRequired, GetNeedsLayoutRefresh(), GetNeedsPageInit(), GetNeedsModuleRefresh()));
    }

    private bool GetIsDirty() =>
        _isDirty || 
        _settingsGeneral?.isDirty == true || 
        _settingsPage?.isDirty == true;

    private bool GetNeedsLayoutRefresh() =>
        _settingsGeneral?.needsLayoutRefresh == true ||
        _settingsPage?.isDirty == true;

    private bool GetNeedsPageInit() => _settingsPage?.isDirty == true;

    private bool GetNeedsModuleRefresh() => false;

    private void ViewPagerPageSelected(object? sender, int position)
    {
        // Implementierung bei Bedarf hinzufügen
    }
}