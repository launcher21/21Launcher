using Android.Content;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Runtime;
using Android.Transitions;
using Android.Views;
using Android.Views.InputMethods;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.RecyclerView.Widget;
using Google.Android.Material.CheckBox;
using Google.Android.Material.TextField;

namespace Launcher21;

public sealed class SettingsPage : AndroidX.Fragment.App.Fragment
{
    public event EventHandler<int>? ShowModuleSettings;
    public event EventHandler<ModuleInfo>? ShowSingleModuleSettings;
    public Func<int, List<ModuleInfo>>? ModuleProvider { get; set; }
    public bool isDirty { get; private set; }

    private Pages _pages = new();
    private View? _view;
    private readonly Context _context;

    /// <summary>Parameterless constructor required by Android/Mono for Fragment recreation.</summary>
    public SettingsPage() { _context = Android.App.Application.Context; }

    public SettingsPage(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
    {
        ArgumentNullException.ThrowIfNull(inflater);

        _view = inflater.Inflate(Resource.Layout.SettingsPage, null);
        Init();

        return _view;
    }

    public void Init()
    {
        if (_view is null) return;

        AppLayout.AppLayoutApply(_view.FindViewById<LinearLayout>(Resource.Id.linearLayoutSettingsPageMain)!);

        SetValues();
        InitEvents();
    }

    private void InitEvents()
    {
        if (_view is null) return;

        for (var i = 0; i < OrderButtons.Length; i++)
        {
            var index = i;
            if (_view.FindViewById<ImageButton>(OrderButtons[i].Up) is { } up)
                up.Click += (_, _) => MovePage(index, -1);
            if (_view.FindViewById<ImageButton>(OrderButtons[i].Down) is { } down)
                down.Click += (_, _) => MovePage(index, 1);
            if (_view.FindViewById<ImageButton>(OrderButtons[i].Visible) is { } visible)
                visible.Click += (_, _) => ToggleVisibility(index);
            if (_view.FindViewById<ImageButton>(OrderButtons[i].Edit) is { } edit)
                edit.Click += (_, _) => ShowEditDialog(index);
            if (_view.FindViewById<TextView>(PageTitles[i].Title) is { } title)
                title.Click += (_, _) => ShowEditDialog(index);
        }
    }

    private static readonly (int Title, int Icon)[] PageTitles =
    [
        (Resource.Id.textViewSettingsPageTitlePage1, Resource.Id.imageViewSettingsPageIconPage1),
        (Resource.Id.textViewSettingsPageTitlePage2, Resource.Id.imageViewSettingsPageIconPage2),
        (Resource.Id.textViewSettingsPageTitlePage3, Resource.Id.imageViewSettingsPageIconPage3),
        (Resource.Id.textViewSettingsPageTitlePage4, Resource.Id.imageViewSettingsPageIconPage4),
        (Resource.Id.textViewSettingsPageTitlePage5, Resource.Id.imageViewSettingsPageIconPage5),
        (Resource.Id.textViewSettingsPageTitlePage6, Resource.Id.imageViewSettingsPageIconPage6)
    ];

private void ShowEditDialog(int pageIndex)
{
    if (pageIndex < 0 || pageIndex >= _pages.PageList.Count) return;

    var dialog = new Android.App.Dialog(_context);
    dialog.SetContentView(Resource.Layout.SettingsPageEditDialog);
    AppLayout.SetPopUpLayout(dialog, AppLayout.AppSize?.Orientation == Android.Content.Res.Orientation.Landscape
        ? AppDimension.PopUpDialogSize.SmallSquare : AppDimension.PopUpDialogSize.Small);
    dialog.Show();

    if (dialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutSettingsPageEditMain) is { } main)
        AppLayout.AppLayoutApply(main);
    dialog.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSettingsPageEditHeader)
        ?.SetBackgroundColor(AppLayout.AppStyle!.ColorAccentAlternativ);
    if (dialog.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsPageEditClose) is { } closeButton)
        closeButton.Click += (_, _) => dialog.Dismiss();

    var header = dialog.FindViewById<TextView>(Resource.Id.textViewSettingsPageEditHeader);
    var titleEdit = dialog.FindViewById<TextInputEditText>(Resource.Id.inputEditSettingsPageEditTitle);
    var iconRow = dialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutSettingsPageEditIcon);
    var iconImage = dialog.FindViewById<ImageView>(Resource.Id.imageViewSettingsPageEditIcon);
    var iconText = dialog.FindViewById<TextView>(Resource.Id.textViewSettingsPageEditIcon);
    var styleRow = dialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutSettingsPageEditStyle);
    var styleImage = dialog.FindViewById<ImageView>(Resource.Id.imageViewSettingsPageEditStyle);
    var styleText = dialog.FindViewById<TextView>(Resource.Id.textViewSettingsPageEditStyle);

    void Refresh()
    {
        var page = _pages.PageList[pageIndex];
        if (header is not null)
            header.Text = $"{_context.Resources?.GetString(Resource.String.SettingsPage)}: {page.Name}";
        if (iconImage is not null)
        {
            iconImage.SetImageDrawable(page.Icon);
            iconImage.SetColorFilter(AppLayout.AppStyle!.ColorText);
        }
        if (iconText is not null)
            iconText.Text = GetPageIconTitle(Enumerable.Range(1, PageIconCount).FirstOrDefault(i => GetPageIconResourceID(i) == page.IconId, page.IconId));
        styleImage?.SetImageDrawable(GetPageStyleDrawable(page.Style));
        if (styleText is not null)
            styleText.Text = GetPageStyleTitle(page.Style);
    }

    void SaveTitle()
    {
        if (titleEdit is null) return;
        var page = _pages.PageList[pageIndex];
        var text = titleEdit.Text ?? "";
        if (text.Length > 0 && text != page.Name)
        {
            _pages.SetPageName(page.Id, text);
            isDirty = true;
            SetValues();
            Refresh();
        }
    }

    if (titleEdit is not null)
    {
        titleEdit.Text = _pages.PageList[pageIndex].Name;
        titleEdit.EditorAction += (_, e) =>
        {
            SaveTitle();
            KeyboardHide(titleEdit);
            e.Handled = true;
        };
    }

    if (iconRow is not null)
        iconRow.Click += async (_, _) =>
        {
            var title = _context.Resources?.GetString(Resource.String.PageIcon) ?? "";
            var cancel = _context.Resources?.GetString(Resource.String.Cancel) ?? "";
            var result = await new Dialogs(_context).SelectionBoxExtended(title, cancel, GetIconListAdapter()!);
            if (result < 0) return;
            isDirty = true;
            _pages.SetPageIcon(_pages.PageList[pageIndex].Id, result + 1);
            SetValues();
            Refresh();
        };

    if (styleRow is not null)
        styleRow.Click += async (_, _) =>
        {
            var title = _context.Resources?.GetString(Resource.String.PageStyle) ?? "";
            var cancel = _context.Resources?.GetString(Resource.String.Cancel) ?? "";
            var result = await new Dialogs(_context).SelectionBoxExtended(title, cancel, GetStyleListAdapter()!);
            if (result < 0) return;
            isDirty = true;
            _pages.SetPageStyle(_pages.PageList[pageIndex].Id, result + 1);
            SetValues();
            Refresh();
        };

    if (dialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutSettingsPageEditModules) is { } moduleList)
        BuildModuleList(moduleList, dialog, pageIndex, SaveTitle);

    dialog.DismissEvent += (_, _) => SaveTitle();
    Refresh();
}

