using Android.Graphics.Drawables;
using Android.Views;
using Android.Views.Animations;
using AndroidX.RecyclerView.Widget;
using Launcher21.Helpers;

namespace Launcher21.Models.Apps
{
    public sealed class AppCategory
    {
        public int GroupID { get; }
        public string Type { get; }
        public string Description { get; }
        // Backwards-compatible Drawable accessor: builds a fresh Drawable on demand
        // so we never share a single Drawable instance across multiple Views (which
        // can lead to a HWUI use-after-free / FORTIFY mutex crash when the Drawable
        // is GC'd while still referenced by the renderer).
        public Drawable? Image => IconResourceId != 0
            ? (Android.App.Application.Context.GetDrawable(IconResourceId))
            : null;
        public int IconResourceId { get; }
        public bool IsSelected { get; set; }

        public AppCategory(int id, string type, string description, int iconResourceId, bool isSelected = false)
        {
            GroupID = id;
            Type = type;
            Description = description;
            IconResourceId = iconResourceId;
            IsSelected = isSelected;
        }

        // Legacy constructor kept for callers that still pass a Drawable.
        // Drawable is intentionally ignored; callers should migrate to the
        // resource-id overload to benefit from Android's drawable lifecycle.
        public AppCategory(int id, string type, string description, Drawable? image, bool isSelected = false)
            : this(id, type, description, 0, isSelected)
        {
            _ = image;
        }
    }

    public sealed class AppCategoryAlbum : IDisposable
    {
        public string SelectedGroup { get; private set; } = "all";

        public event EventHandler<bool>? DataLoaded;
        public event EventHandler<int>? DataCleared;
        public event EventHandler<int>? ElementChanged;
        
        public int ItemCount => _items.Count;

        private List<AppCategory> _items = [];
        private bool _isDisposed;

        public void DataLoad(string selectedGroup = "", string notificationCategory = "")
        {
            try
            {
                SelectedGroup = string.IsNullOrEmpty(selectedGroup) && string.IsNullOrEmpty(notificationCategory)
                    ? "all"
                    : selectedGroup;

                ClearExistingItems();
                LoadCategoriesFromDataPool();
                
                DataLoaded?.Invoke(this, _items.Count > 0);
            }
            catch (Exception ex)
            {
                AppLog.Swallowed(ex);
                DataLoaded?.Invoke(this, false);
            }
        }

        private void ClearExistingItems()
        {
            int itemsToRemove = _items.Count;
            if (itemsToRemove > 0)
            {
                _items.Clear();
                DataCleared?.Invoke(this, itemsToRemove);
            }
        }

        private void LoadCategoriesFromDataPool()
        {
            _items = DataPoolApps.GetAppCategoriesAvailable();
            _items = _items.OrderBy(item => item.GroupID < 0 ? 1 : 0)
                .ThenBy(item => item.GroupID < 0 ? -item.GroupID : item.GroupID).ToList();
            foreach (var item in _items)
                item.IsSelected = item.Type == SelectedGroup;
        }

        public List<AppCategory> GetItems() => [.. _items];

        public AppCategory? this[int i] => (uint)i < (uint)_items.Count ? _items[i] : null;

        public bool SetSelected(int groupID)
        {
            bool changed = false;
            SelectedGroup = string.Empty;

            for (int i = 0; i < _items.Count; i++)
            {
                var item = _items[i];
                bool shouldBeSelected = item.GroupID == groupID;

                if (shouldBeSelected)
                    SelectedGroup = item.Type;

                if (item.IsSelected != shouldBeSelected)
                {
                    item.IsSelected = shouldBeSelected;
                    ElementChanged?.Invoke(this, i);
                    changed = true;
                }
            }

            return changed;
        }

        public bool SetSelected(string groupType)
        {
            var group = _items.Find(x => x.Type == groupType);
            return group is not null && SetSelected(group.GroupID);
        }

        public void Dispose()
        {
            if (_isDisposed) return;
            
            _items.Clear();
            _isDisposed = true;
            
            GC.SuppressFinalize(this);
        }
    }

    public sealed class AppCategoryAlbumAdapter : RecyclerView.Adapter, IDisposable
    {
        private const int RecyclerViewCacheSize = 25;
        private const int ExpectedMaxSecondsForDataLoad = 2;

        public event EventHandler<bool>? DataSet;
        public event EventHandler<AppCategory>? ItemClick;

        private readonly RecyclerViewDataManager _dataManager;
        private readonly SimpleStorage _settings;
        private readonly AppCategoryAlbum _album;
        private readonly List<AppCategory> _lastDataSet = [];
        
        private CardSize _cardSize = new();
        private bool _isDisposed;

