using Android.Content.Res;
using Android.Util;
using Android.Views;
using AndroidX.CardView.Widget;
using AndroidX.RecyclerView.Widget;
using Launcher21.Models.Devices;
using Color = Android.Graphics.Color;
using DeviceAlbumAdapter = Launcher21.Models.Devices.DeviceAlbumAdapter;

namespace Launcher21
{
    public sealed partial class DevicesOverview
    {
        // Lightweight click listener used for recycled status-tile rows. Using
        // SetOnClickListener (instead of the Click event) lets us atomically
        // replace the handler on a reused row without accumulating delegates.
        private sealed class RowClickListener : Java.Lang.Object, View.IOnClickListener
        {
            private readonly Action _action;
            public RowClickListener(Action action) { _action = action; }
            public void OnClick(View? v) { try { _action(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); } }
        }

        // ─── RecyclerView adapter for status tile rows ────────────────────

        private sealed class StatusTileRowData
        {
            public string Key       { get; init; } = "";
            public string Value     { get; init; } = "";
            public string Label     { get; init; } = "";
            public string ColorTag  { get; init; } = "ColorForeground";
            public int    IconRes   { get; init; }
            public Color  TintColor { get; init; }
            public Action? OnClick  { get; init; }
        }

        private sealed class StatusTileRowAdapter : RecyclerView.Adapter
        {
            private List<StatusTileRowData> _rows = new();
            private readonly Android.Content.Context _ctx;

            // Sizing/styling — updated via SetStyle before each DiffAndNotify
            public int     IconSize      { get; set; }
            public int     RowPad        { get; set; }
            public int     IconMarginEnd { get; set; }
            public int     ColGap        { get; set; }
            public int     FontMinPx     { get; set; }
            public int     FontMaxPx     { get; set; }
            public Color   TextColor     { get; set; }
            public Android.Graphics.Typeface? Font { get; set; }

            // Tracks the last applied auto-size configuration so we don't re-run the
            // expensive SetAutoSizeTextTypeUniformWithConfiguration call on every rebind
            // (it triggers multiple internal text measure passes per TextView and was the
            // dominant cause of "Choreographer Skipped frames" in the status tile).
            private int _appliedFontMinPx = -1;
            private int _appliedFontMaxPx = -1;

            public StatusTileRowAdapter(Android.Content.Context ctx) { _ctx = ctx; }

            public override int ItemCount => _rows.Count;

            /// <summary>
            /// Replace the dataset and notify only changed positions.
            /// Returns the worst severity across all rows (0=ok, 2=tocheck, 3=warning).
            /// </summary>
            public int DiffAndNotify(List<StatusTileRowData> newRows)
            {
                int worstSeverity = 0;
                foreach (var r in newRows)
                {
                    int s = r.ColorTag switch { "ColorAlert" => 3, "ColorWarning" => 2, _ => 0 };
                    if (s > worstSeverity) worstSeverity = s;
                }

                var oldRows = _rows;
                _rows = newRows;

                var diffResult = DiffUtil.CalculateDiff(new RowDiffCallback(oldRows, newRows));
                diffResult.DispatchUpdatesTo(this);

                return worstSeverity;
            }

            private static bool RowEquals(StatusTileRowData a, StatusTileRowData b)
            {
                return a.Key == b.Key
                    && a.Value == b.Value
                    && a.Label == b.Label
                    && a.ColorTag == b.ColorTag
                    && a.IconRes == b.IconRes
                    && a.TintColor.ToArgb() == b.TintColor.ToArgb()
                    && (a.OnClick == null) == (b.OnClick == null);
            }

            private sealed class RowDiffCallback : DiffUtil.Callback
            {
                private readonly List<StatusTileRowData> _old;
                private readonly List<StatusTileRowData> _new;

                public RowDiffCallback(List<StatusTileRowData> oldList, List<StatusTileRowData> newList)
                {
                    _old = oldList;
                    _new = newList;
                }

                public override int OldListSize => _old.Count;
                public override int NewListSize => _new.Count;

                public override bool AreItemsTheSame(int oldItemPosition, int newItemPosition)
                    => _old[oldItemPosition].Key == _new[newItemPosition].Key;

                public override bool AreContentsTheSame(int oldItemPosition, int newItemPosition)
                    => RowEquals(_old[oldItemPosition], _new[newItemPosition]);
            }

            public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
            {
                var row = (LinearLayout)Android.Views.LayoutInflater.From(_ctx)!
                    .Inflate(Resource.Layout.DevicesStatusTileRow, parent, false)!;
                return new RowHolder(row);
            }

            public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
            {
                if (holder is not RowHolder h) return;
                var d = _rows[position];

                h.Row.SetPadding(0, RowPad, 0, RowPad);
                if (h.Row.LayoutParameters is ViewGroup.LayoutParams lp && lp.Height != IconSize)
                {
                    lp.Height = IconSize;
                    h.Row.LayoutParameters = lp;
                }

                h.Icon.SetImageResource(d.IconRes);
                bool isWarningOrAlert = d.ColorTag is "ColorWarning" or "ColorAlert";
                Color iconTint = isWarningOrAlert ? d.TintColor : TextColor;
                h.Icon.ImageTintList = ColorStateList.ValueOf(iconTint);
                h.Icon.Tag = isWarningOrAlert ? d.ColorTag : "ColorForeground";
                if (h.Icon.LayoutParameters is LinearLayout.LayoutParams iconLp)
                {
                    iconLp.MarginEnd = IconMarginEnd;
                    h.Icon.LayoutParameters = iconLp;
                }

                if (h.Value.Text != d.Value) h.Value.Text = d.Value;
                h.Value.SetTextColor(TextColor);
                h.Value.Tag = "ColorForeground";
                h.Value.Typeface = Font;
                if (h.Value.LayoutParameters is LinearLayout.LayoutParams valueLp)
                {
                    valueLp.MarginEnd = ColGap;
                    h.Value.LayoutParameters = valueLp;
                }

                bool autoSizeChanged = _appliedFontMinPx != FontMinPx || _appliedFontMaxPx != FontMaxPx;
                if (autoSizeChanged)
                {
                    h.Value.SetAutoSizeTextTypeUniformWithConfiguration(FontMinPx, FontMaxPx, 1, (int)Android.Util.ComplexUnitType.Px);
                }

                if (h.Label.Text != d.Label) h.Label.Text = d.Label;
                h.Label.SetTextColor(TextColor);
                h.Label.Typeface = Font;
                if (autoSizeChanged)
                {
                    h.Label.SetAutoSizeTextTypeUniformWithConfiguration(FontMinPx, FontMaxPx, 1, (int)Android.Util.ComplexUnitType.Px);
                    _appliedFontMinPx = FontMinPx;
                    _appliedFontMaxPx = FontMaxPx;
                }

                if (d.OnClick != null)
                {
                    h.Row.Clickable = true;
                    h.Row.SetBackgroundResource(Android.Resource.Drawable.ListSelectorBackground);
                    h.Row.SetOnClickListener(new RowClickListener(d.OnClick));
                }
                else
                {
                    h.Row.SetOnClickListener(null);
                    h.Row.Clickable = false;
                    h.Row.SetBackgroundResource(0);
                }
            }

