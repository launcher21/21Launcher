using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using AndroidX.CardView.Widget;
using Launcher21.Layout;
using static Launcher21.AppDimension;

namespace Launcher21;

/// <summary>
/// Design editor with a fixed live preview (three sample tiles) and switchable light/dark mode.
/// Changes are written live to the storage and restored when the dialog is cancelled.
/// </summary>
public sealed class ThemeEditorDialog
{
    public event EventHandler<bool>? Closed;

    private const string TagNoStyle = "nostyle";
    private const string TagNoAutoStyle = "noautostyle";
    private const int PreviewHeightDp = 240;

    private readonly Context _context;
    private readonly Android.App.Dialog _dialog;
    private readonly Dictionary<string, object> _snapshot = [];
    private readonly string _snapshotMode;

    private AppLayout.AppModeValue _mode;
    private bool _loading;
    private bool _committed;

    private FrameLayout _preview = null!;
    private readonly List<TextView> _styledTexts = [];
    private int _previewWidth;
    private int _boxWidth;
    private int _previewHeightDp = PreviewHeightDp;
    private Button _buttonLight = null!;
    private Button _buttonDark = null!;
    private SeekBar _seekOuter = null!;
    private SeekBar _seekEase = null!;
    private SeekBar _seekRounding = null!;
    private SeekBar _seekTileMargin = null!;
    private TextView _textOuter = null!;
    private TextView _textEase = null!;
    private TextView _textRounding = null!;
    private TextView _textTileMargin = null!;
    private SeekBar _seekTileOpacity = null!;
    private TextView _textTileOpacity = null!;
    private SeekBar _seekPhotoAlpha = null!;
    private TextView _textPhotoAlpha = null!;
    private Bitmap? _photoBitmap;
    private string? _photoBitmapPath;
    private static ThemeEditorDialog? _active;
    private const int RequestPickPhoto = 9100;
    private RadioButton _radioEffectNone = null!;
    private RadioButton _radioEffectShadow = null!;
    private RadioButton _radioEffect3D = null!;
    private RadioButton _radioEffectBorder = null!;
    private CheckBox _checkModuleFrame = null!;
    private CheckBox _checkBarsHide = null!;
    private CheckBox _checkBarsOverlay = null!;
    private CheckBox _checkMenuButton = null!;

    public bool SystemBarsChanged { get; private set; }

    private static SimpleStorage Storage => AppLayout.storageUserSettings!;

    public ThemeEditorDialog(Context context, AppLayout.AppModeValue startMode)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        _mode = startMode;
        _snapshotMode = Storage.Get("LayoutMode", "light");
        TakeSnapshot();