        public AppCategoryAlbumAdapter(Activity contextActivity, int settingsID, RecyclerView recyclerView)
        {
            _settings = new SimpleStorage($"SettingsApplications{settingsID}");
            _album = new AppCategoryAlbum();
            HasStableIds = true;
            _dataManager = new RecyclerViewDataManager(contextActivity, recyclerView, this, 
                RecyclerViewCacheSize, ExpectedMaxSecondsForDataLoad);

            SubscribeToEvents();
        }

        private void SubscribeToEvents()
        {
            _dataManager.DataSet += OnDataManagerDataSet;
            _album.DataLoaded += OnDataLoadFinished;
            _album.DataCleared += OnDataCleared;
            _album.ElementChanged += OnElementChanged;
        }

        private void UnsubscribeFromEvents()
        {
            _dataManager.DataSet -= OnDataManagerDataSet;
            _album.DataLoaded -= OnDataLoadFinished;
            _album.DataCleared -= OnDataCleared;
            _album.ElementChanged -= OnElementChanged;
        }

        public new void Dispose()
        {
            if (_isDisposed) return;

            UnsubscribeFromEvents();
            _dataManager.Dispose();
            _album.Dispose();
            _lastDataSet.Clear();
            
            _isDisposed = true;
            base.Dispose();
            
            GC.SuppressFinalize(this);
        }

        public override int ItemCount => _album.ItemCount;

        public override long GetItemId(int position)
            => _album[position]?.GroupID ?? RecyclerView.NoId;

        public void DataLoad(string selectedGroup = "")
        {
            _dataManager.StartDataLoad();

            if (_album.ItemCount > 0)
            {
                _lastDataSet.Clear();
                _lastDataSet.AddRange(_album.GetItems());
            }

            _album.DataLoad(selectedGroup);
        }