            private sealed class RowHolder : RecyclerView.ViewHolder
            {
                public LinearLayout Row   { get; }
                public ImageView    Icon  { get; }
                public TextView     Value { get; }
                public TextView     Label { get; }

                public RowHolder(LinearLayout row) : base(row)
                {
                    Row   = row;
                    Icon  = row.FindViewById<ImageView>(Resource.Id.imageViewStatusTileRowIcon)!;
                    Value = row.FindViewById<TextView>(Resource.Id.textViewStatusTileRowValue)!;
                    Label = row.FindViewById<TextView>(Resource.Id.textViewStatusTileRowLabel)!;
                }
            }
        }

        // ─── Status Tile Fields ───────────────────────────────────────────

        private FrameLayout? _statusTileCardView;
        private LinearLayout? _statusTileOuterLayout;
        private RecyclerView? _statusTileRecyclerView;
        private StatusTileRowAdapter? _statusTileAdapter;
        private TextView? _statusTileTitle;
        private View? _statusTileDivider;
        private ImageButton? _statusTileSettingsBtn;
        private ImageButton? _statusTileCollapseBtn;
        private StatusTileConfig? _statusTileConfig;
        private readonly Dictionary<string, (string value, string label)> _statusTileTextCache = new();
        private View? _ampelDotOk;
        private View? _ampelDotWarning;
        private View? _ampelDotAlert;
        private bool _isStatusTileConfigDialogOpen;
        private EventHandler? _statusTileSettingsBtnHandler;

        // Tracks the AppMode (light/dark) the tile was last built for. The status tile is
        // tagged "noautostyle" because AppLayoutApply would otherwise destroy its custom
        // styling — but that also means a runtime light/dark switch does NOT re-color it.
        // We compare against this on every SetVisibleToUser to detect a mode change and
        // rebuild the tile so its colors match the current AppStyle again.
        private AppLayout.AppModeValue? _statusTileBuiltForMode;

        // ─── Status Tile Methods ──────────────────────────────────────────

        private static void ResizeSquareView(View? v, int size)
        {
            if (v?.LayoutParameters is not { } lp) return;
            lp.Width = size;
            lp.Height = size;
            v.RequestLayout();
        }

        private static void StyleAmpelDot(View? dot, Color color)
        {
            if (dot == null) return;
            var shape = new Android.Graphics.Drawables.GradientDrawable();
            shape.SetShape(Android.Graphics.Drawables.ShapeType.Oval);
            shape.SetColor(color);
            dot.Background = shape;
            dot.Alpha = 0.25f;
        }

        private void UpdateAmpel(int worstSeverity)
        {
            // Active dot = full opacity (1f), inactive = dimmed (0.25f)
            if (_ampelDotOk != null)
                _ampelDotOk.Alpha      = worstSeverity == 0 ? 1f : 0.25f;
            if (_ampelDotWarning != null)
                _ampelDotWarning.Alpha = worstSeverity is 1 or 2 ? 1f : 0.25f;
            if (_ampelDotAlert != null)
                _ampelDotAlert.Alpha   = worstSeverity == 3 ? 1f : 0.25f;
        }

