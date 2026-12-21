using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Views;
using Android.Views.Animations;
using AndroidX.CardView.Widget;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.RecyclerView.Widget;
using Bumptech.Glide;
using static Launcher21.AppDimension;
using static Launcher21.AppLayout;
using AG = Android.Graphics;

namespace Launcher21;

public sealed class SimpleSelectionBox
{
    public event EventHandler<SimpleSelectionBoxItem>? ItemSelected;
    public event EventHandler<SimpleSelectionBoxItem>? ItemLongSelected;
    public event EventHandler? Cancelled;

    private readonly Android.App.Dialog _popupDialog;
    private readonly Context _context;
    private readonly AppLayout.AppModeValue _styleMode;
    private readonly bool _hasHeader;
    private readonly bool _smallItems;
    private readonly bool _largeItems;
    private readonly bool _noImageTint;
    private bool _itemWasSelected;

    private SimpleSelectionBoxAlbum? _album;
    private SimpleSelectionBoxAlbumAdapter? _itemAdapter;
    private string _activeFilterKey = string.Empty;
    private readonly List<TextView> _filterButtons = [];
    private string? _hintFilterKey;
    private TextView? _hintView;
    private ImageButton? _infoButton;
    private PopUpDialogSize _resolvedDialogSize;
    private readonly bool _fitAllItems;

    public SimpleSelectionBox(Context context, string header, List<SimpleSelectionBoxItem> selectionList, 
        AppLayout.AppModeValue styleMode = AppModeValue.light, bool smallItems = false, bool largeItems = false,
        bool noImageTint = false, IList<(string Key, string Label)>? filterCategories = null, string? defaultFilterKey = null,
        string? hint = null, string? hintFilterKey = null,
        PopUpDialogSize? dialogSize = null, bool fitAllItems = false)
    {
        _fitAllItems = fitAllItems;
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(selectionList);

        _context = context;
        _styleMode = styleMode;
        _smallItems = smallItems;
        _largeItems = largeItems;
        _noImageTint = noImageTint;
        _hasHeader = !string.IsNullOrEmpty(header);

        _popupDialog = new Android.App.Dialog(_context);
        _popupDialog.SetContentView(Resource.Layout.SimpleSelectionBox);
        _popupDialog.Show();
        // Caller can force a specific size; otherwise use Medium (same as the color picker)
        _resolvedDialogSize = dialogSize ?? PopUpDialogSize.Medium;
        AppLayout.SetPopUpLayout(_popupDialog, _resolvedDialogSize);

        // SmallSquare has a different height than Small: keep the header row at the same height as in the other dialogs
        if (_resolvedDialogSize == PopUpDialogSize.SmallSquare &&
            _popupDialog.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSelectionBoxHeader) is { LayoutParameters: LinearLayout.LayoutParams headerLp } headerLayout)
        {
            var headerHeight = AppLayout.AppSize!.PopUpWindowGetSize(PopUpDialogSize.Small).Height / 10;
            headerLp.Height = headerHeight;
            headerLp.Weight = 0;
            headerLayout.LayoutParameters = headerLp;

            // Keep the list area square and add the header height on top
            var squareSize = AppLayout.AppSize.PopUpWindowGetSize(PopUpDialogSize.SmallSquare);
            _popupDialog.Window?.SetLayout(squareSize.Width, squareSize.Height + headerHeight);
        }

        if (_hasHeader)
        {
            if (_popupDialog.FindViewById<TextView>(Resource.Id.SettingsSelectionBoxTextViewHeader) is { } headerView)
                headerView.Text = header;
        }
        else
        {
            if (_popupDialog.FindViewById<TextView>(Resource.Id.SettingsSelectionBoxTextViewHeader) is { } headerView)
                headerView.Visibility = ViewStates.Gone;
        }