        var dialogSize = AppLayout.AppSize?.Orientation == Android.Content.Res.Orientation.Landscape
            ? PopUpDialogSize.MediumSquare
            : (AppLayout.AppSize?.IsTablet == true ? PopUpDialogSize.Medium : PopUpDialogSize.Large);
        _dialog = new Android.App.Dialog(_context);
        _previewWidth = AppLayout.AppSize!.PopUpWindowGetSize(dialogSize).Width;
        bool portrait = AppLayout.AppSize?.Orientation != Android.Content.Res.Orientation.Landscape;
        _boxWidth = _previewWidth;
        _previewHeightDp = AppLayout.AppSize?.IsTablet == true ? PreviewHeightDp : (int)(PreviewHeightDp * 0.8);
        var container = new LinearLayout(_context) { Orientation = Android.Widget.Orientation.Vertical };
        container.AddView(BuildHeader(), new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        container.AddView(BuildContent(), new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
        _dialog.SetContentView(container);
        _dialog.Show();
        AppLayout.SetPopUpLayout(_dialog, dialogSize);
        _active = this;
        _dialog.DismissEvent += (_, _) =>
        {
            if (!_committed)
                RestoreSnapshot();
            if (ReferenceEquals(_active, this))
                _active = null;
            BackgroundPhoto.CleanupOrphans(_context, Storage);
            Closed?.Invoke(this, _committed);
        };

        LoadControls();
        RefreshPreview();
    }

    private string S(int id) => _context.Resources?.GetString(id) ?? string.Empty;

    private string Key(string baseName) => baseName + (_mode == AppLayout.AppModeValue.light ? "Light" : "Dark");

    private static string KeyFor(string baseName, bool light) => baseName + (light ? "Light" : "Dark");

    // ---------- Snapshot ----------

    private static IEnumerable<(string Base, object Default)> SettingDefinitions(bool light)
    {
        yield return ("LayoutStyle", light ? AppLayout.DefaultStyleIDLight : AppLayout.DefaultStyleIDDark);
        yield return ("LayoutBackgroundStyle", "radialtopleftdark");
        yield return ("LayoutAccentColor", "cyan");
        yield return ("LayoutFont", string.Empty);
        yield return ("LayoutFontColor", light ? "black80" : "white100");
        yield return ("LayoutOuterMargin", 0);
        yield return ("LayoutModuleMargin", 25);
        yield return ("LayoutRounding", 5);
        yield return ("LayoutCardMargin", 5);
        yield return ("LayoutCardOpacity", AppStyle.DefaultCardOpacity);
        yield return ("LayoutCardShade3D", true);
        yield return ("LayoutCardElevation", false);
        yield return ("LayoutCardBorder", false);
        yield return ("LayoutModuleShadow", false);
        yield return ("LayoutSystembarsHide", true);
        yield return ("LayoutSystembarsOverlay", false);
        yield return ("LayoutMenuButtonShow", true);
        yield return (BackgroundPhoto.KeyPath, BackgroundPhoto.DefaultPath(light));
        yield return (BackgroundPhoto.KeyAlpha, BackgroundPhoto.DefaultAlphaStep(light));
    }

    private void TakeSnapshot()
    {
        foreach (var light in new[] { true, false })
        {
            foreach (var (baseName, def) in SettingDefinitions(light))
            {
                var key = KeyFor(baseName, light);
                _snapshot[key] = def switch
                {
                    int i => Storage.Get(key, i),
                    bool b => Storage.Get(key, b),
                    _ => Storage.Get(key, (string)def)
                };
            }
        }
    }

    private void RestoreSnapshot()
    {
        try
        {
            foreach (var (key, value) in _snapshot)
            {
                switch (value)
                {
                    case int i: Storage.Put(key, i); break;
                    case bool b: Storage.Put(key, b); break;
                    case string s: Storage.Put(key, s); break;
                }
            }
            Storage.Put("LayoutMode", _snapshotMode);
            AppLayout.ClearStyleCache();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    // ---------- UI ----------

    private View BuildHeader()
    {
        var inflater = (LayoutInflater)_context.GetSystemService(Context.LayoutInflaterService)!;
        var header = inflater.Inflate(Resource.Layout.SettingsDialogHeader, null)!;
        if (AppLayout.AppStyle is not null)
            header.FindViewById<AndroidX.ConstraintLayout.Widget.ConstraintLayout>(Resource.Id.constraintLayoutSettingsDialogHeader)?.SetBackgroundColor(AppLayout.AppStyle.ColorAccentAlternativ);
        header.FindViewById<TextView>(Resource.Id.textViewSettingsDialogHeader)!.Text = S(Resource.String.ThemeEditor);
        header.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsDialogClose)!.Click += (_, _) => _dialog.Dismiss();
        return header;
    }

    private View BuildContent()
    {
        var root = new LinearLayout(_context) { Orientation = Android.Widget.Orientation.Vertical };
        root.LayoutParameters = new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
        int pad = AppLayout.DpToPixel(10);
        root.SetPadding(pad, pad, pad, pad);

        var modeRow = new LinearLayout(_context) { Orientation = Android.Widget.Orientation.Horizontal };
        _buttonLight = new Button(_context) { Text = S(Resource.String.ModeLight) };
        _buttonDark = new Button(_context) { Text = S(Resource.String.ModeDark) };
        _buttonLight.Click += (_, _) => SwitchMode(AppLayout.AppModeValue.light);
        _buttonDark.Click += (_, _) => SwitchMode(AppLayout.AppModeValue.dark);
        StyleButton(_buttonLight, 2, 40, 14);
        StyleButton(_buttonDark, 2, 40, 14);
        var modeLp1 = new LinearLayout.LayoutParams(0, AppLayout.DpToPixel(40), 1f);
        var modeLp2 = new LinearLayout.LayoutParams(0, AppLayout.DpToPixel(40), 1f);
        modeLp1.SetMargins(AppLayout.DpToPixel(4), AppLayout.DpToPixel(8), AppLayout.DpToPixel(4), AppLayout.DpToPixel(4));
        modeLp2.SetMargins(AppLayout.DpToPixel(4), AppLayout.DpToPixel(8), AppLayout.DpToPixel(4), AppLayout.DpToPixel(4));
        modeRow.AddView(_buttonLight, modeLp1);
        modeRow.AddView(_buttonDark, modeLp2);
        root.AddView(modeRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        _preview = new FrameLayout(_context) { Tag = TagNoAutoStyle };
        var previewFrame = new FrameLayout(_context) { Tag = TagNoAutoStyle };
        int frameStroke = AppLayout.DpToPixel(6);
        previewFrame.SetPadding(frameStroke, frameStroke, frameStroke, frameStroke);
        var frameBackground = new Android.Graphics.Drawables.GradientDrawable();
        frameBackground.SetColor(Color.Transparent);
        frameBackground.SetStroke(frameStroke, Color.Argb(255, 40, 40, 40));
        frameBackground.SetCornerRadius(AppLayout.DpToPixel(20));
        previewFrame.Background = frameBackground;
        previewFrame.Foreground = frameBackground;
        previewFrame.ClipToOutline = true;
        previewFrame.AddView(_preview, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

                var cameraDot = new View(_context) { Tag = TagNoAutoStyle };
                var dotBackground = new Android.Graphics.Drawables.GradientDrawable();
                dotBackground.SetShape(Android.Graphics.Drawables.ShapeType.Oval);
                dotBackground.SetColor(Color.Argb(255, 40, 40, 40));
                cameraDot.Background = dotBackground;
                var dotLp = new FrameLayout.LayoutParams(AppLayout.DpToPixel(8), AppLayout.DpToPixel(8), GravityFlags.Top | GravityFlags.CenterHorizontal);
                dotLp.TopMargin = AppLayout.DpToPixel(6);
                previewFrame.AddView(cameraDot, dotLp);

                var previewChip = new TextView(_context) { Text = S(Resource.String.ThemePreviewLabel), Tag = TagNoStyle };
                previewChip.SetTextColor(Color.White);
                previewChip.SetTextSize(Android.Util.ComplexUnitType.Sp, 11);
                previewChip.SetPadding(AppLayout.DpToPixel(8), AppLayout.DpToPixel(2), AppLayout.DpToPixel(8), AppLayout.DpToPixel(2));
                var chipBackground = new Android.Graphics.Drawables.GradientDrawable();
                chipBackground.SetColor(Color.Argb(160, 0, 0, 0));
                chipBackground.SetCornerRadius(AppLayout.DpToPixel(10));
                previewChip.Background = chipBackground;
                var chipLp = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Bottom | GravityFlags.End);
                chipLp.SetMargins(0, 0, AppLayout.DpToPixel(10), AppLayout.DpToPixel(10));
                previewFrame.AddView(previewChip, chipLp);
        var previewLp = new LinearLayout.LayoutParams(_boxWidth < _previewWidth ? Math.Max(1, _boxWidth - AppLayout.DpToPixel(24)) + 2 * frameStroke : ViewGroup.LayoutParams.MatchParent, AppLayout.DpToPixel(_previewHeightDp) + 2 * frameStroke);
        previewLp.Gravity = GravityFlags.CenterHorizontal;
        previewLp.SetMargins(AppLayout.DpToPixel(12), AppLayout.DpToPixel(12), AppLayout.DpToPixel(12), AppLayout.DpToPixel(12));
        var previewSurround = new LinearLayout(_context) { Orientation = Android.Widget.Orientation.Vertical, Tag = TagNoAutoStyle };
        var surroundBackground = new Android.Graphics.Drawables.GradientDrawable();
        surroundBackground.SetColor(Color.Argb(255, 90, 90, 90));
        surroundBackground.SetCornerRadius(AppLayout.DpToPixel(12));
        previewSurround.Background = surroundBackground;
        previewSurround.AddView(previewFrame, previewLp);
        var surroundLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        surroundLp.SetMargins(0, AppLayout.DpToPixel(10), 0, AppLayout.DpToPixel(10));
        root.AddView(previewSurround, surroundLp);

        AddButtonRow(root,
            (S(Resource.String.Background), Resource.Drawable.FABWindow, SelectBackgroundColor),
            (S(Resource.String.BackgroundStyle), Resource.Drawable.FABGradient, SelectBackgroundStyle),
            (S(Resource.String.BackgroundPhoto), Resource.Drawable.FABWallpaper, SelectPhoto));        AddButtonRow(root,
            (S(Resource.String.AccentColor), Resource.Drawable.FABColor, SelectAccentColor),
            (S(Resource.String.Font), Resource.Drawable.FABFont, SelectFont),
            (S(Resource.String.FontColor), Resource.Drawable.FABFontColor, SelectFontColor));

        var scroll = new ScrollView(_context);
        var list = new LinearLayout(_context) { Orientation = Android.Widget.Orientation.Vertical };
        scroll.AddView(list, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        root.AddView(scroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));

        (_seekOuter, _textOuter) = AddSeekRow(list, S(Resource.String.OuterMargin), 3, v => Storage.Put(Key("LayoutOuterMargin"), v), v => v);
        (_seekEase, _textEase) = AddSeekRow(list, S(Resource.String.Ease), 10, v => Storage.Put(Key("LayoutModuleMargin"), v * 5), v => v);
        (_seekRounding, _textRounding) = AddSeekRow(list, S(Resource.String.Rounding), 10, v => Storage.Put(Key("LayoutRounding"), v), v => v);
        (_seekTileMargin, _textTileMargin) = AddSeekRow(list, S(Resource.String.TileMargin), 10, v => Storage.Put(Key("LayoutCardMargin"), v), v => v);
        (_seekTileOpacity, _textTileOpacity) = AddSeekRow(list, S(Resource.String.TileOpacity), 10, v => { Storage.Put(Key("LayoutCardOpacity"), v); UpdateTileEffectAvailability(); }, v => v);

        (_seekPhotoAlpha, _textPhotoAlpha) = AddSeekRow(list, S(Resource.String.BackgroundPhotoOpacity), 10, v => Storage.Put(Key(BackgroundPhoto.KeyAlpha), v), v => v);
        AddTileEffectRow(list);

        bool landscape = AppLayout.AppSize?.Orientation == Android.Content.Res.Orientation.Landscape;
        LinearLayout checkLeft = list, checkRight = list;
        if (landscape)
        {
            var checkRow = new LinearLayout(_context) { Orientation = Android.Widget.Orientation.Horizontal };
            checkLeft = new LinearLayout(_context) { Orientation = Android.Widget.Orientation.Vertical };
            checkRight = new LinearLayout(_context) { Orientation = Android.Widget.Orientation.Vertical };
            checkRow.AddView(checkLeft, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            checkRow.AddView(checkRight, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            list.AddView(checkRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }

        _checkModuleFrame = AddCheck(list, S(Resource.String.ModuleFrame), (_, e) =>
        {
            if (_loading) return;
            Storage.Put(Key("LayoutModuleShadow"), e.IsChecked);
            RefreshPreview();
        });
        _checkModuleFrame.Visibility = ViewStates.Gone;

        _checkBarsHide = AddCheck(checkRight, S(Resource.String.SystembarsHide), OnBarsHideChanged);
        _checkBarsOverlay = AddCheck(checkRight, S(Resource.String.SystembarsOverlay), OnBarsOverlayChanged);
        _checkMenuButton = AddCheck(checkRight, S(Resource.String.ShowMenuButton), (_, e) =>
        {
            if (_loading) return;
            Storage.Put(Key("LayoutMenuButtonShow"), e.IsChecked);
            RefreshPreview();
        });

        var buttonRow = new LinearLayout(_context) { Orientation = Android.Widget.Orientation.Horizontal };
        var cancel = new Button(_context) { Text = S(Resource.String.Cancel) };
        Button save = new Button(_context) { Text = S(Resource.String.Save) };
        var reset = new Button(_context) { Text = S(Resource.String.Reset) };
        reset.Click += (_, _) =>
        {
            foreach (var (baseName, _) in SettingDefinitions(_mode == AppLayout.AppModeValue.light))
                Storage.Delete(Key(baseName));
            AppLayout.ClearStyleCache();
            LoadControls();
            RefreshPreview();
            SettingsFeedback.DefaultsRestored(reset, EventArgs.Empty);
        };
        cancel.Click += (_, _) => _dialog.Dismiss();
        save.Click += (_, _) =>
        {
            _committed = true;
            SystemBarsChanged = _snapshot.Any(s =>
                (s.Key.StartsWith("LayoutSystembars", StringComparison.Ordinal)) &&
                !Equals(s.Value, Storage.Get(s.Key, false)));
            Storage.Put("LayoutMode", _mode == AppLayout.AppModeValue.light ? "light" : "dark");
            _dialog.Dismiss();
        };
        StyleButton(cancel, 3, 40, 14);
        StyleButton(reset, 3, 40, 14);
        StyleButton(save, 3, 40, 14);
        var btnLp1 = new LinearLayout.LayoutParams(0, AppLayout.DpToPixel(40), 1f);
        var btnLp0 = new LinearLayout.LayoutParams(0, AppLayout.DpToPixel(40), 1f);
        var btnLp2 = new LinearLayout.LayoutParams(0, AppLayout.DpToPixel(40), 1f);
        btnLp0.SetMargins(AppLayout.DpToPixel(4), AppLayout.DpToPixel(8), AppLayout.DpToPixel(4), 0);
        btnLp1.SetMargins(AppLayout.DpToPixel(4), AppLayout.DpToPixel(8), AppLayout.DpToPixel(4), 0);
        btnLp2.SetMargins(AppLayout.DpToPixel(4), AppLayout.DpToPixel(8), AppLayout.DpToPixel(4), 0);
        buttonRow.AddView(cancel, btnLp1);
        buttonRow.AddView(reset, btnLp0);
        buttonRow.AddView(save, btnLp2);
        root.AddView(buttonRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        return root;
    }

    private void AddButtonRow(LinearLayout parent, params (string Text, int Icon, Action OnClick)[] buttons)
    {
        var row = new LinearLayout(_context) { Orientation = Android.Widget.Orientation.Horizontal };
        foreach (var (text, icon, onClick) in buttons)
        {
            var button = new Button(_context) { Text = text };
            button.Click += (_, _) => onClick();
            StyleButton(button, buttons.Length, 40, 12);
            if (AppLayout.AppSize?.IsTablet == true && AppLayout.AppStyle is { } style && _context.GetDrawable(icon)?.Mutate() is { } iconDrawable)
            {
                iconDrawable.SetTint(style.ColorText);
                int iconSize = AppLayout.DpToPixel(18);
                iconDrawable.SetBounds(0, 0, iconSize, iconSize);
                var inset = new Android.Graphics.Drawables.InsetDrawable(iconDrawable, AppLayout.DpToPixel(8), 0, 0, 0);
                inset.SetBounds(0, 0, iconSize + AppLayout.DpToPixel(8), iconSize);
                button.SetCompoundDrawables(inset, null, null, null);
                button.CompoundDrawablePadding = AppLayout.DpToPixel(4);
                button.SetPadding(AppLayout.DpToPixel(6), 0, AppLayout.DpToPixel(6), 0);
            }
            var lp = new LinearLayout.LayoutParams(0, AppLayout.DpToPixel(40), 1f);
            lp.SetMargins(AppLayout.DpToPixel(4), AppLayout.DpToPixel(4), AppLayout.DpToPixel(4), AppLayout.DpToPixel(4));
            row.AddView(button, lp);
        }
        parent.AddView(row, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
    }

    private void StyleButton(Button button, int buttonsInRow, int heightDp, float textSp, AppStyle? styleOverride = null)
    {
        var style = styleOverride ?? AppLayout.AppStyle;
        if (style is null)
            return;

        button.Tag = TagNoStyle;
        button.SetAllCaps(false);
        button.SetTextSize(Android.Util.ComplexUnitType.Sp, textSp);
        button.SetMinHeight(0);
        button.SetMinimumHeight(0);
        button.SetMinWidth(0);
        button.SetMinimumWidth(0);
        button.SetSingleLine(true);
        button.SetIncludeFontPadding(false);
        button.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        button.Typeface = style.FontTypeFace;
        button.SetTextColor(style.ColorText);
        int width = Math.Max(1, _previewWidth / Math.Max(1, buttonsInRow) - AppLayout.DpToPixel(16));
        AppLayout.SetBackgroundStyle(button, style.StyleMode, style.ColorAccentAlternativ, style.ColorAccentAlternativ, AppLayout.AppBackgroundStyle.singlecolor, true, new Android.Util.Size(width, AppLayout.DpToPixel(heightDp)));
        button.BackgroundTintList = null;
    }

    private (SeekBar, TextView) AddSeekRow(LinearLayout parent, string label, int max, Action<int> store, Func<int, int> display)
    {
        var row = new LinearLayout(_context) { Orientation = Android.Widget.Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(0, AppLayout.DpToPixel(8), 0, AppLayout.DpToPixel(8));
        var title = new TextView(_context) { Text = label, Tag = TagNoStyle };
        title.SetTextSize(Android.Util.ComplexUnitType.Sp, 13);
        title.SetMaxLines(1);
        var seek = new SeekBar(_context) { Max = max };
        var value = new TextView(_context) { Text = "0", Gravity = GravityFlags.Center, Tag = TagNoStyle };
        _styledTexts.Add(title);
        _styledTexts.Add(value);
        seek.ProgressChanged += (_, e) =>
        {
            value.Text = display(e.Progress).ToString();
            if (_loading) return;
            store(e.Progress);
            RefreshPreview();
        };
        row.AddView(title, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 3.2f));
        row.AddView(seek, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 5f));
        row.AddView(value, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 0.8f));
        parent.AddView(row, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        return (seek, value);
    }

    private CheckBox AddCheck(LinearLayout parent, string text, EventHandler<CompoundButton.CheckedChangeEventArgs> handler)
    {
        var check = new CheckBox(_context) { Text = text, Tag = TagNoStyle };
        _styledTexts.Add(check);
        check.CheckedChange += handler;
        parent.AddView(check, parent.Orientation == Android.Widget.Orientation.Horizontal
            ? new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)
            : new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        return check;
    }

    private void OnBarsHideChanged(object? sender, CompoundButton.CheckedChangeEventArgs e)
    {
        if (_loading) return;
        Storage.Put(Key("LayoutSystembarsHide"), e.IsChecked);
        if (!e.IsChecked)
        {
            Storage.Put(Key("LayoutSystembarsOverlay"), false);
            _loading = true;
            _checkBarsOverlay.Checked = false;
            _loading = false;
        }
        RefreshPreview();
    }

    private void OnBarsOverlayChanged(object? sender, CompoundButton.CheckedChangeEventArgs e)
    {
        if (_loading) return;
        Storage.Put(Key("LayoutSystembarsOverlay"), e.IsChecked);
        if (e.IsChecked)
        {
            Storage.Put(Key("LayoutSystembarsHide"), true);
            _loading = true;
            _checkBarsHide.Checked = true;
            _loading = false;
        }
        RefreshPreview();
    }

    private void AddTileEffectRow(LinearLayout parent)
    {
        // Title above the options: on phones the four options don't fit next to the label
        var row = new LinearLayout(_context) { Orientation = Android.Widget.Orientation.Vertical };
        row.SetPadding(0, AppLayout.DpToPixel(8), 0, AppLayout.DpToPixel(8));
        var title = new TextView(_context) { Text = S(Resource.String.CardEffect), Tag = TagNoStyle };
        title.SetTextSize(Android.Util.ComplexUnitType.Sp, 13);
        title.SetMaxLines(1);
        _styledTexts.Add(title);

        var group = new RadioGroup(_context) { Orientation = Android.Widget.Orientation.Horizontal };
        RadioButton AddRadio(string text)
        {
            var radio = new RadioButton(_context) { Text = text, Tag = TagNoStyle, Id = View.GenerateViewId() };
            radio.SetTextSize(Android.Util.ComplexUnitType.Sp, 13);
            radio.SetSingleLine(true);
            radio.SetMinHeight(AppLayout.DpToPixel(40));
            _styledTexts.Add(radio);
            group.AddView(radio, new RadioGroup.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, 1f));
            return radio;
        }
        _radioEffectNone = AddRadio(S(Resource.String.CardEffectNone));
        _radioEffectBorder = AddRadio(S(Resource.String.CardEffectBorder));
        _radioEffectShadow = AddRadio(S(Resource.String.CardEffectShadow));
        _radioEffect3D = AddRadio(S(Resource.String.CardEffect3D));
        group.CheckedChange += (_, _) => OnTileEffectChanged();

        row.AddView(title, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        row.AddView(group, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        parent.AddView(row, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
    }

    private void OnTileEffectChanged()
    {
        if (_loading) return;
        Storage.Put(Key("LayoutCardShade3D"), _radioEffect3D.Checked);
        Storage.Put(Key("LayoutCardElevation"), _radioEffectShadow.Checked);
        Storage.Put(Key("LayoutCardBorder"), _radioEffectBorder.Checked);
        UpdateTileEffectAvailability();
        RefreshPreview();
    }

    // Below this opacity step shadow and 3D effect fade out almost completely (see AppLayout.ShadowAlpha)
    private const int EffectMinOpacityStep = 6;

    private void UpdateTileEffectAvailability()
    {
        bool usable = _seekTileOpacity.Progress >= EffectMinOpacityStep;
        foreach (var radio in new[] { _radioEffectShadow, _radioEffect3D })
        {
            radio.Enabled = usable || radio.Checked;
            radio.Alpha = usable ? 1f : 0.4f;
        }
    }

    private void SwitchMode(AppLayout.AppModeValue mode)
    {
        _mode = mode;
        LoadControls();
        RefreshPreview();
    }

    private void LoadControls()
    {
        _loading = true;
        try
        {
            bool light = _mode == AppLayout.AppModeValue.light;
            _buttonLight.Alpha = light ? 1f : 0.4f;
            _buttonDark.Alpha = light ? 0.4f : 1f;

            _seekOuter.Progress = Storage.Get(Key("LayoutOuterMargin"), 0);
            _seekEase.Progress = Storage.Get(Key("LayoutModuleMargin"), 25) / 5;
            _seekRounding.Progress = Storage.Get(Key("LayoutRounding"), 5);
            _seekTileMargin.Progress = Storage.Get(Key("LayoutCardMargin"), 5);
            _textOuter.Text = _seekOuter.Progress.ToString();
            _textEase.Text = _seekEase.Progress.ToString();
            _textRounding.Text = _seekRounding.Progress.ToString();
            _textTileMargin.Text = _seekTileMargin.Progress.ToString();
            _seekTileOpacity.Progress = Storage.Get(Key("LayoutCardOpacity"), AppStyle.DefaultCardOpacity);
            _textTileOpacity.Text = _seekTileOpacity.Progress.ToString();
            _seekPhotoAlpha.Progress = Storage.Get(Key(BackgroundPhoto.KeyAlpha), BackgroundPhoto.DefaultAlphaStep(_mode == AppLayout.AppModeValue.light));
            _textPhotoAlpha.Text = _seekPhotoAlpha.Progress.ToString();

            bool shade3D = Storage.Get(Key("LayoutCardShade3D"), true);
            bool border = !shade3D && Storage.Get(Key("LayoutCardBorder"), false);
            bool shadow = !shade3D && !border && Storage.Get(Key("LayoutCardElevation"), false);
            (shade3D ? _radioEffect3D : border ? _radioEffectBorder : shadow ? _radioEffectShadow : _radioEffectNone).Checked = true;
            UpdateTileEffectAvailability();
            _checkModuleFrame.Checked = Storage.Get(Key("LayoutModuleShadow"), false);
            _checkBarsHide.Checked = Storage.Get(Key("LayoutSystembarsHide"), true);
            _checkBarsOverlay.Checked = Storage.Get(Key("LayoutSystembarsOverlay"), false);
            _checkMenuButton.Checked = Storage.Get(Key("LayoutMenuButtonShow"), true);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        finally { _loading = false; }
    }

    // ---------- Selections ----------

    private void SelectBackgroundColor()
    {
        var items = new AppSettingValues().GetBackgroundColorSelectionBoxList(_mode == AppLayout.AppModeValue.light ? 1 : 2);
        var box = new SimpleSelectionBox(_context, S(Resource.String.SettingsGeneralBackgroundColorMsg), items, _mode);
        box.ItemSelected += (_, item) => { Storage.Put(Key("LayoutStyle"), item.ID); RefreshPreview(); };
    }

    private void SelectBackgroundStyle()
    {
        int styleId = Storage.Get(Key("LayoutStyle"), _mode == AppLayout.AppModeValue.light ? AppLayout.DefaultStyleIDLight : AppLayout.DefaultStyleIDDark);
        var items = new AppSettingValues().GetBackgroundStyleSelectionBoxList(_mode, styleId, StyleData.GetBackgroundColor(styleId));
        var box = new SimpleSelectionBox(_context, S(Resource.String.SettingsGeneralBackgroundStyleMsg), items, _mode);
        box.ItemSelected += (_, item) => { Storage.Put(Key("LayoutBackgroundStyle"), item.Key); RefreshPreview(); };
    }

    private void SelectAccentColor()
    {
        var items = new AppSettingValues().GetAccentColorSelectionBoxList(_mode);
        var box = new SimpleSelectionBox(_context, S(Resource.String.SettingsGeneralAccentColorMsg), items, _mode);
        box.ItemSelected += (_, item) => { Storage.Put(Key("LayoutAccentColor"), item.Key); RefreshPreview(); };
    }

    private void SelectFont()
    {
        var items = new AppSettingValues().GetFontsSelectionBoxList(_mode);
        var box = new SimpleSelectionBox(_context, S(Resource.String.SettingsGeneralFontMsg), items, _mode, true);
        box.ItemSelected += (_, item) => { Storage.Put(Key("LayoutFont"), item.Key); RefreshPreview(); };
    }

    private async void SelectPhoto()
    {
        try
        {
            bool hasPhoto = !string.IsNullOrEmpty(BackgroundPhoto.GetPath(Storage, _mode == AppLayout.AppModeValue.light));
            if (!hasPhoto)
            {
                PickPhoto();
                return;
            }

            string choose = S(Resource.String.BackgroundPhotoChoose);
            string remove = S(Resource.String.BackgroundPhotoRemove);
            string? response = await new Dialogs(_context).QuestionBox(
                S(Resource.String.BackgroundPhoto),
                S(Resource.String.BackgroundPhotoQuestion),
                choose,
                S(Resource.String.Cancel),
                remove);

            if (response == choose)
            {
                PickPhoto();
            }
            else if (response == remove)
            {
                Storage.Put(Key(BackgroundPhoto.KeyPath), string.Empty);
                RefreshPreview();
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private void PickPhoto()
    {
        try
        {
            if (_context is not Android.App.Activity activity) return;

            if (OperatingSystem.IsAndroidVersionAtLeast(33))
            {
                try
                {
                    var picker = new Intent(Android.Provider.MediaStore.ActionPickImages);
                    picker.SetType("image/*");
                    activity.StartActivityForResult(picker, RequestPickPhoto);
                    return;
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }

            var intent = new Intent(Intent.ActionOpenDocument);
            intent.AddCategory(Intent.CategoryOpenable);
            intent.SetType("image/*");
            activity.StartActivityForResult(intent, RequestPickPhoto);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    public static void HandleActivityResult(int requestCode, Android.App.Result resultCode, Intent? data)
    {
        if (requestCode != RequestPickPhoto || resultCode != Android.App.Result.Ok || data?.Data is null)
            return;
        _active?.OnPhotoPicked(data.Data);
    }

    private void OnPhotoPicked(Android.Net.Uri uri)
    {
        string? path = BackgroundPhoto.CopyFromUri(_context, uri);
        if (path is null) return;
        Storage.Put(Key(BackgroundPhoto.KeyPath), path);
        RefreshPreview();
    }

    private void SelectFontColor()
    {
        var items = new AppSettingValues().GetFontColorsSelectionBoxList(_mode);
        var box = new SimpleSelectionBox(_context, S(Resource.String.SettingsGeneralFontColorMsg), items, _mode, true);
        box.ItemSelected += (_, item) => { Storage.Put(Key("LayoutFontColor"), item.Key); RefreshPreview(); };
    }

    // ---------- Preview ----------

    private void RefreshPreview()
    {
        try
        {
            if (_seekPhotoAlpha.Parent is View photoAlphaRow)
                photoAlphaRow.Visibility = string.IsNullOrEmpty(BackgroundPhoto.GetPath(Storage, _mode == AppLayout.AppModeValue.light)) ? ViewStates.Gone : ViewStates.Visible;

            var style = new AppStyle(_mode);
            int width = _boxWidth > 0 ? _boxWidth : AppLayout.AppSize!.Width;            int height = AppLayout.DpToPixel(_previewHeightDp);

            _preview.RemoveAllViews();
            var uiStyle = AppLayout.AppStyle ?? style;
            foreach (var styled in _styledTexts)
            {
                styled.SetTextColor(uiStyle.ColorText);
                styled.Typeface = uiStyle.FontTypeFace;
            }
            AppLayout.SetBackgroundStyle(_preview, _mode, style.ColorBackground, style.ColorGradient, style.StyleBackground, true, new Android.Util.Size(width, height));

            string photoPath = BackgroundPhoto.GetPath(Storage, _mode == AppLayout.AppModeValue.light);
            if (!string.IsNullOrEmpty(photoPath))
            {
                bool deviceLandscape = AppLayout.AppSize!.Orientation == Android.Content.Res.Orientation.Landscape;
                string photoKey = photoPath + (deviceLandscape ? "|L" : "|P");
                if (_photoBitmapPath != photoKey)
                {
                    _photoBitmap = BackgroundPhoto.Load(photoPath, 800, deviceLandscape);
                    _photoBitmapPath = photoKey;
                }
                if (_photoBitmap is not null)
                {
                    var photoView = new ImageView(_context) { Tag = TagNoStyle, Alpha = Storage.Get(Key(BackgroundPhoto.KeyAlpha), BackgroundPhoto.DefaultAlphaStep(_mode == AppLayout.AppModeValue.light)) / 10f };
                    photoView.SetScaleType(ImageView.ScaleType.CenterCrop);
                    photoView.SetImageBitmap(_photoBitmap);
                    _preview.AddView(photoView, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
                }
            }

            int outer = Math.Min(Storage.Get(Key("LayoutOuterMargin"), 0) * AppLayout.AppSize!.LayoutBaseSize, height / 4);
            int gap = Math.Min(style.ModuleMargin, Math.Max(width, _previewWidth) / 12) / 2;

            bool barsHidden = Storage.Get(Key("LayoutSystembarsHide"), true);
            bool barsOverlay = Storage.Get(Key("LayoutSystembarsOverlay"), false);
            bool menuButton = Storage.Get(Key("LayoutMenuButtonShow"), true);
            int barHeight = AppLayout.DpToPixel(22);
            int barInset = barsHidden ? 0 : barHeight;

            int menuWidth = AppLayout.DpToPixel(32);
            var column = new LinearLayout(_context) { Orientation = Android.Widget.Orientation.Vertical };
            column.SetPadding(outer + menuWidth, outer + barInset, outer, outer + barInset);

            var row = new LinearLayout(_context) { Orientation = Android.Widget.Orientation.Horizontal };
            row.SetClipChildren(false);
            column.SetClipChildren(false);

            string[] titles = [string.Format(S(Resource.String.ThemeEditorSampleText), 1), string.Format(S(Resource.String.ThemeEditorSampleText), 2), string.Format(S(Resource.String.ThemeEditorSampleText), 3)];
            int[] icons = [Resource.Drawable.FABSettings, Resource.Drawable.FABCalendar, Resource.Drawable.FABClock];
            int cardCount = AppLayout.AppSize?.IsTablet == true || AppLayout.AppSize?.Orientation == Android.Content.Res.Orientation.Landscape ? titles.Length : 2;
            int tileGap = style.CardMargin;
            row.SetPadding(gap, gap, gap, gap);
            for (int i = 0; i < cardCount; i++)
            {
                var card = BuildPreviewCard(style, titles[i], icons[i], i + 1);
                var lp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f);
                lp.SetMargins(tileGap, tileGap, tileGap, tileGap);
                row.AddView(card, lp);
            }

            column.AddView(row, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));

            var sampleButton = new Button(_context) { Text = S(Resource.String.ThemeEditorSampleButton) };
            StyleButton(sampleButton, 2, 36, 12, style);
            var sampleBackground = new Android.Graphics.Drawables.GradientDrawable();
            sampleBackground.SetColor(style.ColorAccentAlternativ);
            sampleBackground.SetCornerRadius(style.CardCorners);
            sampleButton.Background = sampleBackground;
            var buttonLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, AppLayout.DpToPixel(36));
            buttonLp.SetMargins(gap, 0, gap, gap);
            column.AddView(sampleButton, buttonLp);

            _preview.AddView(column, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

            if (menuButton)
            {
                var menu = new TextView(_context) { Text = "\u2630", Tag = TagNoStyle, Typeface = style.FontTypeFace };
                menu.SetTextColor(style.ColorText);
                menu.SetTextSize(Android.Util.ComplexUnitType.Sp, 18);
                menu.SetPadding(outer + gap, barInset + outer + gap, 0, 0);
                _preview.AddView(menu, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Left | GravityFlags.Top));
            }

            if (!barsHidden || barsOverlay)
            {
                var barColor = barsOverlay ? Color.Argb(90, 0, 0, 0) : style.ColorBackgroundAlternativ;
                var topBar = new LinearLayout(_context) { Orientation = Android.Widget.Orientation.Horizontal, Tag = TagNoStyle };
                topBar.SetBackgroundColor(barColor);
                topBar.SetGravity(GravityFlags.CenterVertical);
                topBar.SetPadding(AppLayout.DpToPixel(8), 0, AppLayout.DpToPixel(8), 0);
                var clock = BarText("12:34", style);
                var spacer = new View(_context);
                var status = BarText("\u25B2 \u25CF \u2587 87%", style);
                topBar.AddView(clock);
                topBar.AddView(spacer, new LinearLayout.LayoutParams(0, 1, 1f));
                topBar.AddView(status);
                _preview.AddView(topBar, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, barHeight, GravityFlags.Top));
                var bottomBar = new LinearLayout(_context) { Orientation = Android.Widget.Orientation.Horizontal, Tag = TagNoStyle };
                bottomBar.SetBackgroundColor(barColor);
                bottomBar.SetGravity(GravityFlags.Center);
                foreach (var symbol in new[] { "\u2630", "\u25CB", "\u25C0" })
                {
                    var t = BarText(symbol, style);
                    t.Gravity = GravityFlags.Center;
                    bottomBar.AddView(t, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f));
                }
                _preview.AddView(bottomBar, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, barHeight, GravityFlags.Bottom));
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private TextView BarText(string text, AppStyle style)
    {
        var t = new TextView(_context) { Text = text, Tag = TagNoStyle, Typeface = style.FontTypeFace };
        t.SetTextColor(style.ColorText);
        t.SetTextSize(Android.Util.ComplexUnitType.Sp, 10);
        t.SetSingleLine(true);
        return t;
    }

    private CardView BuildPreviewCard(AppStyle style, string title, int iconResource, int number)
    {
        var card = new CardView(_context) { Tag = TagNoAutoStyle };
        card.Radius = style.CardCorners;
        bool neo3D = style.CardShadow && style.CardShadow3D;
        card.CardElevation = style.CardElevation ? AppLayout.DpToPixel(4) * style.CardOpacity : 0;
        if (style.CardElevation)
        {
            var shadowColor = Color.Argb(AppLayout.ShadowAlpha(style.CardOpacity), 0, 0, 0);
            card.SetOutlineAmbientShadowColor(shadowColor);
            card.SetOutlineSpotShadowColor(shadowColor);
        }
        var flatColor = style.CardColorBackground;
        card.SetCardBackgroundColor(style.CardShadow && !neo3D ? flatColor : Color.Transparent);
        if (style.CardBorder)
        {
            var border = new Android.Graphics.Drawables.GradientDrawable();
            border.SetCornerRadius(style.CardCorners);
            border.SetColor(Color.Transparent);
            border.SetStroke(AppLayout.TileBorderWidth, AppLayout.TileBorderColor);
            card.Foreground = border;
        }

        var content = new LinearLayout(_context) { Orientation = Android.Widget.Orientation.Vertical, Tag = TagNoStyle };
        content.SetGravity(GravityFlags.CenterHorizontal);
        int pad = AppLayout.DpToPixel(6);
        content.SetPadding(pad, pad, pad, pad);

        var accent = new View(_context) { Tag = TagNoStyle };
        accent.SetBackgroundColor(style.ColorAccent);
        content.AddView(accent, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, AppLayout.DpToPixel(6)));

        var icon = new ImageView(_context) { Tag = TagNoStyle };
        icon.SetImageResource(iconResource);
        icon.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(style.ColorAccent);
        var iconLp = new LinearLayout.LayoutParams(AppLayout.DpToPixel(28), AppLayout.DpToPixel(28));
        iconLp.SetMargins(0, AppLayout.DpToPixel(6), 0, 0);
        content.AddView(icon, iconLp);

        var text = new TextView(_context) { Text = title, Tag = TagNoStyle, Typeface = style.FontTypeFace };
        text.SetTextColor(style.ColorText);
        text.SetTextSize(Android.Util.ComplexUnitType.Sp, 16);
        content.AddView(text, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));

        var info = new TextView(_context) { Text = string.Format(S(Resource.String.ThemeEditorSampleInfo), number), Tag = TagNoStyle, Typeface = style.FontTypeFace };
        info.SetTextColor(style.ColorSubText);
        info.SetTextSize(Android.Util.ComplexUnitType.Sp, 12);
        content.AddView(info, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));

        if (neo3D)
        {
            // The neumorphic look is drawn directly around the card bounds (same colors as the real tiles).
            var (neoBack, neoDark, neoLight) = AppLayout.GetPreviewNeoColors(style);
            int shadow = Math.Max(2, AppLayout.DpToPixel(4));
            var neoBackground = new NeoPreviewDrawable(style.CardCorners, shadow, neoBack, neoDark, neoLight);
            card.SetCardBackgroundColor(Color.Transparent);
            card.Background = neoBackground;
            card.SetLayerType(LayerType.Software, null);
            card.SetContentPadding(shadow, shadow, shadow, shadow);
            card.AddView(content, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
            return card;
        }

        card.AddView(content, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        return card;
    }

    private sealed class NeoPreviewDrawable(float radius, int shadow, Color background, Color dark, Color light) : Android.Graphics.Drawables.Drawable
    {
        private readonly Paint _paint = new(PaintFlags.AntiAlias);

        public override void Draw(Canvas canvas)
        {
            var b = Bounds;
            var rect = new RectF(b.Left + shadow, b.Top + shadow, b.Right - shadow, b.Bottom - shadow);
            _paint.Color = background;
            _paint.SetShadowLayer(shadow, shadow / 2f, shadow / 2f, dark);
            canvas.DrawRoundRect(rect, radius, radius, _paint);
            _paint.SetShadowLayer(shadow, -shadow / 2f, -shadow / 2f, light);
            canvas.DrawRoundRect(rect, radius, radius, _paint);
            _paint.ClearShadowLayer();
        }

        public override void SetAlpha(int alpha) => _paint.Alpha = alpha;
        public override void SetColorFilter(ColorFilter? colorFilter) => _paint.SetColorFilter(colorFilter);
        [Obsolete("Required by Drawable")]
        public override int Opacity => (int)Format.Translucent;
    }
}
