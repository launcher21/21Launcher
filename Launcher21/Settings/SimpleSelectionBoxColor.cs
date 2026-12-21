using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Util;
using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.RecyclerView.Widget;
using L21.Picker;
using static Launcher21.AppDimension;
using static Launcher21.AppLayout;

namespace Launcher21;

// ? EXTENDED: Support for foreground and background colors (for WLED effects) and an optional brightness channel
public sealed record ColorRGBW(Color RGB, int WhiteIntensity, Color? SecondaryRGB = null, int SecondaryWhiteIntensity = -1, int Brightness = -1);

public sealed class SimpleSelectionBoxColor
{
    public event EventHandler<ColorRGBW>? ColorSelected;

    private readonly Android.App.Dialog _popupDialog;
    private readonly Context _context;
    private readonly AppLayout.AppModeValue _styleMode;
    private readonly bool _hasHeader;
    private readonly bool _smallItems;
    private readonly bool _showWhiteIntensity;
    private readonly bool _showForeBackSelection;
    private readonly bool _autoCloseOnSelection;
    private readonly bool _showBrightness;
    private readonly float _minBrightness;
    private readonly float _maxBrightness;
    
    // ? NEW: Track foreground/background color state
    private Color _foregroundColor;
    private int _foregroundWhite = -1;
    private Color _backgroundColor = Color.Transparent;
    private int _backgroundWhite = -1;
    private bool _isSelectingForeground = true;

    public SimpleSelectionBoxColor(Context context, string header, List<SimpleSelectionBoxItem> selectionList, 
        Color defaultForegroundColor, Color defaultBackgroundColor = default, 
        AppLayout.AppModeValue styleMode = AppModeValue.light, bool smallItems = false, 
        bool showTitle = true, bool showWhiteIntensity = false, int whiteIntensity = -1, 
        bool showForeBackSelection = false, bool autoCloseOnSelection = false,
        float minBrightness = 0f, float maxBrightness = 1f,
        bool showBrightness = false, int brightness = -1, bool showColorWheel = true)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(selectionList);

        _context = context;
        _styleMode = styleMode;
        _smallItems = smallItems;
        _showWhiteIntensity = showWhiteIntensity;
        _showForeBackSelection = showForeBackSelection;
        _autoCloseOnSelection = autoCloseOnSelection;
        _minBrightness = minBrightness;
        _maxBrightness = maxBrightness;
        _showBrightness = showBrightness;
        _hasHeader = !string.IsNullOrEmpty(header);

        // ? NEW: Initialize color state
        _foregroundColor = defaultForegroundColor;
        _foregroundWhite = whiteIntensity;
        _backgroundColor = defaultBackgroundColor;

        _popupDialog = new Android.App.Dialog(_context);
        _popupDialog.SetContentView(Resource.Layout.SimpleSelectionBoxColor);
        _popupDialog.Show();
        AppLayout.SetPopUpLayout(_popupDialog, PopUpDialogSize.Medium);

        InitializeHeader(header);
        InitializeLandscapeLayout();
        InitializeColorPicker();
        if (!showColorWheel)
            _popupDialog.FindViewById<LinearLayout>(Resource.Id.SettingsSelectionBoxColorLinearLayoutPicker)!.Visibility = ViewStates.Gone;
        InitializeWhiteIntensity(showWhiteIntensity, whiteIntensity);
        InitializeBrightness(showBrightness, brightness);
        InitializeForeBackSelection(showForeBackSelection);

        var album = new SimpleSelectionBoxAlbum();
        album.Init(selectionList, _context);
        var itemAdapter = new SimpleSelectionBoxAlbumAdapter(album)
        {
            ShowTitle = showTitle,
            AppMode = _styleMode
        };
        itemAdapter.ItemClick += SelectionOnItemClick;