        private void OnDataLoadFinished(object? sender, bool success)
        {
            TaskTracker.RunOnUiThread(() =>
            {
                if (!success)
                {
                    DataSet?.Invoke(this, false);
                    return;
                }

                CheckDataDiff();

                _dataManager.WhenLayoutReady(() =>
                {
                    try
                    {
                        _cardSize = GetCardSize();
                        _dataManager.SetData(_cardSize, success);
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }, "AppCategoryAlbumAdapter.OnDataLoadFinished");
        }

        private void OnDataCleared(object? sender, int removedItems)
        {
            TaskTracker.RunOnUiThread(() =>
            {
                _dataManager.ClearViewPool();
            }, "AppCategoryAlbumAdapter.OnDataCleared");
        }

        private void OnDataManagerDataSet(object? sender, bool success)
            => DataSet?.Invoke(this, success);

        private void OnElementChanged(object? sender, int itemNumber) 
            => _dataManager.RecyclerView.Post(() => { try { NotifyItemChanged(itemNumber); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); } });

        private void CheckDataDiff()
        {
            var currentList = _album.GetItems();
            var diffResult = DiffUtil.CalculateDiff(new AppGroupDiffCallback(_lastDataSet, currentList));
            
            _lastDataSet.Clear();
            _lastDataSet.AddRange(currentList);
            diffResult.DispatchUpdatesTo(this);
        }

        public void RecyclerViewReload(bool dataChanged = false, int jumpToPosition = -1)
        {
            _cardSize = GetCardSize();
            _dataManager.Reload(_cardSize, dataChanged, jumpToPosition);
        }

        private CardSize GetCardSize()
        {
            try
            {
                var width = _dataManager.RecyclerView.Width;
                var height = _dataManager.RecyclerView.Height;
                
                if (width == 0 || height == 0)
                {
                    var size = AppDimension.GetReferenceRecyclerViewSize();
                    width = size.Width;
                    height = size.Height;
                }

                return new CardSize(
                    new Android.Util.Size(width, height),
                    _album.ItemCount,
                    _settings.Get("ApplicationAppsCardsItemSize", 3),
                    resizeAllowed: false,
                    minItemsPerRow: 4,
                    minItemsPerCol: 2);
            }
            catch (Exception)
            {
                return new CardSize();
            }
        }

        public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
        {
            var itemView = LayoutInflater.From(parent.Context)!
                .Inflate(Resource.Layout.ApplicationAppsGroupCard, parent, false)!;
            return new AppGroupsViewHolder(itemView, OnClick);
        }

        public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
        {
            if (holder is not AppGroupsViewHolder vh || _album[position] is not AppCategory category)
                return;

            vh.AppGroupCardView.Tag = category.IsSelected ? 1 : 0;
            vh.AppGroupCardView.LayoutParameters!.Height = _cardSize.CardHeight;

            var tintColor = position == 0 ? AppLayout.AppStyle!.ColorAccent : AppLayout.AppStyle!.ColorText;
            vh.AppGroupButton.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(tintColor);

            vh.AppGroupButton.Tag = position == 0 ? "coloraccent" : "ColorForeground";
            vh.Description.Tag = position == 0 ? "coloraccent" : "ColorText";

            int halfGap = AppLayout.AppStyle.CardMargin / 2;
            vh.AppGroupCardView.SetPadding(halfGap, halfGap, halfGap, halfGap);
            AppLayout.SetNeoShapeStyle(vh.AppGroupShape, AppLayout.AppStyle.CardColorBackground, category.IsSelected,
                Math.Min(_cardSize.CardWidth, _cardSize.CardHeight));
            AppLayout.SetTextViewStyle(vh.Description);
            vh.Description.Text = category.Description;

            // Use SetImageResource (not SetImageDrawable) so Android creates a fresh
            // Drawable owned by the ImageView. Sharing a single Drawable instance
            // across recycled ViewHolders / multiple Views can cause the HWUI
            // renderer to access an already-destroyed bitmap (FORTIFY pthread_mutex
            // lock on destroyed mutex in hwuiTask), crashing the app a few seconds
            // after the Apps tab is opened.
            if (category.IconResourceId != 0)
            {
                vh.AppGroupButton.SetImageResource(category.IconResourceId);
            }
            else
            {
                vh.AppGroupButton.SetImageDrawable(category.Image);
            }
        }

        public void SetSelected(string groupType)
        {
            if (_album.SetSelected(groupType))
                _dataManager.Refresh();
        }

        public string GetSelected() => _album.SelectedGroup;

        private void OnClick(ImageButton clickedButton, int position)
        {
            if (_album[position] is not AppCategory category) return;

            if (category.Type != AppGroups.ManageKey && _album.SetSelected(category.GroupID))
                _dataManager.Refresh();

            ItemClick?.Invoke(this, category);
            PlayClickAnimation(clickedButton);
        }

        private static void PlayClickAnimation(ImageButton button)
        {
            var animation = AnimationUtils.LoadAnimation(Android.App.Application.Context, Resource.Animation.bounce);
            animation?.StartNow();
            button.Animation?.Reset();
            button.StartAnimation(animation);
        }
    }

    public sealed class AppGroupDiffCallback(List<AppCategory> oldList, List<AppCategory> newList) : DiffUtil.Callback
    {
        private readonly List<AppCategory> _oldList = oldList ?? [];
        private readonly List<AppCategory> _newList = newList ?? [];

        public override int OldListSize => _oldList.Count;
        public override int NewListSize => _newList.Count;

        public override bool AreItemsTheSame(int oldItemPosition, int newItemPosition)
        {
            if ((uint)oldItemPosition >= (uint)_oldList.Count || (uint)newItemPosition >= (uint)_newList.Count)
                return false;

            return _oldList[oldItemPosition].GroupID == _newList[newItemPosition].GroupID;
        }

        public override bool AreContentsTheSame(int oldItemPosition, int newItemPosition)
        {
            if ((uint)oldItemPosition >= (uint)_oldList.Count || (uint)newItemPosition >= (uint)_newList.Count)
                return false;

            var oldItem = _oldList[oldItemPosition];
            var newItem = _newList[newItemPosition];

            return oldItem.GroupID == newItem.GroupID
                && oldItem.Type == newItem.Type
                && oldItem.Description == newItem.Description
                && oldItem.IsSelected == newItem.IsSelected
                && oldItem.IconResourceId == newItem.IconResourceId;
        }
    }

    public sealed class AppGroupsViewHolder : RecyclerView.ViewHolder
    {
        public FrameLayout AppGroupCardView { get; }
        public NeoRectView AppGroupShape { get; }
        public Button ClickButton { get; }
        public ImageButton AppGroupButton { get; }
        public TextView Description { get; }

        public AppGroupsViewHolder(View itemView, Action<ImageButton, int> clickListener) : base(itemView)
        {
            AppGroupCardView = itemView.FindViewById<FrameLayout>(Resource.Id.cardViewAppsGroup)!;
            AppGroupShape = itemView.FindViewById<NeoRectView>(Resource.Id.neoRectAppsGroup)!;
            AppGroupButton = itemView.FindViewById<ImageButton>(Resource.Id.imageButtonAppsGroup)!;
            Description = itemView.FindViewById<TextView>(Resource.Id.textViewAppsGroupDescription)!;
            ClickButton = itemView.FindViewById<Button>(Resource.Id.buttonClickAppGroups)!;
            ClickButton.Click += (_, _) => clickListener(AppGroupButton, LayoutPosition);
        }
    }
}