        private void CreateStatusTile()
        {
            if (_view is not AndroidX.ConstraintLayout.Widget.ConstraintLayout root || Context == null) return;

            _statusTileConfig = LoadStatusTileConfig();

            // The CardView is always in the layout (included via XML); find it once.
            _statusTileCardView = root.FindViewById<FrameLayout>(Resource.Id.cardViewStatusTile);
            if (_statusTileCardView == null) return;

            // Clear the "noautostyle" guard so SetCardViewStyle/AppLayoutApply below
            // can re-apply the current mode's colors (the tag is re-set after styling).
            _statusTileCardView.Tag = null;

            if (_statusTileConfig is not { Enabled: true })
            {
                _statusTileCardView.Visibility = ViewStates.Gone;
                return;
            }

            // Find child views inside the CardView
            _statusTileOuterLayout = _statusTileCardView.FindViewById<LinearLayout>(Resource.Id.linearLayoutStatusTileOuter);
            _statusTileTitle = _statusTileCardView.FindViewById<TextView>(Resource.Id.textViewDevicesStatusTileTitle);
            _statusTileDivider = _statusTileCardView.FindViewById<View>(Resource.Id.viewStatusTileDivider);
            // Promote the shadowed RoundRectView wrapper to a hardware layer so its
            // expensive shadow drawing (visible in the log as "dispatchDraw: sajjad1")
            // is cached as a bitmap on the GPU and only re-rendered when the layer is
            // actually invalidated — not on every child invalidate triggered by a
            // status row update. This was the dominant cause of the remaining
            // "Choreographer Skipped frames" warnings.
            var roundRectStatusTile = _statusTileCardView.FindViewById<View>(Resource.Id.roundRectStatusTile);
            if (roundRectStatusTile != null)
            {
                roundRectStatusTile.SetLayerType(LayerType.Hardware, null);
            }

            _statusTileRecyclerView = _statusTileCardView.FindViewById<RecyclerView>(Resource.Id.recyclerViewStatusTileContent);

            // Set up RecyclerView with a LinearLayoutManager (vertical, no scrolling — tile wraps content)
            if (_statusTileRecyclerView != null)
            {
                _statusTileRecyclerView.SetLayoutManager(new LinearLayoutManager(Context));
                _statusTileAdapter = new StatusTileRowAdapter(Context);
                _statusTileRecyclerView.SetAdapter(_statusTileAdapter);
                // Disable the default item animator to avoid flicker on partial updates
                _statusTileRecyclerView.SetItemAnimator(null);
                // Pre-warm the recycled view pool so additional rows after a poll cycle
                // can be drawn from the pool instead of inflating the row layout from XML
                // on the UI thread (inflating during a refresh tick contributed to
                // "Choreographer Skipped frames" warnings).
                _statusTileRecyclerView.GetRecycledViewPool().SetMaxRecycledViews(0, 16);
            }

            // Apply responsive sizing from LayoutBaseSize
            int bs = AppLayout.AppSize?.LayoutBaseSize ?? (int)(16 * Context.Resources!.DisplayMetrics!.Density);

            // Set header height to 2 × LayoutBaseSize
            var header = _statusTileCardView.FindViewById<AndroidX.ConstraintLayout.Widget.ConstraintLayout>(Resource.Id.constraintLayoutStatusTileHeader);
            if (header?.LayoutParameters is { } hlp)
            {
                hlp.Height = bs * 3;
                header.LayoutParameters = hlp;
            }

            // Apply AppLayout styling (CardColorBackground, CardCorners, neo-style, fonts)
            if (roundRectStatusTile is NeoRectView statusTileShape && AppLayout.AppStyle is not null)
            {
                AppLayout.SetNeoShapeStyle(statusTileShape, AppLayout.AppStyle.CardColorBackground);
                if (statusTileShape.LayoutParameters is ViewGroup.MarginLayoutParams shapeParams)
                {
                    shapeParams.SetMargins(0, 0, 0, 0);
                    statusTileShape.LayoutParameters = shapeParams;
                }
            }
            // Prevent AppLayoutApply traversals from re-running SetNeoShapeStyle on the
            // inner NeoRectView using its measured height, which
            // would progressively increase padding and push content rows out of the clip region.
            _statusTileCardView.Tag = "noautostyle";
            AppLayout.AppLayoutApply(_statusTileCardView);

            // Stable inner padding using LayoutBaseSize as reference (not MeasuredHeight),
            // matching the CalculateNeoPadding formula without the wrap_content feedback loop.
            int tilePadding = AppLayout.CalculateNeoPadding(bs);
            _statusTileOuterLayout?.SetPadding(tilePadding, tilePadding, tilePadding, tilePadding);

            // Style header title with accent color (Tag="ColorAccent" in XML handles AppLayoutApply)
            var style = AppLayout.AppStyle;
            var textColor = style?.ColorText ?? Color.White;

            // Style divider with subtle text color
            if (_statusTileDivider != null)
            {
                _statusTileDivider.SetBackgroundColor(Color.Argb(40, textColor.R, textColor.G, textColor.B));
            }

            // Find the collapse button and wire up collapse/expand toggle
            _statusTileCollapseBtn = _statusTileCardView.FindViewById<ImageButton>(Resource.Id.imageButtonDevicesStatusTileCollapse);
            if (_statusTileCollapseBtn != null)
            {
                int collapseSize = Math.Max(bs * 2, 20);
                ResizeSquareView(_statusTileCollapseBtn, collapseSize);
                _statusTileCollapseBtn.Click += OnStatusTileCollapseClick;
                ApplyStatusTileCollapsedState();
            }

            // Title is also clickable and toggles collapse/expand (in addition to the chevron button)
            if (_statusTileTitle != null)
            {
                _statusTileTitle.Clickable = true;
                _statusTileTitle.Click -= OnStatusTileCollapseClick;
                _statusTileTitle.Click += OnStatusTileCollapseClick;
                _statusTileTitle.LongClickable = true;
                _statusTileTitle.LongClick -= OnStatusTileTitleLongClick;
                _statusTileTitle.LongClick += OnStatusTileTitleLongClick;
            }

            // Find the settings button from the overlay ConstraintLayout inside the CardView
            _statusTileSettingsBtn = _statusTileCardView.FindViewById<ImageButton>(Resource.Id.imageButtonDevicesStatusTileSettings);

            // Find and style the Ampel dots
            _ampelDotOk      = _statusTileCardView.FindViewById<View>(Resource.Id.viewAmpelOk);
            _ampelDotWarning = _statusTileCardView.FindViewById<View>(Resource.Id.viewAmpelWarning);
            _ampelDotAlert   = _statusTileCardView.FindViewById<View>(Resource.Id.viewAmpelAlert);
            StyleAmpelDot(_ampelDotOk,      style?.ColorOk      ?? Color.ParseColor("#00B050"));
            StyleAmpelDot(_ampelDotWarning, style?.ColorWarning ?? Color.ParseColor("#F0980D"));
            StyleAmpelDot(_ampelDotAlert,   style?.ColorAlert   ?? Color.ParseColor("#C00000"));
            int dotSize = Math.Max((int)(bs * 1.5), 5);
            ResizeSquareView(_ampelDotOk, dotSize);
            ResizeSquareView(_ampelDotWarning, dotSize);
            ResizeSquareView(_ampelDotAlert, dotSize);
            if (_statusTileSettingsBtn != null)
            {
                _statusTileSettingsBtn.ImageTintList = ColorStateList.ValueOf(textColor);
                _statusTileSettingsBtn.Visibility = (_storage?.Get(Settings.LocationOverviewOptions.KeyShowConfigButton, true) ?? true)
                    ? ViewStates.Visible : ViewStates.Gone;
                ResizeSquareView(_statusTileSettingsBtn, bs * 2);

                // Remove previous handler before adding a new one to avoid accumulation on rebuild
                if (_statusTileSettingsBtnHandler != null)
                    _statusTileSettingsBtn.Click -= _statusTileSettingsBtnHandler;

                _statusTileSettingsBtnHandler = (s, e) =>
                {
                    if (_storage == null || Activity == null || _isStatusTileConfigDialogOpen) return;
                    _isStatusTileConfigDialogOpen = true;
                    var dialog = new DevicesStatusTileConfigDialog(Activity, _storage);
                    dialog.Closed += (_, _) => _isStatusTileConfigDialogOpen = false;
                    dialog.ConfigChanged += (_, _) => RebuildStatusTile();
                    dialog.ShowDialog();
                };
                _statusTileSettingsBtn.Click += _statusTileSettingsBtnHandler;
            }

            // Determine tile width fraction based on device type and orientation
            bool isTablet = AppLayout.AppSize?.IsTablet ?? false;
            bool isLandscape = AppLayout.AppSize?.Orientation == Android.Content.Res.Orientation.Landscape;
            float widthFraction = (isTablet, isLandscape) switch
            {
                (true, false)  => 1f / 3f,  // Tablet Portrait:  1/3
                (true, true)   => 1f / 5f,  // Tablet Landscape: 1/5
                (false, false) => 1f / 2f,  // Phone Portrait:   1/2
                (false, true)  => 1f / 3f,  // Phone Landscape:  1/3
            };

            // Update ConstraintLayout params on the already-present CardView
            var clp = new AndroidX.ConstraintLayout.Widget.ConstraintLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent);
            clp.MatchConstraintPercentWidth = widthFraction;
            clp.Width = AndroidX.ConstraintLayout.Widget.ConstraintLayout.LayoutParams.MatchConstraint;