private void BuildModuleList(LinearLayout container, Android.App.Dialog dialog, int pageIndex, Action saveTitle)
{
    container.RemoveAllViews();
    var modules = ModuleProvider?.Invoke(_pages.PageList[pageIndex].Position) ?? [];
    var density = _context.Resources?.DisplayMetrics?.Density ?? 1f;
    var color = AppLayout.AppStyle!.ColorText;

    if (modules.Count == 0)
    {
        container.AddView(new TextView(_context)
        {
            Text = "–",
            Alpha = 0.7f
        });
        return;
    }

    for (var i = 0; i < modules.Count; i++)
    {
        var module = modules[i];
        var (name, iconRes) = _context is MainActivity activity ? activity.GetModuleDisplay(module.Type) : (module.Type, 0);

        var row = new LinearLayout(_context)
        {
            Orientation = Android.Widget.Orientation.Horizontal,
            Tag = "nostyle"
        };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetMinimumHeight((int)(44 * density));

        var icon = new ImageView(_context) { Tag = "nostyle" };
        icon.SetPadding((int)(5 * density), (int)(5 * density), (int)(5 * density), (int)(5 * density));
        if (iconRes != 0) icon.SetImageResource(iconRes);
        icon.SetColorFilter(color);
        row.AddView(icon, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));

        var text = new TextView(_context) { Text = $"{i + 1}. {name}", Tag = "nostyle" };
        text.SetTextColor(color);
        text.SetPadding((int)(10 * density), 0, 0, 0);
        text.SetMaxLines(1);
        row.AddView(text, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        var edit = new ImageButton(_context) { Tag = "nostyle" };
        edit.SetImageResource(Resource.Drawable.FABSettings);
        edit.SetColorFilter(color);
        edit.SetBackgroundColor(Android.Graphics.Color.Transparent);
        edit.SetPadding((int)(5 * density), (int)(5 * density), (int)(5 * density), (int)(5 * density));
        edit.Click += (_, _) =>
        {
            saveTitle();
            dialog.Dismiss();
            ShowSingleModuleSettings?.Invoke(this, module);
        };
        row.AddView(edit, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));

        container.AddView(row, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
    }
}

    private static readonly (int Up, int Down, int Visible, int Edit)[] OrderButtons =
    [
        (Resource.Id.imageButtonSettingsPageUpPage1, Resource.Id.imageButtonSettingsPageDownPage1, Resource.Id.imageButtonSettingsPageVisiblePage1, Resource.Id.imageButtonSettingsPageEditPage1),
        (Resource.Id.imageButtonSettingsPageUpPage2, Resource.Id.imageButtonSettingsPageDownPage2, Resource.Id.imageButtonSettingsPageVisiblePage2, Resource.Id.imageButtonSettingsPageEditPage2),
        (Resource.Id.imageButtonSettingsPageUpPage3, Resource.Id.imageButtonSettingsPageDownPage3, Resource.Id.imageButtonSettingsPageVisiblePage3, Resource.Id.imageButtonSettingsPageEditPage3),
        (Resource.Id.imageButtonSettingsPageUpPage4, Resource.Id.imageButtonSettingsPageDownPage4, Resource.Id.imageButtonSettingsPageVisiblePage4, Resource.Id.imageButtonSettingsPageEditPage4),
        (Resource.Id.imageButtonSettingsPageUpPage5, Resource.Id.imageButtonSettingsPageDownPage5, Resource.Id.imageButtonSettingsPageVisiblePage5, Resource.Id.imageButtonSettingsPageEditPage5),
        (Resource.Id.imageButtonSettingsPageUpPage6, Resource.Id.imageButtonSettingsPageDownPage6, Resource.Id.imageButtonSettingsPageVisiblePage6, Resource.Id.imageButtonSettingsPageEditPage6)
    ];

    private void SetValues()
    {
        if (_view is null || _pages.PageList.Count < 6) return;

        for (var index = 0; index < PageTitles.Length; index++)
        {
            var page = _pages.PageList[index];

            if (_view.FindViewById<TextView>(PageTitles[index].Title) is { } textView)
                textView.Text = page.Name;

            var buttons = OrderButtons[index];
            if (_view.FindViewById<ImageButton>(buttons.Visible) is { } visibleButton)
                visibleButton.SetImageResource(page.Visible ? Resource.Drawable.devicevisible : Resource.Drawable.devicevisibleoff);
            if (_view.FindViewById<ImageButton>(buttons.Up) is { } upButton)
                upButton.Visibility = index == 0 ? ViewStates.Invisible : ViewStates.Visible;
            if (_view.FindViewById<ImageButton>(buttons.Down) is { } downButton)
                downButton.Visibility = index == PageTitles.Length - 1 ? ViewStates.Invisible : ViewStates.Visible;

            if (_view.FindViewById<ImageView>(PageTitles[index].Icon) is { } imageView)
                imageView.SetImageDrawable(page.Icon);

            if (_view.FindViewById<TextView>(PageSummaries[index]) is { } summary)
            {
                summary.Text = GetPageSummary(page);
                summary.SetTextColor(AppLayout.AppStyle!.ColorSubText);
                summary.Click -= SummaryClicked;
                summary.Click += SummaryClicked;
            }
        }
    }

    private static readonly int[] PageSummaries =
    [
        Resource.Id.textViewSettingsPageSummaryPage1,
        Resource.Id.textViewSettingsPageSummaryPage2,
        Resource.Id.textViewSettingsPageSummaryPage3,
        Resource.Id.textViewSettingsPageSummaryPage4,
        Resource.Id.textViewSettingsPageSummaryPage5,
        Resource.Id.textViewSettingsPageSummaryPage6
    ];

    private void SummaryClicked(object? sender, EventArgs e)
    {
        if (sender is View view && Array.IndexOf(PageSummaries, view.Id) is var index and >= 0)
            ShowEditDialog(index);
    }

    private string GetPageSummary(Page page)
    {
        var res = _context.Resources;
        var modules = ModuleProvider?.Invoke(page.Position) ?? [];
        var names = modules.Select(m => _context is MainActivity activity ? activity.GetModuleDisplay(m.Type).Item1 : m.Type);
        var widgetLabel = res?.GetString(modules.Count == 1 ? Resource.String.Module : Resource.String.Modules) ?? "";
        var parts = new List<string>();
        if (!page.Visible)
            parts.Add(res?.GetString(Resource.String.SettingsPageSummaryHidden) ?? "");
        parts.Add(modules.Count > 0 ? $"{widgetLabel}: {string.Join(", ", names)}" : $"{widgetLabel}: –");
        parts.Add($"{res?.GetString(Resource.String.PageStyle)}: {GetPageStyleTitle(page.Style)}");
        return string.Join(" · ", parts);
    }

    public override void OnResume()
    {
        base.OnResume();
        SetValues();
    }

    private void ToggleVisibility(int pageIndex)
    {
        if (pageIndex < 0 || pageIndex >= _pages.PageList.Count) return;

        var page = _pages.PageList[pageIndex];
        _pages.SetPageVisibility(page.Id, !page.Visible);
        isDirty = true;
        SetValues();
    }

    private void MovePage(int pageIndex, int direction)
    {
        var target = pageIndex + direction;
        if (pageIndex < 0 || target < 0 || target >= _pages.PageList.Count) return;

        var ordered = _pages.PageList.ToList();
        (ordered[pageIndex], ordered[target]) = (ordered[target], ordered[pageIndex]);
        for (var i = 0; i < ordered.Count; i++)
            ordered[i].Position = i;

        _pages.SavePageSettings();
        _pages = new Pages();

        if (_view?.FindViewById<LinearLayout>(Resource.Id.linearLayoutMainSettingsPage) is { } main)
            TransitionManager.BeginDelayedTransition(main, new AutoTransition());
        SetValues();
        isDirty = true;
    }

    private const int PageIconCount = 52;

    private SimpleAdapter? GetIconListAdapter()
    {
        const int iconCount = PageIconCount;
        var elementsName = new string[iconCount];
        var elementsImages = new int[iconCount];

        for (int i = 1; i <= iconCount; i++)
        {
            elementsName[i - 1] = GetPageIconTitle(i);
            elementsImages[i - 1] = GetPageIconResourceID(i);
        }

        List<IDictionary<string, object>> list = [];

        for (int i = 0; i < elementsName.Length; i++)
        {
            var item = new JavaDictionary<string, object>
            {
                { "name", elementsName[i] },
                { "image", elementsImages[i].ToString() }
            };
            list.Add(item);
        }

        string[] from = ["name", "image"];
        int[] to = [Resource.Id.textViewSimpleSelectionBoxListExtendedItem, Resource.Id.imageViewSimpleSelectionBoxListExtendedItem];

        return new SimpleAdapter(_context, list, Resource.Layout.SimpleSelectionBoxListExtendedItem, from, to);
    }

    private SimpleAdapter? GetStyleListAdapter()
    {
        var styleCount = AppLayout.AppSize!.IsTablet ? 17 : 7;
        var elementsName = new string[styleCount];
        var elementsImages = new int[styleCount];

        for (int i = 1; i <= styleCount; i++)
        {
            elementsName[i - 1] = GetPageStyleTitle(i);
            elementsImages[i - 1] = GetPageStyleResourceID(i);
        }

        List<IDictionary<string, object>> list = [];

        for (int i = 0; i < elementsName.Length; i++)
        {
            var item = new JavaDictionary<string, object>
            {
                { "name", elementsName[i] },
                { "image", elementsImages[i].ToString() }
            };
            list.Add(item);
        }

        string[] from = ["name", "image"];
        int[] to = [Resource.Id.textViewSimpleSelectionBoxListExtendedItem, Resource.Id.imageViewSimpleSelectionBoxListExtendedItem];

        return new SimpleAdapter(_context, list, Resource.Layout.SimpleSelectionBoxListExtendedItem, from, to);
    }

    public int GetPageIconResourceID(int pageIconNumber) => pageIconNumber switch
    {
        1 => Resource.Drawable.FABHome,
        2 => Resource.Drawable.AppNews,
        3 => Resource.Drawable.FABMedia,
        4 => Resource.Drawable.FABNavigation,
        5 => Resource.Drawable.FABApps,
        6 => Resource.Drawable.FABSmartHome,
        7 => Resource.Drawable.FABClock,
        8 => Resource.Drawable.FABCalendar,
        9 => Resource.Drawable.FABAlarm,
        10 => Resource.Drawable.FABEmail,
        11 => Resource.Drawable.FABMessage,
        12 => Resource.Drawable.FABNotes,
        13 => Resource.Drawable.FABPhone,
        14 => Resource.Drawable.FABSocialNotes,
        15 => Resource.Drawable.FABWeather,
        16 => Resource.Drawable.FABRadio,
        17 => Resource.Drawable.FABTV,
        18 => Resource.Drawable.FABImage,
        19 => Resource.Drawable.FABMap,
        20 => Resource.Drawable.FABRoute,
        21 => Resource.Drawable.FABCompass,
        22 => Resource.Drawable.FABCar,
        23 => Resource.Drawable.FABBike,
        24 => Resource.Drawable.FABWalk,
        25 => Resource.Drawable.FABBus,
        26 => Resource.Drawable.FABTools,
        27 => Resource.Drawable.FABWeb,
        28 => Resource.Drawable.FABSearch,
        29 => Resource.Drawable.FABFlashlight,
        30 => Resource.Drawable.FABCamera,
        31 => Resource.Drawable.FABSettings,
        32 => Resource.Drawable.FABFavorites,
        33 => Resource.Drawable.FABInfo,
        34 => Resource.Drawable.FABTransit,
        35 => Resource.Drawable.FABLight,
        36 => Resource.Drawable.FABClimate,
        37 => Resource.Drawable.FABSpotify,
        38 => Resource.Drawable.FABWhatsApp,
        39 => Resource.Drawable.FABWifi,
        40 => Resource.Drawable.FABBluetooth,
        41 => Resource.Drawable.FABBattery100,
        42 => Resource.Drawable.FABPower,
        43 => Resource.Drawable.FABKey,
        44 => Resource.Drawable.FABWallpaper,
        45 => Resource.Drawable.FABShare,
        46 => Resource.Drawable.FABLink,
        47 => Resource.Drawable.FABGroup,
        48 => Resource.Drawable.FABGauge,
        49 => Resource.Drawable.FABBrightness,
        50 => Resource.Drawable.FABStatus,
        51 => Resource.Drawable.FABAlert,
        52 => Resource.Drawable.FABWindow,
        _ => Resource.Drawable.FABHome
    };

    public string GetPageIconTitle(int pageIconNumber) => pageIconNumber switch
    {
        1 => _context.Resources?.GetString(Resource.String.Home) ?? "",
        2 => _context.Resources?.GetString(Resource.String.News) ?? "",
        3 => _context.Resources?.GetString(Resource.String.Media) ?? "",
        4 => _context.Resources?.GetString(Resource.String.Navigation) ?? "",
        5 => _context.Resources?.GetString(Resource.String.Apps) ?? "",
        6 => _context.Resources?.GetString(Resource.String.Devices) ?? "",
        7 => _context.Resources?.GetString(Resource.String.Clock) ?? "",
        8 => _context.Resources?.GetString(Resource.String.Calendar) ?? "",
        9 => _context.Resources?.GetString(Resource.String.Alarm) ?? "",
        10 => _context.Resources?.GetString(Resource.String.Email) ?? "",
        11 => _context.Resources?.GetString(Resource.String.Message) ?? "",
        12 => _context.Resources?.GetString(Resource.String.Notes) ?? "",
        13 => _context.Resources?.GetString(Resource.String.Phone) ?? "",
        14 => _context.Resources?.GetString(Resource.String.SocialMedia) ?? "",
        15 => _context.Resources?.GetString(Resource.String.Weather) ?? "",
        16 => _context.Resources?.GetString(Resource.String.Radio) ?? "",
        17 => _context.Resources?.GetString(Resource.String.TV) ?? "",
        18 => _context.Resources?.GetString(Resource.String.Images) ?? "",
        19 => _context.Resources?.GetString(Resource.String.Map) ?? "",
        20 => _context.Resources?.GetString(Resource.String.Route) ?? "",
        21 => _context.Resources?.GetString(Resource.String.Compass) ?? "",
        22 => _context.Resources?.GetString(Resource.String.Car) ?? "",
        23 => _context.Resources?.GetString(Resource.String.Bike) ?? "",
        24 => _context.Resources?.GetString(Resource.String.Walking) ?? "",
        25 => _context.Resources?.GetString(Resource.String.Bus) ?? "",
        26 => _context.Resources?.GetString(Resource.String.Tools) ?? "",
        27 => _context.Resources?.GetString(Resource.String.Web) ?? "",
        28 => _context.Resources?.GetString(Resource.String.Search) ?? "",
        29 => _context.Resources?.GetString(Resource.String.Flashlight) ?? "",
        30 => _context.Resources?.GetString(Resource.String.Camera) ?? "",
        31 => _context.Resources?.GetString(Resource.String.Settings) ?? "",
        32 => _context.Resources?.GetString(Resource.String.PageIconFavorites) ?? "",
        33 => _context.Resources?.GetString(Resource.String.PageIconInfo) ?? "",
        34 => _context.Resources?.GetString(Resource.String.PageIconTransit) ?? "",
        35 => _context.Resources?.GetString(Resource.String.Lights) ?? "",
        36 => _context.Resources?.GetString(Resource.String.Climate) ?? "",
        37 => _context.Resources?.GetString(Resource.String.Spotify) ?? "",
        38 => _context.Resources?.GetString(Resource.String.WhatsApp) ?? "",
        39 => _context.Resources?.GetString(Resource.String.Wifi) ?? "",
        40 => _context.Resources?.GetString(Resource.String.PageIconBluetooth) ?? "",
        41 => _context.Resources?.GetString(Resource.String.Battery) ?? "",
        42 => _context.Resources?.GetString(Resource.String.PageIconPower) ?? "",
        43 => _context.Resources?.GetString(Resource.String.PageIconKey) ?? "",
        44 => _context.Resources?.GetString(Resource.String.PageIconWallpaper) ?? "",
        45 => _context.Resources?.GetString(Resource.String.PageIconShare) ?? "",
        46 => _context.Resources?.GetString(Resource.String.PageIconLink) ?? "",
        47 => _context.Resources?.GetString(Resource.String.PageIconGroup) ?? "",
        48 => _context.Resources?.GetString(Resource.String.PageIconGauge) ?? "",
        49 => _context.Resources?.GetString(Resource.String.Brightness) ?? "",
        50 => _context.Resources?.GetString(Resource.String.Status) ?? "",
        51 => _context.Resources?.GetString(Resource.String.Notifications) ?? "",
        52 => _context.Resources?.GetString(Resource.String.PageIconWindow) ?? "",
        _ => ""
    };

    public Drawable? GetPageStyleDrawable(int pageStyleNumber)
    {
        var styleIcon = _context.GetDrawable(GetPageStyleResourceID(pageStyleNumber));
        if (styleIcon is null) return null;

        styleIcon.SetTint(AppLayout.AppStyle!.ColorText);

        if (AppLayout.AppSize!.Orientation == Android.Content.Res.Orientation.Landscape)
        {
            var rotateDrawable = new RotateDrawable
            {
                Drawable = styleIcon,
                FromDegrees = 0,
                ToDegrees = 270
            };
            return rotateDrawable.Drawable;
        }

        return styleIcon;
    }

    public int GetPageStyleResourceID(int pageStyleNumber)
    {
        bool isLandscape = AppLayout.GetCurrentAppOrientation() == Android.Content.Res.Orientation.Landscape;

        return (pageStyleNumber, isLandscape) switch
        {
            (1, false) => Resource.Drawable.pagestyle01port,
            (1, true) => Resource.Drawable.pagestyle01land,
            (2, false) => Resource.Drawable.pagestyle02port,
            (2, true) => Resource.Drawable.pagestyle02land,
            (3, false) => Resource.Drawable.pagestyle03port,
            (3, true) => Resource.Drawable.pagestyle03land,
            (4, false) => Resource.Drawable.pagestyle04port,
            (4, true) => Resource.Drawable.pagestyle04land,
            (5, false) => Resource.Drawable.pagestyle05port,
            (5, true) => Resource.Drawable.pagestyle05land,
            (6, false) => Resource.Drawable.pagestyle06port,
            (6, true) => Resource.Drawable.pagestyle06land,
            (7, false) => Resource.Drawable.pagestyle07port,
            (7, true) => Resource.Drawable.pagestyle07land,
            (8, false) => Resource.Drawable.pagestyle08port,
            (8, true) => Resource.Drawable.pagestyle08land,
            (9, false) => Resource.Drawable.pagestyle09port,
            (9, true) => Resource.Drawable.pagestyle09land,
            (10, false) => Resource.Drawable.pagestyle10port,
            (10, true) => Resource.Drawable.pagestyle10land,
            (11, false) => Resource.Drawable.pagestyle11port,
            (11, true) => Resource.Drawable.pagestyle11land,
            (12, false) => Resource.Drawable.pagestyle12port,
            (12, true) => Resource.Drawable.pagestyle12land,
            (13, false) => Resource.Drawable.pagestyle13port,
            (13, true) => Resource.Drawable.pagestyle13land,
            (14, false) => Resource.Drawable.pagestyle14port,
            (14, true) => Resource.Drawable.pagestyle14land,
            (15, false) => Resource.Drawable.pagestyle15port,
            (15, true) => Resource.Drawable.pagestyle15land,
            (16, false) => Resource.Drawable.pagestyle16port,
            (16, true) => Resource.Drawable.pagestyle16land,
            (17, false) => Resource.Drawable.pagestyle17port,
            (17, true) => Resource.Drawable.pagestyle17land,
            (_, false) => Resource.Drawable.pagestyle01port,
            (_, true) => Resource.Drawable.pagestyle01land,
        };
    }

    public string GetPageStyleTitle(int pageStyleNumber)
    {
        var moduleText = _context.Resources?.GetString(Resource.String.Module) ?? "";
        var modulesText = _context.Resources?.GetString(Resource.String.Modules) ?? "";

        return pageStyleNumber switch
        {
            1 => $"1 {moduleText}",
            2 => $"2 {modulesText}",
            >= 3 and <= 7 => $"3 {modulesText}",
            >= 8 and <= 12 => $"4 {modulesText}",
            >= 13 and <= 17 => $"5 {modulesText}",
            _ => $"1 {moduleText}"
        };
    }

    private void KeyboardHide(View sender)
    {
        new Handler(Looper.MainLooper!).PostDelayed(() =>
        {
            if (Android.App.Application.Context?.GetSystemService(Context.InputMethodService) is InputMethodManager inputMethodManager)
            {
                inputMethodManager.HideSoftInputFromWindow(sender.WindowToken, HideSoftInputFlags.None);
            }
        }, 5);
    }
}