        _popupDialog.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSelectionBoxHeader)
            ?.SetBackgroundColor(AppLayout.AppStyle!.ColorAccentAlternativ);

        if (_popupDialog.FindViewById<ImageButton>(Resource.Id.imageButtonSelectionBoxClose) is { } closeButton)
            closeButton.Click += (_, _) => _popupDialog.Dismiss();

        _popupDialog.DismissEvent += (_, _) =>
        {
            if (!_itemWasSelected)
                Cancelled?.Invoke(this, EventArgs.Empty);
            ReleaseViews();
        };

        _album = new SimpleSelectionBoxAlbum();
        _album.Init(selectionList, _context);
        _itemAdapter = new SimpleSelectionBoxAlbumAdapter(_album);
        _itemAdapter.ItemClick += SelectionOnItemClick;
        _itemAdapter.ItemLongClick += SelectionOnItemLongClick;

        if (!string.IsNullOrEmpty(hint) &&
            _popupDialog.FindViewById<ImageButton>(Resource.Id.imageButtonSelectionBoxInfo) is { } infoButton)
        {
            _infoButton = infoButton;
            _hintFilterKey = hintFilterKey;
            infoButton.Click += (_, _) =>
            {
                try
                {
                    new Android.App.AlertDialog.Builder(_context)
                        .SetTitle(Resource.String.InfoTitle)!
                        .SetMessage(hint)!
                        .SetPositiveButton(Android.Resource.String.Ok, (d, _) => (d as IDialogInterface)?.Dismiss())!
                        .Show();
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            };
            bool showNow = hintFilterKey == null || hintFilterKey == (defaultFilterKey ?? filterCategories?[0].Key);
            infoButton.Visibility = showNow ? ViewStates.Visible : ViewStates.Gone;
        }

        if (filterCategories is { Count: > 0 })
        {
            _activeFilterKey = defaultFilterKey ?? filterCategories[0].Key;
            _album.SetFilter(_activeFilterKey);
            BuildFilterBar(filterCategories, _activeFilterKey);
        }

        var scrollToPosition = selectionList.FindIndex(item => item.Selected);
        InitCardsView(_itemAdapter, scrollToPosition, dialogSize: _resolvedDialogSize);
    }

    /// <summary>
    /// Adds the effect speed slider below the list.
    /// </summary>
    public void AddEffectSpeedSlider()
    {
        try
        {
            if (_popupDialog.FindViewById<FrameLayout>(Resource.Id.SettingsSelectionBoxFrameLayout)?.GetChildAt(0) is LinearLayout root)
                root.AddView(Launcher21.Models.Devices.LightEffectEngine.CreateSpeedView(_context));
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Adds a new filter tab with items to an already-open dialog.
    /// Items are tagged with the given category key and appended to the album.
    /// The new tab button is added to the existing filter bar (which is made visible if needed).
    /// Must be called on the UI thread.
    /// </summary>
    public void AddFilterTab(string key, string label, IList<SimpleSelectionBoxItem> newItems)
    {
        if (_album is null || _itemAdapter is null) return;

        foreach (var item in newItems)
            item.Category = key;

        _album.AddItems(newItems);

        if (_filterButtons.Exists(b => string.Equals((string?)b.Tag, key, StringComparison.Ordinal)))
        {
            _album.SetFilter(_activeFilterKey);
            _itemAdapter.NotifyDataSetChanged();
            return;
        }

        if (_popupDialog.FindViewById<HorizontalScrollView>(Resource.Id.horizontalScrollViewSelectionBoxFilters) is { } scroll &&
            _popupDialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutSelectionBoxFilters) is { } container)
        {
            scroll.Visibility = ViewStates.Visible;

            var activeColor = AppLayout.AppStyle!.ColorAccent;
            var inactiveColor = AppLayout.AppStyle!.ColorAccentAlternativTwo;
            var textColor = AppLayout.AppStyle!.ColorText;

            var btn = new TextView(_context) { Text = label };
            var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            lp.SetMargins(6, 4, 6, 4);
            btn.LayoutParameters = lp;
            btn.SetPadding(24, 10, 24, 10);
            btn.Gravity = Android.Views.GravityFlags.Center;
            AppLayout.SetTextViewStyle(btn, textColor);

            var bg = new GradientDrawable();
            bg.SetCornerRadius(20f);
            bg.SetColor(inactiveColor);
            btn.Background = bg;
            btn.Tag = key;

            btn.Click += (_, _) =>
            {
                _activeFilterKey = key;
                foreach (var b in _filterButtons)
                {
                    if (b.Background is GradientDrawable g)
                        g.SetColor(string.Equals((string?)b.Tag, key, StringComparison.Ordinal)
                            ? activeColor : inactiveColor);
                }
                _album.SetFilter(key);
                _itemAdapter.NotifyDataSetChanged();
                UpdateHintVisibility(key);
                RefreshCardsAfterFilterChange();
            };

            container.AddView(btn);
            _filterButtons.Add(btn);

            // Keep active button highlighted
            foreach (var b in _filterButtons)
            {
                if (b.Background is GradientDrawable g)
                    g.SetColor(string.Equals((string?)b.Tag, _activeFilterKey, StringComparison.Ordinal)
                        ? activeColor : inactiveColor);
            }
        }

        _itemAdapter.NotifyDataSetChanged();

        // Re-calculate card sizes now that the filter bar is visible.
        // Use Post() so the layout has been measured and scroll.Height is the real value.
        if (_popupDialog.FindViewById<HorizontalScrollView>(Resource.Id.horizontalScrollViewSelectionBoxFilters) is { } filterScroll &&
            _popupDialog.FindViewById<RecyclerView>(Resource.Id.SettingsSelectionBoxRecyclerView) is { } rv)
        {
            rv.Post(() =>
            {
                if (_itemAdapter is null) return;
                InitCardsView(_itemAdapter, -1, dialogSize: _resolvedDialogSize,
                    filterBarHeight: filterScroll.Height);
            });
        }
    }

    private void RefreshCardsAfterFilterChange()
    {
        if (!_fitAllItems) return;
        if (_popupDialog.FindViewById<HorizontalScrollView>(Resource.Id.horizontalScrollViewSelectionBoxFilters) is not { } filterScroll ||
            _popupDialog.FindViewById<RecyclerView>(Resource.Id.SettingsSelectionBoxRecyclerView) is not { } rv)
            return;

        rv.Post(() =>
        {
            if (_itemAdapter is null) return;
            int barHeight = filterScroll.Visibility == ViewStates.Visible ? filterScroll.Height : 0;
            InitCardsView(_itemAdapter, -1, dialogSize: _resolvedDialogSize, filterBarHeight: barHeight);
        });
    }

    private void BuildFilterBar(IList<(string Key, string Label)> filters, string activeKey)
    {
        if (_album is null || _itemAdapter is null) return;
        if (_popupDialog.FindViewById<HorizontalScrollView>(Resource.Id.horizontalScrollViewSelectionBoxFilters) is not { } scroll ||
            _popupDialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutSelectionBoxFilters) is not { } container)
            return;

        scroll.Visibility = ViewStates.Visible;
        container.RemoveAllViews();
        _filterButtons.Clear();

        var activeColor = AppLayout.AppStyle!.ColorAccent;
        var inactiveColor = AppLayout.AppStyle!.ColorAccentAlternativTwo;
        var textColor = AppLayout.AppStyle!.ColorText;

        foreach (var (key, label) in filters)
        {
            var btn = new TextView(_context) { Text = label };
            var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            lp.SetMargins(6, 4, 6, 4);
            btn.LayoutParameters = lp;
            btn.SetPadding(24, 10, 24, 10);
            btn.Gravity = Android.Views.GravityFlags.Center;
            AppLayout.SetTextViewStyle(btn, textColor);

            var bg = new GradientDrawable();
            bg.SetCornerRadius(20f);
            btn.Background = bg;
            btn.Tag = key;

            btn.Click += (_, _) =>
            {
                _activeFilterKey = key;
                foreach (var b in _filterButtons)
                {
                    if (b.Background is GradientDrawable g)
                        g.SetColor(string.Equals((string?)b.Tag, key, StringComparison.Ordinal)
                            ? activeColor : inactiveColor);
                }
                _album!.SetFilter(key);
                _itemAdapter!.NotifyDataSetChanged();
                UpdateHintVisibility(key);
                RefreshCardsAfterFilterChange();
            };

            container.AddView(btn);
            _filterButtons.Add(btn);
        }

        foreach (var b in _filterButtons)
        {
            if (b.Background is GradientDrawable g)
                g.SetColor(string.Equals((string?)b.Tag, activeKey, StringComparison.Ordinal)
                    ? activeColor : inactiveColor);
        }
    }

    private void UpdateHintVisibility(string activeKey)
    {
        if (_hintView is null && _infoButton is null) return;
        bool show = _hintFilterKey == null || string.Equals(_hintFilterKey, activeKey, StringComparison.Ordinal);
        if (_hintView is not null) _hintView.Visibility = show ? ViewStates.Visible : ViewStates.Gone;
        if (_infoButton is not null) _infoButton.Visibility = show ? ViewStates.Visible : ViewStates.Gone;
    }

    private void SelectionOnItemClick(object? sender, SimpleSelectionBoxItem curItem)
    {
        _itemWasSelected = true;
        ItemSelected?.Invoke(this, curItem);
        _popupDialog.Dismiss();
    }

    /// <summary>
    /// Releases the card views after the dialog was closed. The ViewHolders hold C# click closures
    /// which reference adapter and dialog; without detaching the adapter and clearing the recycled
    /// pool every opened selection box stays alive (GREF leak with each popup).
    /// </summary>
    private void ReleaseViews()
    {
        try
        {
            if (_itemAdapter is not null)
            {
                _itemAdapter.ItemClick -= SelectionOnItemClick;
                _itemAdapter.ItemLongClick -= SelectionOnItemLongClick;
            }

            if (_popupDialog.FindViewById<RecyclerView>(Resource.Id.SettingsSelectionBoxRecyclerView) is { } recyclerView)
            {
                recyclerView.SetAdapter(null);
                recyclerView.GetRecycledViewPool().Clear();
                recyclerView.SetLayoutManager(null);
                recyclerView.RemoveAllViews();
            }

            _filterButtons.Clear();
            _itemAdapter = null;
            _album = null;
            _hintView = null;
            _infoButton = null;
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private void SelectionOnItemLongClick(object? sender, SimpleSelectionBoxItem curItem)
    {
        _itemWasSelected = true; // Prevent Cancelled event
        _popupDialog.Dismiss();
        ItemLongSelected?.Invoke(this, curItem);
    }

    private void InitCardsView(SimpleSelectionBoxAlbumAdapter albumAdapter, int scrollToPosition = -1, int maxItemsPerRow = 100,
        PopUpDialogSize dialogSize = PopUpDialogSize.Small, int filterBarHeight = 0)
    {
        if (albumAdapter is null || 
            _popupDialog.FindViewById<RecyclerView>(Resource.Id.SettingsSelectionBoxRecyclerView) is not { } recyclerView)
            return;

        // Use 2 cards per row for large items, otherwise 3 (5 in landscape)
        var maxCardsPerRow = _largeItems ? 2 : (AppLayout.AppSize!.Orientation == Android.Content.Res.Orientation.Landscape ? 5 : 3);

        var popUpSize = AppLayout.AppSize!.PopUpWindowGetSize(dialogSize);
        var availableHeight = _hasHeader && dialogSize != PopUpDialogSize.SmallSquare ? (int)(popUpSize.Height * 0.8) : popUpSize.Height;
        if (filterBarHeight > 0)
            availableHeight = Math.Max(availableHeight - filterBarHeight, availableHeight / 2);
        var availableSize = new Android.Util.Size(popUpSize.Width, availableHeight);
        
        var cardSize = new CardSize(availableSize, albumAdapter.ItemCount, 3, false, 1, 1, maxCardsPerRow);

        recyclerView.HasFixedSize = true;
        recyclerView.SetItemViewCacheSize(32);

        if (_smallItems) 
            cardSize.CardHeight = (int)(cardSize.CardHeight * 0.75);

        if (_largeItems)
            cardSize.CardHeight = (int)(cardSize.CardHeight * 1.5);

        albumAdapter.CardHeight = cardSize.CardHeight;
        albumAdapter.AppMode = _styleMode;
        albumAdapter.NoImageTint = _noImageTint;

        recyclerView.SetLayoutManager(new GridLayoutManager(_context, 
            cardSize.CardsPerRow, LinearLayoutManager.Vertical, false));
        AppLayout.RecyclerViewRemoveItemDecorations(recyclerView);
        recyclerView.AddItemDecoration(new RecyclerViewMatrixItemDecoration(1));
        recyclerView.SetAdapter(albumAdapter);
        if (recyclerView.GetItemAnimator() is DefaultItemAnimator selBoxAnimator)
            selBoxAnimator.SupportsChangeAnimations = false;

        if (Build.VERSION.SdkInt >= BuildVersionCodes.Q)
        {
            recyclerView.VerticalScrollbarThumbDrawable = new ColorDrawable(AppLayout.AppStyle!.ColorAccent);
        }

        if (scrollToPosition >= 0) 
            recyclerView.ScrollToPosition(scrollToPosition);
        
        albumAdapter.Refresh();
        recyclerView.ScrollBy(0, 0);

        if (_fitAllItems)
        {
            void FitCards()
            {
                int height = recyclerView.Height - recyclerView.PaddingTop - recyclerView.PaddingBottom;
                if (height <= 0 || albumAdapter.ItemCount > 9) return;
                int rows = Math.Max(1, (int)Math.Ceiling(albumAdapter.ItemCount / (double)cardSize.CardsPerRow));
                int fitted = height / rows - 2;
                if (fitted > 0 && fitted != albumAdapter.CardHeight)
                {
                    albumAdapter.CardHeight = fitted;
                    albumAdapter.NotifyDataSetChanged();
                }
            }
            // Re-fit whenever the list area changes (e.g. filter bar appears after Hue presets were loaded)
            recyclerView.LayoutChange += (_, _) => FitCards();
            recyclerView.Post(FitCards);
        }
    }
}

public sealed class SimpleSelectionBoxItem
{
    public int ID { get; init; }
    public string Key { get; init; }
    public string Title { get; init; }
    public bool Selected { get; set; }
    public Drawable? Image { get; init; }
    public string ImageLink { get; init; }
    public string SubTitle { get; init; }
    public Color ColorBackground { get; init; }
    public AppBackgroundStyle StyleBackground { get; init; }
    public Color ColorGradient { get; init; }
    public Color ColorForeground { get; init; }
    public string FontForeground { get; init; }
    public string Category { get; set; } = string.Empty;
    public Color? FixedImageTint { get; set; }

    public SimpleSelectionBoxItem(int id, string title, string key = "", bool selected = false, 
        Drawable? image = null, string subTitle = "", string colorBackground = "", 
        string colorGradient = "", AppBackgroundStyle styleBackground = AppBackgroundStyle.singlecolor, 
        string colorForeground = "", string fontForeground = "", string imageLink = "", string category = "")
    {
        ArgumentNullException.ThrowIfNull(title);

        ID = id;
        Key = key;
        Title = title;
        Selected = selected;
        Image = image;
        SubTitle = subTitle;
        FontForeground = fontForeground;
        ImageLink = imageLink;
        StyleBackground = styleBackground;
        Category = category ?? string.Empty;

        ColorBackground = !string.IsNullOrWhiteSpace(colorBackground)
            ? Color.ParseColor(colorBackground)
            : AppLayout.AppStyle!.ColorAccentAlternativTwo;

        ColorForeground = !string.IsNullOrWhiteSpace(colorForeground)
            ? Color.ParseColor(colorForeground)
            : AppLayout.AppStyle!.ColorText;

        ColorGradient = !string.IsNullOrWhiteSpace(colorGradient)
            ? Color.ParseColor(colorGradient)
            : ColorBackground;
    }
}

public sealed class SimpleSelectionBoxAlbum
{
    private List<SimpleSelectionBoxItem> _allItems = [];
    private List<SimpleSelectionBoxItem> _listItems = [];
    private Context? _context;
    private string _filterCategory = string.Empty;

    public void Init(List<SimpleSelectionBoxItem> listItems, Context context)
    {
        ArgumentNullException.ThrowIfNull(listItems);
        ArgumentNullException.ThrowIfNull(context);

        _context = context;
        _allItems = listItems;
        ApplyFilter();
    }

    public void SetFilter(string category)
    {
        _filterCategory = category ?? string.Empty;
        ApplyFilter();
    }

    public void AddItems(IList<SimpleSelectionBoxItem> items)
    {
        _allItems.AddRange(items);
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        if (string.IsNullOrEmpty(_filterCategory))
            _listItems = _allItems;
        else
            _listItems = _allItems
                .Where(i => string.Equals(i.Category, _filterCategory, StringComparison.OrdinalIgnoreCase))
                .ToList();
    }

    public int ItemsCount => _listItems.Count;

    public SimpleSelectionBoxItem? this[int i] => 
        i >= 0 && i < _listItems.Count ? _listItems[i] : null;
}

internal sealed class SimpleSelectionBoxAlbumAdapter : RecyclerView.Adapter
{
    public event EventHandler<SimpleSelectionBoxItem>? ItemClick;
    public event EventHandler<SimpleSelectionBoxItem>? ItemLongClick;
    public bool ShowTitle { get; set; } = true;
    public bool NoImageTint { get; set; } = false;

    private readonly SimpleSelectionBoxAlbum _dataAlbum;

    public int CardHeight { get; set; } = 200;
    public AppLayout.AppModeValue AppMode { get; set; } = AppModeValue.light;

    public SimpleSelectionBoxAlbumAdapter(SimpleSelectionBoxAlbum selBoxAlbum)
    {
        ArgumentNullException.ThrowIfNull(selBoxAlbum);
        _dataAlbum = selBoxAlbum;
    }

    public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
    {
        ArgumentNullException.ThrowIfNull(parent);

        var itemView = LayoutInflater.From(parent.Context)?.Inflate(Resource.Layout.SimpleSelectionBoxCard, parent, false);
        if (itemView is null) 
            throw new InvalidOperationException("Failed to inflate view");

        return new SelectionBoxViewHolder(itemView, OnClick, OnLongClick);
    }

    public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
    {
        if (holder is not SelectionBoxViewHolder vh || _dataAlbum[position] is not { } item) 
            return;

        vh.ItemCardView.LayoutParameters!.Height = CardHeight;

        AppLayout.SetCardViewStyle(vh.ItemCardView, false, false, AG.Color.Transparent);
        AppLayout.SetBackgroundStyle(vh.ItemCardContent, AppMode, item.ColorBackground, 
            item.ColorGradient, item.StyleBackground, true, 
            new Android.Util.Size(CardHeight, CardHeight));
        
        var cardPadding = AppLayout.AppSize!.LayoutBaseSize;
        vh.ItemCardContent.SetPadding(cardPadding, cardPadding, cardPadding, cardPadding);

        ConfigureTitle(vh, item);
        ConfigureSubTitle(vh, item);
        ConfigureImage(vh, item);
    }

    private void ConfigureTitle(SelectionBoxViewHolder vh, SimpleSelectionBoxItem item)
    {
        if (!ShowTitle || string.IsNullOrEmpty(item.Title))
        {
            vh.ItemTitle.Visibility = ViewStates.Gone;
            return;
        }

        vh.ItemTitle.Visibility = ViewStates.Visible;
        vh.ItemTitle.Text = item.Title;
        vh.ItemTitle.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        vh.ItemTitle.SetMaxLines(item.Title.Length < 20 ? 1 : 3);

        var textColor = item.ColorForeground;
        var frameColor = AG.Color.Transparent;
        var typeface = TypefaceStyle.Normal;

        if (item.Selected)
        {
            typeface = TypefaceStyle.Bold;
            if (AppLayout.AppStyle!.ColorAccent != item.ColorBackground)
            {
                textColor = AppLayout.AppStyle!.ColorAccent;
                frameColor = AppLayout.AppStyle!.ColorAccent;
            }
            else
            {
                frameColor = AG.Color.Red;
            }
        }

        vh.ItemTitle.SetTypeface(vh.ItemTitle.Typeface, typeface);
        vh.ItemViewCardFrame.SetBackgroundColor(frameColor);
        AppLayout.SetTextViewStyle(vh.ItemTitle, textColor);

        if (!string.IsNullOrEmpty(item.FontForeground))
            vh.ItemTitle.Typeface = StyleData.GetTypeFace(item.FontForeground);
    }

    private void ConfigureSubTitle(SelectionBoxViewHolder vh, SimpleSelectionBoxItem item)
    {
        if (string.IsNullOrEmpty(item.SubTitle))
        {
            vh.ItemSubTitle.Visibility = ViewStates.Gone;
            return;
        }

        vh.ItemSubTitle.Visibility = ViewStates.Visible;
        vh.ItemSubTitle.Text = item.SubTitle;
        AppLayout.SetTextViewStyle(vh.ItemSubTitle, item.ColorForeground);
    }

    private void ConfigureImage(SelectionBoxViewHolder vh, SimpleSelectionBoxItem item)
    {
        // Clear any pending Glide request from a recycled view
        Glide.With(vh.ItemImageView).Clear(vh.ItemImageView);

        if (item.Image is not null)
        {
            vh.ItemImageSpace.Visibility = ViewStates.Visible;
            vh.ItemImageView.Visibility = ViewStates.Visible;

            if (NoImageTint)
            {
                // No tint - show original image colors (for floor plan previews etc.)
                vh.ItemImageView.ImageTintList = null;
            }
            else
            {
                var tintColor = item.FixedImageTint ?? (item.Selected 
                    ? AppLayout.AppStyle!.ColorAccent 
                    : item.ColorForeground);

                vh.ItemImageView.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(tintColor);
            }
            vh.ItemImageView.SetImageDrawable(item.Image);
        }
        else if (!string.IsNullOrEmpty(item.ImageLink))
        {
            vh.ItemImageSpace.Visibility = ViewStates.Visible;
            vh.ItemImageView.Visibility = ViewStates.Visible;
            vh.ItemImageView.ImageTintList = null;

            if (item.ImageLink.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                // Use Glide for all remote URLs (favicons, GIFs, etc.)
                if (item.ImageLink.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
                {
                    Glide.With(vh.ItemImageView)
                        .AsGif()
                        .Load(item.ImageLink)
                        .Into(vh.ItemImageView);
                }
                else
                {
                    Glide.With(vh.ItemImageView)
                        .Load(item.ImageLink)
                        .Into(vh.ItemImageView);
                }
            }
            else
            {
                vh.ItemImageView.SetImageURI(Android.Net.Uri.Parse(item.ImageLink));
            }
        }
        else
        {
            vh.ItemImageSpace.Visibility = ViewStates.Gone;
            vh.ItemImageView.Visibility = ViewStates.Gone;
        }
    }

    public override int ItemCount => _dataAlbum?.ItemsCount ?? 0;

    private void OnClick(View clickedView, int position)
    {
        if (ItemClick is null || _dataAlbum[position] is not { } item) 
            return;

        var animationBounce = AnimationUtils.LoadAnimation(Android.App.Application.Context, Resource.Animation.bounce_quick);
        if (animationBounce is null) return;

        clickedView.Animation?.Reset();
        clickedView.StartAnimation(animationBounce);
        animationBounce.AnimationEnd += (_, _) => ItemClick?.Invoke(this, item);
    }

    private void OnLongClick(View clickedView, int position)
    {
        if (ItemLongClick is null || _dataAlbum[position] is not { } item)
            return;

        clickedView.PerformHapticFeedback(Android.Views.FeedbackConstants.LongPress);
        ItemLongClick.Invoke(this, item);
    }

    public void Refresh() => NotifyDataSetChanged();
}

internal sealed class SelectionBoxViewHolder : RecyclerView.ViewHolder
{
    public View ItemViewCardFrame { get; }
    public CardView ItemCardView { get; }
    public View ItemCardContent { get; }
    public ImageView ItemImageView { get; }
    public View ItemImageSpace { get; }
    public TextView ItemTitle { get; }
    public TextView ItemSubTitle { get; }

    public SelectionBoxViewHolder(View itemView, Action<View, int> listener, Action<View, int> longListener) : base(itemView)
    {
        ArgumentNullException.ThrowIfNull(itemView);
        ArgumentNullException.ThrowIfNull(listener);

        ItemViewCardFrame = itemView.FindViewById<View>(Resource.Id.constraintLayoutSelectionBoxCardMain) 
            ?? throw new InvalidOperationException("ItemViewCardFrame not found");
        ItemCardView = itemView.FindViewById<CardView>(Resource.Id.SettingsSelectionBoxCardCardView) 
            ?? throw new InvalidOperationException("ItemCardView not found");
        ItemCardContent = itemView.FindViewById<View>(Resource.Id.linearLayoutSelectionBoxCardContent) 
            ?? throw new InvalidOperationException("ItemCardContent not found");
        ItemImageView = itemView.FindViewById<ImageView>(Resource.Id.SettingsSelectionBoxCardImageView) 
            ?? throw new InvalidOperationException("ItemImageView not found");
        ItemImageSpace = itemView.FindViewById<View>(Resource.Id.SettingsSelectionBoxCardSpace) 
            ?? throw new InvalidOperationException("ItemImageSpace not found");
        ItemTitle = itemView.FindViewById<TextView>(Resource.Id.SettingsSelectionBoxCardTextView) 
            ?? throw new InvalidOperationException("ItemTitle not found");
        ItemSubTitle = itemView.FindViewById<TextView>(Resource.Id.SettingsSelectionBoxCardSubTextView) 
            ?? throw new InvalidOperationException("ItemSubTitle not found");

        itemView.Click += (_, _) => listener(itemView, AbsoluteAdapterPosition);
        itemView.LongClick += (_, _) => longListener(itemView, AbsoluteAdapterPosition);
    }
}