            // Use module margins from parent page
            var moduleMargin = _parentPage is not null
                ? new ModuleLayout().GetModuleMargins(_parentPage.PageStyle, _parentPage.PageModuleNum)
                : new ModuleMargin(
                    (int)(10 * Context.Resources!.DisplayMetrics!.Density),
                    (int)(10 * Context.Resources!.DisplayMetrics!.Density),
                    (int)(10 * Context.Resources!.DisplayMetrics!.Density),
                    (int)(10 * Context.Resources!.DisplayMetrics!.Density));

            switch (_statusTileConfig.Position)
            {
                case StatusTilePosition.TopLeft:
                    clp.TopToTop = AndroidX.ConstraintLayout.Widget.ConstraintLayout.LayoutParams.ParentId;
                    clp.StartToStart = AndroidX.ConstraintLayout.Widget.ConstraintLayout.LayoutParams.ParentId;
                    clp.TopMargin = moduleMargin.Top;
                    clp.MarginStart = moduleMargin.Left;
                    break;
                case StatusTilePosition.TopRight:
                    clp.TopToTop = AndroidX.ConstraintLayout.Widget.ConstraintLayout.LayoutParams.ParentId;
                    clp.EndToEnd = AndroidX.ConstraintLayout.Widget.ConstraintLayout.LayoutParams.ParentId;
                    clp.TopMargin = moduleMargin.Top;
                    clp.MarginEnd = moduleMargin.Right;
                    break;
                case StatusTilePosition.BottomLeft:
                    clp.BottomToBottom = AndroidX.ConstraintLayout.Widget.ConstraintLayout.LayoutParams.ParentId;
                    clp.StartToStart = AndroidX.ConstraintLayout.Widget.ConstraintLayout.LayoutParams.ParentId;
                    clp.BottomMargin = moduleMargin.Bottom;
                    clp.MarginStart = moduleMargin.Left;
                    break;
                case StatusTilePosition.BottomRight:
                    clp.BottomToBottom = AndroidX.ConstraintLayout.Widget.ConstraintLayout.LayoutParams.ParentId;
                    clp.EndToEnd = AndroidX.ConstraintLayout.Widget.ConstraintLayout.LayoutParams.ParentId;
                    clp.BottomMargin = moduleMargin.Bottom;
                    clp.MarginEnd = moduleMargin.Right;
                    break;
            }

            // Apply updated constraints and make the tile visible
            _statusTileCardView.LayoutParameters = clp;
            _statusTileCardView.Visibility = ViewStates.Visible;
            UpdateEmptyHint();

            // For bottom positions, reverse child order so the tile visually expands upward
            if (_statusTileOuterLayout != null &&
                (_statusTileConfig.Position == StatusTilePosition.BottomLeft ||
                 _statusTileConfig.Position == StatusTilePosition.BottomRight))
            {
                var children = new List<View>();
                for (int i = 0; i < _statusTileOuterLayout.ChildCount; i++)
                {
                    var child = _statusTileOuterLayout.GetChildAt(i);
                    if (child != null) children.Add(child);
                }
                _statusTileOuterLayout.RemoveAllViews();
                for (int i = children.Count - 1; i >= 0; i--)
                {
                    _statusTileOuterLayout.AddView(children[i]);
                }
            }

            _statusTileCardView.BringToFront();
            // Keep Z-order above RecyclerView siblings; OutlineProvider=null prevents the
            // CardView outline from generating a hardware shadow border over the RoundRectView.
            _statusTileCardView.TranslationZ = 2f;
            _statusTileCardView.OutlineProvider = null;

            // Remember which app mode (light/dark) this tile was built for, so a later
            // SetVisibleToUser can detect a runtime mode switch and trigger a rebuild.
            _statusTileBuiltForMode = AppLayout.AppModeCurrent;

            // Initial data fill
            RefreshStatusTileData();
        }