        var scrollToPosition = selectionList.FindIndex(item => item.Selected);
        InitCardsView(itemAdapter, scrollToPosition);
        ColorPickerSetColor(defaultForegroundColor);
    }

    /// <summary>
    /// Adds a "Presets" tab next to the color view. Must be called on the UI thread.
    /// </summary>
    public void AddPresetsTab(string colorLabel, string presetsLabel, IList<string> presetNames, Action<string> onPresetSelected)
    {
        if (presetNames.Count == 0) return;
        if (_popupDialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutSettingsSelectionBoxColorPickerMain) is not { } colorMain ||
            colorMain.Parent is not LinearLayout parent)
            return;

        var style = AppLayout.AppStyle!;
        int activeColor = style.ColorAccent;
        int inactiveColor = style.ColorAccentAlternativTwo;

        var bar = new LinearLayout(_context) { Orientation = Orientation.Horizontal };
        bar.SetGravity(GravityFlags.Center);
        bar.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);

        TextView CreateTab(string text)
        {
            var tab = new TextView(_context) { Text = text, Gravity = GravityFlags.Center };
            var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            lp.SetMargins(6, 4, 6, 4);
            tab.LayoutParameters = lp;
            tab.SetPadding(24, 10, 24, 10);
            AppLayout.SetTextViewStyle(tab, style.ColorText);
            var bg = new GradientDrawable();
            bg.SetCornerRadius(20f);
            bg.SetColor(inactiveColor);
            tab.Background = bg;
            return tab;
        }

        var colorTab = CreateTab(colorLabel);
        var presetTab = CreateTab(presetsLabel);
        bar.AddView(colorTab);
        bar.AddView(presetTab);

        var items = presetNames
            .Select((n, i) => new SimpleSelectionBoxItem(i + 1, n, n, category: "presets"))
            .ToList();
        var presetAlbum = new SimpleSelectionBoxAlbum();
        presetAlbum.Init(items, _context);
        var presetAdapter = new SimpleSelectionBoxAlbumAdapter(presetAlbum) { ShowTitle = true, AppMode = _styleMode };
        presetAdapter.ItemClick += (_, item) =>
        {
            onPresetSelected(item.Key);
            _popupDialog.Dismiss();
        };

        var isLandscape = AppLayout.AppSize!.Orientation == Android.Content.Res.Orientation.Landscape;
        var popUpSize = AppLayout.AppSize.PopUpWindowGetSize(PopUpDialogSize.Medium);
        int availableHeight = (int)(popUpSize.Height * (isLandscape ? 0.7 : 0.55));
        var cardSize = new CardSize(new Size(popUpSize.Width, availableHeight), presetAdapter.ItemCount, 3, false, 1, 1, isLandscape ? 5 : 3);
        presetAdapter.CardHeight = cardSize.CardHeight;

        var scroll = new RecyclerView(_context) { Visibility = ViewStates.Gone };
        scroll.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 9f);
        scroll.SetLayoutManager(new GridLayoutManager(_context, cardSize.CardsPerRow, LinearLayoutManager.Vertical, false));
        scroll.AddItemDecoration(new RecyclerViewMatrixItemDecoration(1));
        scroll.SetAdapter(presetAdapter);
        presetAdapter.Refresh();

        void ShowTab(bool presets)
        {
            colorMain.Visibility = presets ? ViewStates.Gone : ViewStates.Visible;
            scroll.Visibility = presets ? ViewStates.Visible : ViewStates.Gone;
            ((GradientDrawable)colorTab.Background!).SetColor(presets ? inactiveColor : activeColor);
            ((GradientDrawable)presetTab.Background!).SetColor(presets ? activeColor : inactiveColor);
        }

        colorTab.Click += (_, _) => ShowTab(false);
        presetTab.Click += (_, _) => ShowTab(true);

        int index = parent.IndexOfChild(colorMain);
        parent.AddView(bar, index);
        parent.AddView(scroll, index + 2);
        ShowTab(false);
    }

    private void InitializeHeader(string header)
    {
        if (_popupDialog.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSelectionBoxHeader) is { } headerLayout)
            headerLayout.SetBackgroundColor(AppLayout.AppStyle!.ColorAccentAlternativ);

        if (_popupDialog.FindViewById<TextView>(Resource.Id.SettingsSelectionBoxTextViewHeader) is { } headerView)
        {
            if (_hasHeader)
            {
                headerView.Text = header;
            }
            else
            {
                headerView.Visibility = ViewStates.Gone;
            }
        }


        if (_popupDialog.FindViewById<ImageButton>(Resource.Id.imageButtonSelectionBoxClose) is { } closeButton)
            closeButton.Click += (_, _) => _popupDialog.Dismiss();

        var padding = AppLayout.AppSize!.LayoutBaseSize;
        _popupDialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutSettingsSelectionBoxColorPickerMain)
            ?.SetPadding(padding, padding, padding, padding);
    }

    private void InitializeLandscapeLayout()
    {
        if (AppLayout.AppSize!.Orientation != Android.Content.Res.Orientation.Landscape)
            return;

        // Landscape: place ColorPicker and RecyclerView side by side, WhiteSlider below
        if (_popupDialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutSettingsSelectionBoxColorPickerMain) is not { } mainLayout)
            return;

        // Retrieve all views before RemoveAllViews is called
        var pickerLayout = _popupDialog.FindViewById<LinearLayout>(Resource.Id.SettingsSelectionBoxColorLinearLayoutPicker);
        var recyclerView = _popupDialog.FindViewById<RecyclerView>(Resource.Id.SettingsSelectionBoxRecyclerView);
        var whiteLayout = _popupDialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutSettingsSelectionBoxWhiteValue);

        // Keep mainLayout vertical (for the two rows)
        mainLayout.Orientation = Orientation.Vertical;
        mainLayout.RemoveAllViews();

        // Create horizontal layout for ColorPicker + RecyclerView side by side
        var horizontalContainer = new LinearLayout(_context)
        {
            Orientation = Orientation.Horizontal,
            LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, 
                0, 
                9f)  // weight 9 for the upper area
        };

        // Add ColorPicker container to horizontal layout
        if (pickerLayout != null)
        {
            pickerLayout.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f);
            horizontalContainer.AddView(pickerLayout);
        }

        // Add RecyclerView to horizontal layout
        if (recyclerView != null)
        {
            recyclerView.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f);
            horizontalContainer.AddView(recyclerView);
        }

        // Add horizontal container (ColorPicker + RecyclerView) at the top
        mainLayout.AddView(horizontalContainer);

        // Add WhiteSlider below
        if (whiteLayout != null)
        {
            whiteLayout.LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, 
                0, 
                1f);  // weight 1 for the lower area
            whiteLayout.Orientation = Orientation.Horizontal;
            mainLayout.AddView(whiteLayout);
        }
    }

    private void InitializeColorPicker()
    {
        if (_popupDialog.FindViewById<ColorPicker>(Resource.Id.SettingsSelectionBoxColorPicker) is { } colorPicker)
        {
            colorPicker.SetValueRange(_minBrightness, _maxBrightness);
            colorPicker.Touch += ColorPickerTouchEvent;
        }
    }

    private void InitializeWhiteIntensity(bool show, int intensity)
    {
        if (_popupDialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutSettingsSelectionBoxWhiteValue) is not { } whiteLayout)
            return;

        if (show && intensity >= 0)
        {
            whiteLayout.Visibility = ViewStates.Visible;

            if (_popupDialog.FindViewById<SeekBar>(Resource.Id.seekBarSettingsSelectionBoxWhiteValue) is { } seekBar)
            {
                seekBar.Progress = intensity;
                seekBar.ProgressChanged += WhiteColorSeekBarProgressChanged;
            }
        }
        else
        {
            whiteLayout.Visibility = ViewStates.Gone;
        }
    }

    private void InitializeBrightness(bool show, int brightness)
    {
        if (_popupDialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutSettingsSelectionBoxBrightness) is not { } brightnessLayout)
            return;

        if (show && brightness >= 0)
        {
            brightnessLayout.Visibility = ViewStates.Visible;

            if (_popupDialog.FindViewById<SeekBar>(Resource.Id.seekBarSettingsSelectionBoxBrightness) is { } seekBar)
            {
                seekBar.Progress = Math.Clamp(brightness, 1, 254);
                seekBar.ProgressChanged += BrightnessSeekBarProgressChanged;
            }
        }
        else
        {
            brightnessLayout.Visibility = ViewStates.Gone;
        }
    }

    private void InitializeForeBackSelection(bool show)
    {
        if (_popupDialog.FindViewById<RadioGroup>(Resource.Id.radioGroupSelectionBoxColor) is { } radioGroup)
        {
            if (show)
            {
                radioGroup.Visibility = ViewStates.Visible;
                
                // ? NEW: Handle radio button selection changes
                radioGroup.CheckedChange += (sender, e) =>
                {
                    bool wasForeground = _isSelectingForeground;
                    _isSelectingForeground = e.CheckedId == Resource.Id.buttonSelectionBoxColorForeground;
                    
                    // Save current selection before switching
                    if (wasForeground)
                    {
                        _foregroundWhite = GetWhiteIntensity();
                    }
                    else
                    {
                        _backgroundWhite = GetWhiteIntensity();
                    }
                    
                    // Load the color for the newly selected mode
                    if (_isSelectingForeground)
                    {
                        ColorPickerSetColor(_foregroundColor);
                        if (_showWhiteIntensity && _foregroundWhite >= 0)
                        {
                            SetWhiteIntensity(_foregroundWhite);
                        }
                    }
                    else
                    {
                        ColorPickerSetColor(_backgroundColor);
                        if (_showWhiteIntensity && _backgroundWhite >= 0)
                        {
                            SetWhiteIntensity(_backgroundWhite);
                        }
                    }
                };
            }
            else
            {
                radioGroup.Visibility = ViewStates.Gone;
            }
        }
    }

    private void ColorPickerTouchEvent(object? sender, View.TouchEventArgs args)
    {
        if (sender is not ColorPicker picker || args.Event is null) return;

        picker.OnTouchEvent(args.Event);
        
        if (args.Event.Action == MotionEventActions.Up)
        {
            var selectedColor = new Color(picker.GetColor());
            int whiteIntensity = GetWhiteIntensity();
            
            // ? NEW: Store color based on foreground/background selection
            if (_isSelectingForeground)
            {
                _foregroundColor = selectedColor;
                _foregroundWhite = whiteIntensity;
            }
            else
            {
                _backgroundColor = selectedColor;
                _backgroundWhite = whiteIntensity;
            }
            
            // ? NEW: Fire event with both colors if fore/back selection enabled
            if (_showForeBackSelection)
            {
                ColorSelected?.Invoke(this, new ColorRGBW(
                    _foregroundColor, 
                    _foregroundWhite, 
                    _backgroundColor, 
                    _backgroundWhite,
                    GetBrightness()));
            }
            else
            {
                ColorSelected?.Invoke(this, new ColorRGBW(_foregroundColor, whiteIntensity, Brightness: GetBrightness()));
            }

            // The colour wheel keeps the dialog open so the user can fine-tune the colour
        }
    }

    private void SelectionOnItemClick(object? sender, SimpleSelectionBoxItem curItem)
    {
        var selectedColor = curItem.ColorBackground;
        int whiteIntensity = GetWhiteIntensity();
        
        // ? NEW: Store color based on foreground/background selection
        if (_isSelectingForeground)
        {
            _foregroundColor = selectedColor;
            _foregroundWhite = whiteIntensity;
        }
        else
        {
            _backgroundColor = selectedColor;
            _backgroundWhite = whiteIntensity;
        }
        
        ColorPickerSetColor(selectedColor);
        
        // ? NEW: Fire event with both colors if fore/back selection enabled
        if (_showForeBackSelection)
        {
            ColorSelected?.Invoke(this, new ColorRGBW(
                _foregroundColor, 
                _foregroundWhite, 
                _backgroundColor, 
                _backgroundWhite,
                GetBrightness()));
        }
        else
        {
            ColorSelected?.Invoke(this, new ColorRGBW(_foregroundColor, whiteIntensity, Brightness: GetBrightness()));
        }

        if (_autoCloseOnSelection)
            _popupDialog.Dismiss();
    }

    private void ColorPickerSetColor(Color color)
    {
        if (_popupDialog.FindViewById<ColorPicker>(Resource.Id.SettingsSelectionBoxColorPicker) is not { } colorPicker)
            return;

        colorPicker.SetColor(color.ToArgb());
        colorPicker.Invalidate();
    }

    private void InitCardsView(SimpleSelectionBoxAlbumAdapter albumAdapter, int scrollToPosition = -1, int maxItemsPerRow = 100)
    {
        if (albumAdapter is null || 
            _popupDialog.FindViewById<RecyclerView>(Resource.Id.SettingsSelectionBoxRecyclerView) is not { } recyclerView)
            return;

        var isLandscape = AppLayout.AppSize!.Orientation == Android.Content.Res.Orientation.Landscape;

        var popUpSize = AppLayout.AppSize.PopUpWindowGetSize(PopUpDialogSize.Medium);
        
        // In landscape mode the RecyclerView has full height but only half width,
        // so increase heightMultiplier accordingly
        var heightMultiplier = isLandscape 
            ? (_hasHeader ? 0.7 : 0.8) 
            : (_hasHeader ? 0.4 : 0.5);
        var widthMultiplier = isLandscape ? 0.4 : 1.0;
        
        var availableHeight = (int)(popUpSize.Height * heightMultiplier) - (AppLayout.AppStyle!.CardMargin * 2);
        var availableWidth = (int)(popUpSize.Width * widthMultiplier);
        var availableSize = new Size(availableWidth, availableHeight);
        
        // Feste Matrix berechnen, damit alle 30 Farben sichtbar sind ohne Scrollen
        // Portrait: 6 Spalten x 5 Zeilen = 30
        // Landscape: 5 Spalten x 6 Zeilen = 30
        int cols = isLandscape ? 5 : 6;
        int rows = (int)Math.Ceiling((double)albumAdapter.ItemCount / cols);
        var fixedMatrix = new Size(cols, rows);
        
        var cardSize = new CardSize(availableSize, albumAdapter.ItemCount, 2, false, 1, 1, cols, fixedMatrix, cardType: CardType.Standard);

        recyclerView.HasFixedSize = true;
        recyclerView.SetItemViewCacheSize(32);

        if (_smallItems)
            cardSize.CardHeight = (int)(cardSize.CardHeight * 0.75);

        albumAdapter.CardHeight = cardSize.CardHeight;

        recyclerView.SetLayoutManager(new GridLayoutManager(_context, 
            cardSize.CardsPerRow, LinearLayoutManager.Vertical, false));
        AppLayout.RecyclerViewRemoveItemDecorations(recyclerView);
        recyclerView.AddItemDecoration(new RecyclerViewMatrixItemDecoration(1));
        recyclerView.SetAdapter(albumAdapter);
        if (recyclerView.GetItemAnimator() is DefaultItemAnimator selColorAnimator)
            selColorAnimator.SupportsChangeAnimations = false;

        if (Build.VERSION.SdkInt >= BuildVersionCodes.Q)
        {
            recyclerView.VerticalScrollbarThumbDrawable = new ColorDrawable(AppLayout.AppStyle.ColorAccent);
        }

        if (scrollToPosition >= 0)
            recyclerView.ScrollToPosition(scrollToPosition);

        albumAdapter.Refresh();
        recyclerView.ScrollBy(0, 0);

        // Shrink cards to the real list height (e.g. when the Color/Presets tab bar takes space)
        int maxCardHeight = cardSize.CardHeight;
        void FitCards()
        {
            int height = recyclerView.Height - recyclerView.PaddingTop - recyclerView.PaddingBottom;
            if (height <= 0) return;
            int fitted = Math.Min(maxCardHeight, height / Math.Max(1, rows) - 2);
            if (fitted > 0 && fitted != albumAdapter.CardHeight)
            {
                albumAdapter.CardHeight = fitted;
                albumAdapter.NotifyDataSetChanged();
                // All rows fit now: reset the scroll offset kept from the initial (larger) layout
                recyclerView.Post(() => recyclerView.ScrollToPosition(0));
            }
        }
        recyclerView.LayoutChange += (_, _) => FitCards();
        recyclerView.Post(FitCards);
    }

    private void WhiteColorSeekBarProgressChanged(object? sender, SeekBar.ProgressChangedEventArgs args)
    {
        if (!args.FromUser || 
            _popupDialog.FindViewById<ColorPicker>(Resource.Id.SettingsSelectionBoxColorPicker) is not { } colorPicker)
            return;

        var selectedColor = new Color(colorPicker.GetColor());
        int whiteIntensity = GetWhiteIntensity();
        
        // ? NEW: Store color based on foreground/background selection
        if (_isSelectingForeground)
        {
            _foregroundColor = selectedColor;
            _foregroundWhite = whiteIntensity;
        }
        else
        {
            _backgroundColor = selectedColor;
            _backgroundWhite = whiteIntensity;
        }
        
        // ? NEW: Fire event with both colors if fore/back selection enabled
        if (_showForeBackSelection)
        {
            ColorSelected?.Invoke(this, new ColorRGBW(
                _foregroundColor, 
                _foregroundWhite, 
                _backgroundColor, 
                _backgroundWhite,
                GetBrightness()));
        }
        else
        {
            ColorSelected?.Invoke(this, new ColorRGBW(_foregroundColor, whiteIntensity, Brightness: GetBrightness()));
        }
    }

    private int GetWhiteIntensity()
    {
        if (!_showWhiteIntensity) 
            return -1;

        if (_popupDialog.FindViewById<SeekBar>(Resource.Id.seekBarSettingsSelectionBoxWhiteValue) is { } seekBar)
            return seekBar.Progress;

        return -1;
    }
    
    // ? NEW: Set white intensity programmatically
    private void SetWhiteIntensity(int intensity)
    {
        if (!_showWhiteIntensity || intensity < 0) 
            return;

        if (_popupDialog.FindViewById<SeekBar>(Resource.Id.seekBarSettingsSelectionBoxWhiteValue) is { } seekBar)
        {
            seekBar.Progress = intensity;
        }
    }

    private void BrightnessSeekBarProgressChanged(object? sender, SeekBar.ProgressChangedEventArgs args)
    {
        if (!args.FromUser) return;

        int brightness = GetBrightness();
        int whiteIntensity = GetWhiteIntensity();

        if (_showForeBackSelection)
        {
            ColorSelected?.Invoke(this, new ColorRGBW(
                _foregroundColor,
                _foregroundWhite,
                _backgroundColor,
                _backgroundWhite,
                brightness));
        }
        else
        {
            ColorSelected?.Invoke(this, new ColorRGBW(_foregroundColor, whiteIntensity, Brightness: brightness));
        }
    }

    private int GetBrightness()
    {
        if (!_showBrightness) return -1;
        if (_popupDialog.FindViewById<SeekBar>(Resource.Id.seekBarSettingsSelectionBoxBrightness) is { } seekBar)
            return seekBar.Progress;
        return -1;
    }
}