        private async void OnStatusTileTitleLongClick(object? sender, View.LongClickEventArgs e)
        {
            e.Handled = true;
            try
            {
                if (Context is not { } ctx) return;
                var id = await Launcher21.Settings.DiscoveryLocationAssignment.SelectLocationAsync(ctx, ctx.GetString(Resource.String.LocationSelect));
                if (id is not null)
                    Launcher21.Models.Devices.DeviceLocations.SetActive(id);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void OnStatusTileCollapseClick(object? sender, EventArgs e)
        {
            if (_statusTileConfig == null) return;

            _statusTileConfig.Collapsed = !_statusTileConfig.Collapsed;
            ApplyStatusTileCollapsedState();
            SaveStatusTileCollapsed(_statusTileConfig.Collapsed);

            // Force a full content redraw on every collapse/expand so stale or missing
            // rows are always corrected when the user interacts with the tile.
            if (!_statusTileConfig.Collapsed)
            {
                RequestStatusTileRefresh();
            }
        }

        private void ApplyStatusTileCollapsedState()
        {
            bool collapsed = _statusTileConfig?.Collapsed ?? false;

            if (_statusTileRecyclerView != null)
                _statusTileRecyclerView.Visibility = collapsed ? ViewStates.Gone : ViewStates.Visible;
            if (_statusTileDivider != null)
                _statusTileDivider.Visibility = collapsed ? ViewStates.Gone : ViewStates.Visible;
            if (_statusTileCollapseBtn != null)
            {
                bool expandsUpward = _statusTileConfig?.Position is StatusTilePosition.BottomLeft or StatusTilePosition.BottomRight;
                // Chevron points to where the content will appear when toggled.
                // Collapsed + expandsUpward → ChevronUp (will expand up), else ChevronDown.
                // Expanded + expandsUpward → ChevronDown (will collapse down), else ChevronUp.
                int icon = collapsed
                    ? (expandsUpward ? Resource.Drawable.FABChevronUp : Resource.Drawable.FABChevronDown)
                    : (expandsUpward ? Resource.Drawable.FABChevronDown : Resource.Drawable.FABChevronUp);
                _statusTileCollapseBtn.SetImageResource(icon);
            }
        }

        private void SaveStatusTileCollapsed(bool collapsed)
        {
            try
            {
                _storage?.Put("StatusTile_Collapsed", collapsed.ToString());
            }
            catch (Exception ex)
            {
                Log.Error("DevicesOverview", $"SaveStatusTileCollapsed failed: {ex}");
            }
        }

        // ─── Refresh coalescing ───────────────────────────────────────
        // RefreshStatusTileData was previously called from 5+ sources
        // (5s timer, PollCycleCompleted, ItemUpdated, ItemsBulkUpdated,
        // visibility) and could fire 3× within 240 ms, each time tearing
        // down and rebuilding all rows. That triggered a requestLayout()
        // storm which surfaced as a 3 s performTraversals frame
        // (see UiWatchdog "Slow looper message … FrameDisplayEventReceiver").
        //
        // RequestStatusTileRefresh() coalesces all callers into at most one
        // refresh per UI frame: if a refresh is already pending, additional
        // requests are dropped. The pending flag is reset inside the posted
        // runnable, just before RefreshStatusTileData runs, so any request
        // arriving while the refresh executes still queues the next one.
        private int _statusTileRefreshPending; // 0 = idle, 1 = posted
        private Android.OS.Handler? _statusTileRefreshHandler;

        internal void RequestStatusTileRefresh()
        {
            if (_statusTileAdapter == null || _statusTileConfig == null) return;
            if (System.Threading.Interlocked.Exchange(ref _statusTileRefreshPending, 1) == 1)
                return; // already posted, coalesce

            try
            {
                _statusTileRefreshHandler ??= new Android.OS.Handler(Android.OS.Looper.MainLooper!);
                _statusTileRefreshHandler.Post(() =>
                {
                    System.Threading.Interlocked.Exchange(ref _statusTileRefreshPending, 0);
                    try { RefreshStatusTileData(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
            catch (Exception)
            {
                System.Threading.Interlocked.Exchange(ref _statusTileRefreshPending, 0);
            }
        }

        private void RefreshStatusTileData()
        {
            if (_statusTileAdapter == null || _statusTileConfig == null || Context == null) return;

            // Detect light/dark mode change → rebuild the whole tile
            if (_statusTileBuiltForMode.HasValue
                && _statusTileBuiltForMode.Value != AppLayout.AppModeCurrent)
            {
                _statusTileRefreshHandler ??= new Android.OS.Handler(Android.OS.Looper.MainLooper!);
                _statusTileRefreshHandler.Post(() =>
                {
                    try { RebuildStatusTile(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
                return;
            }

            var adapter = _statusTileAdapter;
            var config  = _statusTileConfig;
            var ctx     = Context;

            // ── Step 1: compute rows on a background thread ──────────────────
            System.Threading.Tasks.Task.Run(() =>
            {
                if (adapter == null || config == null || ctx == null) return;
                if (!ReferenceEquals(adapter, _statusTileAdapter)) return;

                try
                {
                    var devices      = DataPoolDevices.GetDevices();
                    var enabledItems = config.Items.Where(i => i.Enabled).ToList();
                    float density    = ctx.Resources!.DisplayMetrics!.Density;
                    int bs           = AppLayout.AppSize?.LayoutBaseSize ?? (int)(16 * density);

                    var style     = AppLayout.AppStyle;
                    var textColor = style?.ColorText ?? Color.White;
                    var font      = style?.FontTypeFace;

                    int iconSize      = Math.Max(bs * 2, 12);
                    int rowPad        = Math.Max(bs / 6, 1);
                    int iconMarginEnd = Math.Max(bs / 3, 2);
                    int colGap        = Math.Max(bs / 4, 1);
                    int fontMinPx     = Math.Max(bs / 3, 4);
                    int fontMaxPx     = Math.Max(bs * 2, 8);

                    var newRows = new List<StatusTileRowData>(enabledItems.Count);

                    foreach (var item in enabledItems)
                    {
                        var parts = GetStatusItemParts(item, devices);

                        if (item.Key.StartsWith("sensor:"))
                        {
                            if (parts.HasValue)
                                _statusTileTextCache[item.Key] = parts.Value;
                            else if (_statusTileTextCache.TryGetValue(item.Key, out var cached))
                                parts = cached;
                        }

                        if (!parts.HasValue) continue;

                        var (itemValue, itemLabel) = parts.Value;
                        var (iconRes, tintColor)   = GetStatusItemDecoration(item.Key,
                            item.Key.StartsWith("sensor:") ? itemValue : null);
                        string colorTag = GetStatusItemColorTag(item.Key);

                        Action? onClick = StatusTileConfig.DefaultKeys.Contains(item.Key)
                            ? () => ShowStatusItemDetails(item, devices)
                            : null;

                        newRows.Add(new StatusTileRowData
                        {
                            Key       = item.Key,
                            Value     = itemValue,
                            Label     = itemLabel,
                            ColorTag  = colorTag,
                            IconRes   = iconRes,
                            TintColor = tintColor,
                            OnClick   = onClick,
                        });
                    }

                    // ── Step 2: push to UI thread ─────────────────────────────
                    _statusTileRefreshHandler ??= new Android.OS.Handler(Android.OS.Looper.MainLooper!);
                    _statusTileRefreshHandler.Post(() =>
                    {
                        if (!ReferenceEquals(adapter, _statusTileAdapter)) return;
                        try
                        {
                            adapter.IconSize      = iconSize;
                            adapter.RowPad        = rowPad;
                            adapter.IconMarginEnd = iconMarginEnd;
                            adapter.ColGap        = colGap;
                            adapter.FontMinPx     = fontMinPx;
                            adapter.FontMaxPx     = fontMaxPx;
                            adapter.TextColor     = textColor;
                            adapter.Font          = font;

                            adapter.DiffAndNotify(newRows);

                            // Update title + Ampel
                            if (_statusTileTitle != null)
                            {
                                _statusTileTitle.Tag = "ColorForeground";
                                _statusTileTitle.SetTextColor(style?.ColorText ?? Color.White);
                            }
                            int worstSeverity = 0;
                            foreach (var r in newRows)
                            {
                                int s = r.ColorTag switch { "ColorAlert" => 3, "ColorWarning" => 2, _ => 0 };
                                if (s > worstSeverity) worstSeverity = s;
                            }
                            UpdateAmpel(worstSeverity);

                            bool hasContent = newRows.Count > 0;
                            if (_statusTileDivider != null)
                                _statusTileDivider.Visibility = hasContent ? ViewStates.Visible : ViewStates.Gone;
                            if (_statusTileRecyclerView != null)
                                _statusTileRecyclerView.Visibility = hasContent ? ViewStates.Visible : ViewStates.Gone;
                            if (_statusTileCardView != null)
                                _statusTileCardView.Visibility = ViewStates.Visible;

                            ApplyStatusTileCollapsedState();
                        }
                        catch (Exception ex)
                        {
                            Log.Error("DevicesOverview", $"RefreshStatusTileData UI failed: {ex}");
                            if (_statusTileCardView != null)
                                _statusTileCardView.Visibility = ViewStates.Visible;
                        }
                    });
                }
                catch (Exception ex)
                {
                    Log.Error("DevicesOverview", $"RefreshStatusTileData BG failed: {ex}");
                }
            });
        }

        /// <summary>Battery sensors are listed under battery alarms when that row is enabled, not again under warnings.</summary>
        private bool IsShownAsBatteryAlarm(SensorItem sensor) =>
            sensor.Type == global::Launcher21.Models.Devices.SensorTypes.Battery
            && _statusTileConfig?.Items.Any(i => i.Enabled && i.Key == "BatteryAlarms") == true;

        private (string value, string label)? GetStatusItemParts(StatusTileItem item, List<DeviceItem> devices)
        {
            if (Context == null) return null;

            switch (item.Key)
            {
                case "OpenWindows":
                {
                    int count = devices.Where(d => d.IsOnline && !d.ExcludeFromStatusTile).SelectMany(d => d.Sensors ?? [])
                        .Where(s => !s.ExcludeFromStatusTile && s.Type is "Opening" or "Door" or "Window" or "DoorWindow" && s.IsWarningActive)
                        .Count();
                    if (count == 0) return null;
                    return (count.ToString(), Context.Resources?.GetString(Resource.String.StatusTileLabelWindows) ?? "Windows/Doors");
                }
                case "Motion":
                {
                    int count = devices.Where(d => d.IsOnline && !d.ExcludeFromStatusTile).SelectMany(d => d.Sensors ?? [])
                        .Where(s => !s.ExcludeFromStatusTile && s.Type is "Motion" or "Presence" && s.IsWarningActive)
                        .Count();
                    if (count == 0) return null;
                    return (count.ToString(), Context.Resources?.GetString(Resource.String.StatusTileLabelMotion) ?? "Bewegung");
                }
                case "Alarms":
                {
                    int count = devices.Where(d => d.IsOnline && !d.ExcludeFromStatusTile).SelectMany(d => d.Sensors ?? [])
                        .Where(s => !s.ExcludeFromStatusTile && s.Type is "Flood" or "Smoke" or "Tampering" && s.IsWarningActive)
                        .Count();
                    if (count == 0) return null;
                    string label = count == 1
                        ? Context.Resources?.GetString(Resource.String.StatusTileLabelAlarm) ?? "Alarm"
                        : Context.Resources?.GetString(Resource.String.StatusTileLabelAlarms) ?? "Alarme";
                    return (count.ToString(), label);
                }
                case "SensorWarnings":
                {
                    var activeSensors = devices.Where(d => d.IsOnline && !d.ExcludeFromStatusTile).SelectMany(d => d.Sensors ?? [])
                        .Where(s => !s.ExcludeFromStatusTile
                            && s.IsWarningActive
                            && !IsShownAsBatteryAlarm(s)
                            && s.Type is not ("Flood" or "Smoke" or "Tampering" or "Motion" or "Presence"
                                or "Opening" or "Door" or "Window" or "DoorWindow"))
                        .ToList();
                    int count = activeSensors.Count;
                    if (count == 0) return null;
                    bool hasAlert = activeSensors.Any(s => s.WarningLevel == SensorWarningLevel.Alert);
                    string label = hasAlert
                        ? (count == 1
                            ? Context.Resources?.GetString(Resource.String.StatusTileLabelSensorAlarm) ?? "Alarm"
                            : Context.Resources?.GetString(Resource.String.StatusTileLabelSensorAlarms) ?? "Alarme")
                        : (count == 1
                            ? Context.Resources?.GetString(Resource.String.StatusTileLabelSensorWarning) ?? "Warnung"
                            : Context.Resources?.GetString(Resource.String.StatusTileLabelSensorWarnings) ?? "Warnungen");
                    return (count.ToString(), label);
                }
                case "BatteryAlarms":
                {
                    int count = devices
                        .Where(d => d.IsOnline && !d.ExcludeFromStatusTile && d.Sensors?.Any(s => !s.ExcludeFromStatusTile && s.Type == global::Launcher21.Models.Devices.SensorTypes.Battery &&
                            double.TryParse(s.Value, System.Globalization.NumberStyles.Any,
                                System.Globalization.CultureInfo.InvariantCulture, out double pct) && pct <= 20) == true)
                        .Count();
                    if (count == 0) return null;
                    return (count.ToString(), Context.Resources?.GetString(Resource.String.StatusTileLabelBattery) ?? "Akku schwach");
                }
                case "DevicesOffline":
                {
                    int count = devices.Where(d => !d.IsOnline && !d.Hide && !d.ExcludeFromStatusTile).Count();
                    if (count == 0) return null;
                    return (count.ToString(), Context.Resources?.GetString(Resource.String.StatusTileLabelOffline) ?? "Offline");
                }
                case "LightsOn":
                {
                    int count = devices.Where(d => d.On && !d.Hide && d.IsOnline && !d.ExcludeFromStatusTile &&
                        string.Equals(d.DisplayCategory, "light", StringComparison.OrdinalIgnoreCase))
                        .Count();
                    if (count == 0) return null;
                    return (count.ToString(), Context.Resources?.GetString(Resource.String.StatusTileLabelLights) ?? "Lampen an");
                }
                case "SwitchesOn":
                {
                    int count = devices.Where(d => d.On && !d.Hide && d.IsOnline && !d.ExcludeFromStatusTile &&
                        string.Equals(d.DisplayCategory, "switch", StringComparison.OrdinalIgnoreCase))
                        .Count();
                    if (count == 0) return null;
                    return (count.ToString(), Context.Resources?.GetString(Resource.String.StatusTileLabelSwitches) ?? "Schalter an");
                }
                default:
                {
                    if (item.Key.StartsWith("sensor:"))
                    {
                        var (device, sensor) = StatusTileConfig.ResolveSensorKey(item.Key, devices);
                        if (device != null && sensor != null)
                        {
                            if (device.ExcludeFromStatusTile || sensor.ExcludeFromStatusTile)
                                return null;
                            if (device.IsOnline == false)
                                return ("—", device.Label);
                            string val = string.IsNullOrEmpty(sensor.Value) ? "—" : sensor.DisplayValue;
                            return (val, device.Label);
                        }
                    }
                    return null;
                }
            }
        }

        private static (int iconRes, Color tintColor) GetStatusItemDecoration(string key, string? sensorValue = null)
        {
            var style = AppLayout.AppStyle;
            var textColor = style?.ColorText ?? Color.White;

            switch (key)
            {
                case "OpenWindows": return (Resource.Drawable.devicewindowopen, HasOpenWindowAlert() ? (style?.ColorAlert ?? Color.ParseColor("#C00000")) : (style?.ColorWarning ?? Color.ParseColor("#F0980D")));
                case "Motion": return (Resource.Drawable.devicemotionon, style?.ColorWarning ?? Color.ParseColor("#F0980D"));
                case "Alarms": return (Resource.Drawable.FABAlert, style?.ColorAlert ?? Color.ParseColor("#C00000"));
                case "SensorWarnings": return (Resource.Drawable.devicegauge, style?.ColorWarning ?? Color.ParseColor("#F0980D"));
                case "BatteryAlarms": return (Resource.Drawable.FABBattery10, style?.ColorWarning ?? Color.ParseColor("#F0980D"));
                case "LightsOn":   return (Resource.Drawable.devicelighton,  style?.ColorAccent ?? Color.ParseColor("#4DD0E1"));
                case "SwitchesOn": return (Resource.Drawable.deviceswitchon, style?.ColorAccent ?? Color.ParseColor("#4DD0E1"));
                case "DevicesOffline": return (Resource.Drawable.FABOffline, style?.ColorWarning ?? Color.ParseColor("#F0980D"));
            }

            // Sensor items: key format is "sensor:{deviceId}:{sensorId}:{sensorType}"
            if (key.StartsWith("sensor:"))
            {
                var (device, sensor) = StatusTileConfig.ResolveSensorKey(key, DataPoolDevices.Devices);
                {
                    if (sensor != null)
                    {
                        if (device?.IsOnline == false)
                            return (Resource.Drawable.FABOffline, textColor);
                        string baseType = System.Text.RegularExpressions.Regex.Replace(sensor.Type, @"\s*\d+\s*$", "").Trim();
                        // Use the value passed from the caller (same snapshot as the displayed text).
                        // If no live value is available yet (empty = pre-poll), fall back to the
                        // static type-only icon so no stale state from a previous session is shown.
                        bool isSwitchingDevice = device?.Type is DeviceType.Plug or DeviceType.Switch or DeviceType.Relay;
                        int iconRes = string.IsNullOrEmpty(sensorValue)
                            ? DataPoolDevices.GetSensorIconResource(baseType)
                            : baseType == "Temperature" && isSwitchingDevice
                                ? DeviceAlbumAdapter.GetPlugTemperatureIcon(sensorValue)
                                : baseType == "Temperature"
                                    ? DeviceAlbumAdapter.GetTemperatureSensorIcon(sensor, sensorValue)
                                    : DeviceAlbumAdapter.GetDynamicSensorIcon(baseType, sensorValue);
                        return (iconRes, textColor);
                    }
                }
            }

            return (Resource.Drawable.devicegauge, textColor);
        }

        /// <summary>
        /// Returns true if at least one open Door/Window sensor is configured for Alert level.
        /// </summary>
        private static bool HasOpenWindowAlert()
        {
            return DataPoolDevices.Devices
                .Where(d => d.IsOnline && !d.ExcludeFromStatusTile)
                .SelectMany(d => d.Sensors ?? [])
                .Any(s => !s.ExcludeFromStatusTile
                    && s.WarningLevel == SensorWarningLevel.Alert
                    && s.IsWarningActive
                    && s.Type is "Opening" or "Door" or "Window" or "DoorWindow");
        }

        /// <summary>
        /// Returns the AppLayout Tag string for a status item so AppLayoutApply preserves the color.
        /// </summary>
        private string GetStatusItemColorTag(string key)
        {
            if (key == "SensorWarnings")
            {
                var devices = DataPoolDevices.Devices;
                bool hasAlert = devices.Where(d => d.IsOnline && !d.ExcludeFromStatusTile).SelectMany(d => d.Sensors ?? [])
                    .Any(s => !s.ExcludeFromStatusTile
                        && s.IsWarningActive
                        && s.WarningLevel == SensorWarningLevel.Alert
                        && s.Type is not ("Flood" or "Smoke" or "Tampering" or "Motion" or "Presence"
                            or "Opening" or "Door" or "Window" or "DoorWindow"));
                return hasAlert ? "ColorAlert" : "ColorWarning";
            }
            return key switch
            {
                "OpenWindows" => HasOpenWindowAlert() ? "ColorAlert" : "ColorWarning",
                "Motion" => "ColorWarning",
                "DevicesOffline" => "ColorWarning",
                "Alarms" => "ColorAlert",                       // red alert (Flood/Smoke/Tampering are critical alarms)
                "BatteryAlarms" => "ColorWarning",
                "LightsOn" => "ColorPerfect",
                "SwitchesOn" => "ColorAccent",
                _ => "ColorForeground"
            };
        }

        private void ShowStatusItemDetails(StatusTileItem item, List<DeviceItem> devices)
        {
            if (Context == null) return;

            try
            {
                var lines = new List<string>();

                switch (item.Key)
                {
                    case "OpenWindows":
                        foreach (var d in devices)
                            foreach (var s in (d.Sensors ?? []).Where(s => !d.ExcludeFromStatusTile && !s.ExcludeFromStatusTile && s.Type is "Opening" or "Door" or "Window" or "DoorWindow" && s.IsWarningActive))
                                lines.Add($"{d.Label} – {s.DisplayName}");
                        break;
                    case "Motion":
                        foreach (var d in devices)
                            foreach (var s in (d.Sensors ?? []).Where(s => !d.ExcludeFromStatusTile && !s.ExcludeFromStatusTile && s.Type is "Motion" or "Presence" && s.IsWarningActive))
                                lines.Add($"{d.Label} – {s.DisplayName}");
                        break;
                    case "Alarms":
                        foreach (var d in devices)
                            foreach (var s in (d.Sensors ?? []).Where(s => !d.ExcludeFromStatusTile && !s.ExcludeFromStatusTile && s.Type is "Flood" or "Smoke" or "Tampering" && s.IsWarningActive))
                                lines.Add($"{d.Label} – {s.DisplayName}: {s.LocalizedValue}");
                        break;
                    case "SensorWarnings":
                        foreach (var d in devices)
                            foreach (var s in (d.Sensors ?? []).Where(s => !d.ExcludeFromStatusTile && !s.ExcludeFromStatusTile
                                && s.IsWarningActive
                                && !IsShownAsBatteryAlarm(s)
                                && s.Type is not ("Flood" or "Smoke" or "Tampering" or "Motion" or "Presence"
                                    or "Opening" or "Door" or "Window" or "DoorWindow")))
                                lines.Add($"{d.Label} – {s.DisplayName}: {s.DisplayValue}");
                        break;
                    case "BatteryAlarms":
                        foreach (var d in devices.Where(d => d.IsOnline && !d.ExcludeFromStatusTile))
                            foreach (var s in (d.Sensors ?? []).Where(s => !s.ExcludeFromStatusTile && s.Type == global::Launcher21.Models.Devices.SensorTypes.Battery &&
                                double.TryParse(s.Value, System.Globalization.NumberStyles.Any,
                                    System.Globalization.CultureInfo.InvariantCulture, out double pct) && pct <= 20))
                                lines.Add($"{d.Label} – {s.DisplayValue}");
                        break;
                    case "LightsOn":
                        foreach (var d in devices.Where(d => d.On && !d.Hide && d.IsOnline && !d.ExcludeFromStatusTile &&
                            string.Equals(d.DisplayCategory, "light", StringComparison.OrdinalIgnoreCase)))
                            lines.Add(d.Label);
                        break;
                    case "SwitchesOn":
                        foreach (var d in devices.Where(d => d.On && !d.Hide && d.IsOnline && !d.ExcludeFromStatusTile &&
                            string.Equals(d.DisplayCategory, "switch", StringComparison.OrdinalIgnoreCase)))
                            lines.Add(d.Label);
                        break;
                    case "DevicesOffline":
                        foreach (var d in devices.Where(d => !d.IsOnline && !d.Hide && !d.ExcludeFromStatusTile))
                            lines.Add(d.Label);
                        break;
                }

                if (lines.Count == 0) return;

                lines.Sort(NaturalComparer.Instance);
                string title = item.DisplayName;
                string message = string.Join("\n", lines);
                var dialog = new Dialogs(Context);
                dialog.MessageBox(title, message, "OK");
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private StatusTileConfig LoadStatusTileConfig()
        {
            try
            {
                var context = Context;
                if (_storage == null || context == null) return _statusTileConfig ?? new StatusTileConfig();
                var configDialog = new DevicesStatusTileConfigDialog(context, _storage);
                var config = configDialog.LoadConfig();
                // Restore collapsed state from separate storage key
                var collapsedStr = _storage.Get("StatusTile_Collapsed", "false");
                config.Collapsed = bool.TryParse(collapsedStr, out var c) && c;
                return config;
            }
            catch { return _statusTileConfig ?? new StatusTileConfig(); }
        }

        // Reentrancy guard for RebuildStatusTile. On a tablet the second light/dark switch
        // can otherwise crash because the periodic poll triggers a rebuild while the
        // mode-switch UI rebind (SetAppLayout(isModeSwitch:true)) is still in flight, or
        // because two RefreshStatusTileData callbacks both observe a mode mismatch and
        // both call RebuildStatusTile, racing on RemoveView/AddView of the same card.
        private int _statusTileRebuildBusy;

        /// <summary>
        /// Rebuilds the status tile (e.g. after config changes in settings)
        /// </summary>
        private void RebuildStatusTile()
        {
            // Always run on the UI thread — RemoveView/AddView and field assignments
            // must be serialized with all other UI mutations.
            var act = Activity;
            if (act != null && Android.OS.Looper.MyLooper() != Android.OS.Looper.MainLooper)
            {
                act.RunOnUiThread(RebuildStatusTile);
                return;
            }

            // Single-flight: drop reentrant calls. Without this the tablet crashes on the
            // second mode switch because a stale rebuild call removes the card view that
            // the in-progress rebuild has already replaced.
            if (Interlocked.CompareExchange(ref _statusTileRebuildBusy, 1, 0) != 0)
            {
                return;
            }

            try
            {
                // Invalidate the refresh signature: the tile views are about to be
                // recreated, so any cached signature no longer matches the (empty)
                // child layout. Without this the next RefreshStatusTileData would
                // see "signature unchanged" and skip filling the new tile.
                // Don't destroy the tile if we can't recreate it — fragment might be temporarily detached
                if (Context == null) return;

                // Stamp the target mode BEFORE the rebuild runs. Otherwise the next
                // RefreshStatusTileData tick (which can fire on the polling thread while
                // the rebuild is still mid-flight) sees the old _statusTileBuiltForMode,
                // detects a "mode change" again and queues another rebuild on top.
                _statusTileBuiltForMode = AppLayout.AppModeCurrent;

                if (_view is AndroidX.ConstraintLayout.Widget.ConstraintLayout)
                {
                    // Detach event handlers before reinitializing
                    if (_statusTileCollapseBtn != null)
                        _statusTileCollapseBtn.Click -= OnStatusTileCollapseClick;
                    if (_statusTileTitle != null)
                        _statusTileTitle.Click -= OnStatusTileCollapseClick;

                    // Hide the tile while it is being reconfigured
                    if (_statusTileCardView != null)
                        _statusTileCardView.Visibility = ViewStates.Gone;

                    // Reset references — CreateStatusTile will re-resolve via FindViewById
                    _statusTileCardView = null;
                    _statusTileRecyclerView = null;
                    _statusTileAdapter = null;
                    _statusTileTitle = null;
                    _statusTileDivider = null;
                    _statusTileSettingsBtn = null;
                    _statusTileCollapseBtn = null;
                }
                // Do NOT clear _statusTileTextCache here — sensor items use it to survive
                // the brief gap between rebuild and the first completed poll cycle.
                // Stale entries for removed sensors are harmless (never referenced if not enabled).
                CreateStatusTile();
            }
            catch (Exception ex)
            {
                Log.Error("StatusTile", $"RebuildStatusTile failed: {ex}");
            }
            finally
            {
                Interlocked.Exchange(ref _statusTileRebuildBusy, 0);
            }
        }
    }
}
