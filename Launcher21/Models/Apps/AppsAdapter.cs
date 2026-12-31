using Android.Views;
using Android.Views.Animations;
using AndroidX.RecyclerView.Widget;
using System.Runtime.InteropServices;
using Launcher21.Helpers;

namespace Launcher21.Models.Apps
{
    public sealed class AppsAlbumAdapter : RecyclerView.Adapter, ItemTouchHelperAdapter, IItemDropAdapter, IDisposable
    {
        private const int RecyclerViewCacheSize = 25;
        private const int ExpectedMaxSecondsForDataLoad = 5;

        public event EventHandler<bool>? DataSet;
        public event EventHandler<AppItem>? ItemClick;
        public event EventHandler<AppItem>? ItemLongClick;
        public event EventHandler<int>? ItemsSelectionChanged;

        private readonly RecyclerViewDataManager _dataManager;
        private readonly SimpleStorage _settings;
        private readonly AppsAlbum _album;
        private readonly List<AppItem> _lastDataSet = [];
        private bool _swapWithoutDiff;
        
        private CardSize _cardSize = new();
        private int _selectedPosition = -1;
        private ItemTouchHelper? _itemTouchHelper;
        private bool _isDisposed;

        public AppsAlbumAdapter(Activity contextActivity, RecyclerView recyclerView, 
            SimpleStorage settings, bool fixedFavoriteMode = false)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _album = new AppsAlbum(_settings, fixedFavoriteMode);
            
            // ? KRITISCH: HasStableIds MUSS VOR RecyclerViewDataManager gesetzt werden!
            // RecyclerViewDataManager.InitView() ruft SetAdapter() auf, und danach kann HasStableIds nicht mehr geändert werden!
            HasStableIds = true;
            
            _dataManager = new RecyclerViewDataManager(
                contextActivity, 
                recyclerView, 
                this, 
                RecyclerViewCacheSize, 
                ExpectedMaxSecondsForDataLoad,
                enableShowHideAnimation: false); // ? Disable animation for apps

            SubscribeToEvents();
        }

        private void SubscribeToEvents()
        {
            _dataManager.DataSet += OnDataManagerDataSet;
            _album.DataLoaded += OnDataLoadFinished;
            _album.DataCleared += OnDataCleared;
            _album.ElementChanged += OnItemChanged;
            _album.ElementRemoved += OnItemRemoved;
        }

        private void UnsubscribeFromEvents()
        {
            _dataManager.DataSet -= OnDataManagerDataSet;
            _album.DataLoaded -= OnDataLoadFinished;
            _album.DataCleared -= OnDataCleared;
            _album.ElementChanged -= OnItemChanged;
            _album.ElementRemoved -= OnItemRemoved;
        }

        public new void Dispose()
        {
            if (_isDisposed) return;

            UnsubscribeFromEvents();
            _dataManager.Dispose();
            _album.Dispose();
            _lastDataSet.Clear();
            
            if (_itemTouchHelper is not null)
            {
                try
                {
                    _itemTouchHelper.AttachToRecyclerView(null);
                    _itemTouchHelper = null;
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            
            _isDisposed = true;
            base.Dispose();
            
            GC.SuppressFinalize(this);
        }

        public override long GetItemId(int position) => _album[position]?.ID ?? -1;
        public override int ItemCount => _album.ItemCount;

        public async void DataLoad(bool forceReload = false, bool userInteraction = false, 
            string searchQuery = "", string filterCategory = "", string filterNotificationCategory = "",
            bool swapWithoutDiff = false)
        {
            _selectedPosition = -1;
            _swapWithoutDiff = swapWithoutDiff;
            if (!userInteraction || forceReload)
            {
                _dataManager.StartDataLoad();
            }
            
            _lastDataSet.Clear();
            _lastDataSet.AddRange(_album.GetItems());
            
            await _album.DataLoad(forceReload, searchQuery, filterCategory, filterNotificationCategory);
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
            }, "AppsAlbumAdapter.OnDataLoadFinished");
        }

        private void OnDataCleared(object? sender, int removedItems)
        {
            TaskTracker.RunOnUiThread(() =>
            {
                // NotifyItemRangeRemoved removed: the backing data is already replaced
                // when this event fires, causing RecyclerView state inconsistency.
                // DiffUtil + NotifyDataSetChanged in SetData/Refresh handle this correctly.
                _dataManager.ClearViewPool();
            }, "AppsAlbumAdapter.OnDataCleared");
        }

        private void OnItemChanged(object? sender, int changedItem) 
            => _dataManager.RecyclerView.Post(() => { try { NotifyItemChanged(changedItem, "state"); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); } });

        private void OnItemRemoved(object? sender, int removedItem) 
            => _dataManager.RecyclerView.Post(() => { try { NotifyItemRemoved(removedItem); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); } });

        private void OnDataManagerDataSet(object? sender, bool success)
            => DataSet?.Invoke(this, success);

        private void CheckDataDiff()
        {
            var currentList = _album.GetItems();

            // Folder open/close replaces most of the list; an animated diff followed by the full refresh would show it twice.
            if (_swapWithoutDiff)
            {
                _swapWithoutDiff = false;
                _lastDataSet.Clear();
                _lastDataSet.AddRange(currentList);
                NotifyDataSetChanged();
                return;
            }

            var diffResult = DiffUtil.CalculateDiff(new AppsDiffCallback(_lastDataSet, currentList));
            
            _lastDataSet.Clear();
            _lastDataSet.AddRange(currentList);
            diffResult.DispatchUpdatesTo(this);
        }

        public void RecyclerViewReload(bool dataChanged = false, int jumpToPosition = -1)
        {
            _cardSize = GetCardSize();
            _dataManager.Reload(_cardSize, dataChanged, jumpToPosition);
        }

        /// <summary>
        /// Erzwingt Re-Layout der RecyclerView wenn der View wieder sichtbar wird.
        /// </summary>
        public void EnsureItemsVisible()
        {
            _dataManager.RecyclerView.Post(() => _dataManager.ForceRecyclerViewRefresh());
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
                    _settings.Get("ApplicationAppsCardsItemsResize", false));
            }
            catch (Exception)
            {
                return new CardSize();
            }
        }

        public override void OnAttachedToRecyclerView(RecyclerView recyclerView)
        {
            base.OnAttachedToRecyclerView(recyclerView);
            
            _itemTouchHelper ??= new ItemTouchHelper(new AppsDragCallback(this));
            _itemTouchHelper.AttachToRecyclerView(recyclerView);
        }

        public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
        {
            var itemView = LayoutInflater.From(parent.Context)!
                .Inflate(Resource.Layout.ApplicationAppsCard, parent, false)!;
            return new AppsViewHolder(itemView, OnClick, OnFavoriteClick);
        }

        public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
        {
            if (holder is not AppsViewHolder vh || _album[position] is not { } app)
                return;

            BindCardView(vh, app);
            BindIcon(vh, app);
            BindLabel(vh, app);
            BindFavoriteButton(vh, app);
            BindNotifications(vh, app);
        }

        private void BindCardView(AppsViewHolder vh, AppItem app)
        {
            vh.AppCardView.Tag = app.IsSelected ? 1 : 0;
            if (vh.AppCardView.LayoutParameters!.Height != _cardSize.CardHeight)
                vh.AppCardView.LayoutParameters.Height = _cardSize.CardHeight;
            int halfGap = AppLayout.AppStyle!.CardMargin / 2;
            vh.AppCardView.SetPadding(halfGap, halfGap, halfGap, halfGap);
            AppLayout.SetNeoShapeStyle(vh.AppShape, AppLayout.AppStyle.CardColorBackground, app.IsSelected,
                Math.Min(_cardSize.CardWidth, _cardSize.CardHeight));
        }

        private static void BindIcon(AppsViewHolder vh, AppItem app)
        {
            if (app.IsFolder)
            {
                const int size = 144;
                var bitmap = Android.Graphics.Bitmap.CreateBitmap(size, size, Android.Graphics.Bitmap.Config.Argb8888!)!;
                using var canvas = new Android.Graphics.Canvas(bitmap);
                int index = 0;
                foreach (var member in app.FolderMembers.Take(4))
                {
                    var icon = DataPoolApps.GetAppIcon(member.PackageName)?.GetConstantState()?.NewDrawable()?.Mutate();
                    if (icon is null) continue;
                    int left = (index % 2) * 72;
                    int top = (index / 2) * 72;
                    icon.SetBounds(left + 3, top + 3, left + 69, top + 69);
                    icon.Draw(canvas);
                    index++;
                }
                vh.AppImageButton.SetImageBitmap(bitmap);
                return;
            }
            var appIcon = DataPoolApps.GetAppIcon(app.PackageName);
            if (!ReferenceEquals(vh.AppImageButton.Drawable, appIcon))
                vh.AppImageButton.SetImageDrawable(appIcon);
        }

        private static void BindLabel(AppsViewHolder vh, AppItem app)
        {
            vh.Name.Text = app.Label;
            AppLayout.SetTextViewStyle(vh.Name);
        }

        private void BindFavoriteButton(AppsViewHolder vh, AppItem app)
        {
            vh.FavoriteButton.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle!.ColorAccent);
            vh.FavoriteButton.LayoutParameters!.Width = _cardSize.FavoriteButtonSize;
            vh.FavoriteButton.LayoutParameters.Height = _cardSize.FavoriteButtonSize;

            bool shouldShow = app.FavoriteButtonShow && !_album.FavoritesModeFixed;
            vh.FavoriteButton.Visibility = shouldShow ? ViewStates.Visible : ViewStates.Invisible;
            
            if (shouldShow)
            {
                vh.FavoriteButton.SetImageResource(app.Favorite 
                    ? Resource.Drawable.FavoriteOn 
                    : Resource.Drawable.FavoriteOff);
            }
        }

        private static void BindNotifications(AppsViewHolder vh, AppItem app)
        {
            AppLayout.SetTextViewStyle(vh.NotificationCount);
            vh.NotificationCount.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle!.ColorAccent);
            vh.NotificationCount.SetTextColor(AppLayout.AppStyle.ColorAccentText);

            if (app.Notifications > 0)
            {
                vh.NotificationCount.Text = app.Notifications.ToString();
                vh.NotificationCount.Visibility = ViewStates.Visible;
            }
            else
            {
                vh.NotificationCount.Visibility = ViewStates.Gone;
            }
        }

        private void OnClick(Button clickButton, int position)
        {
            var app = _album[position];
            if (app is null) return;

            _selectedPosition = position;
            ItemClick?.Invoke(this, app);
            if (app.IsFolder) return;
            
            // ? FIX: Animation auf AppImageButton (das sichtbare Icon) statt auf clickButton
            // Hole den ViewHolder für diese Position um Zugriff auf AppImageButton zu bekommen
            var vh = _dataManager.RecyclerView.FindViewHolderForAdapterPosition(position) as AppsViewHolder;
            if (vh?.AppImageButton is not null)
            {
                PlayClickAnimation(vh.AppImageButton);
            }

            bool changeToUsageSort = false;
            _album.IncrementCalls(app.ID, _album.SortOrder == 1, ref changeToUsageSort);
            
            if (changeToUsageSort)
                _album.SortData();

            ItemsSelectionChanged?.Invoke(this, _album.GetSelectedCount());
        }

        private void OnFavoriteClick(ImageButton favoriteButton, int position)
        {
            var app = _album[position];
            if (app is null) return;

            if (app.IsFolder)
            {
                try
                {
                    AppFolders.SetFavorite(app.FolderKey, !app.Favorite);
                    app.Favorite = !app.Favorite;
                }
                catch (Exception ex)
                {
                    AppLog.Swallowed(ex);
                    var context = _dataManager.RecyclerView.Context;
                    if (context is not null)
                        _ = new Dialogs(context).MessageBox(context.GetString(Resource.String.AppFolderDefault),
                            context.GetString(Resource.String.AppFolderError), context.GetString(Resource.String.OK));
                    return;
                }
            }
            else
                _album.SetFavorite(app.ID, !app.Favorite);
            favoriteButton.SetImageResource(app.Favorite 
                ? Resource.Drawable.FavoriteOn 
                : Resource.Drawable.FavoriteOff);
            PlayClickAnimation(favoriteButton);
        }

        private static void PlayClickAnimation(View view)
        {
            try
            {
                var animation = AnimationUtils.LoadAnimation(Android.App.Application.Context, Resource.Animation.bounce);
                if (animation is not null)
                {
                    view.Animation?.Reset();
                    view.StartAnimation(animation);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public bool CheckNotificationCountChanged()
        {
            if (_album.ItemCount == 0) return false;

            try
            {
                var changedPositions = new List<int>();
                var notifications = new AppNotifications();
                var noteList = notifications.LoadAppNotifications();

                for (int i = 0; i < _album.ItemCount; i++)
                {
                    var app = _album[i];
                    if (app is null) continue;

                    var packages = app.IsFolder
                        ? app.FolderMembers.Select(member => member.PackageName).ToHashSet(StringComparer.OrdinalIgnoreCase)
                        : new HashSet<string>(StringComparer.OrdinalIgnoreCase) { app.PackageName };
                    int count = noteList.Where(n => n.App is not null && packages.Contains(n.App.Trim()))
                        .Sum(n => n.Notifications);

                    if (app.Notifications != count)
                    {
                        app.Notifications = count;
                        changedPositions.Add(i);
                    }
                }
                
                if (changedPositions.Count > 0)
                {
                    _dataManager.RecyclerView.Post(() =>
                    {
                        try
                        {
                            foreach (var pos in changedPositions.Where(p => p < _album.ItemCount))
                            {
                                NotifyItemChanged(pos);
                            }
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                    return true;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            
            return false;
        }

        // Public API
        public bool SetCategoryForSelectedApps(string newCategory) 
            => _album.SetCategoryForSelectedApps(newCategory);

        public int ItemCountSelected() => _album.GetSelectedCount();

        public List<string> GetSelectedPackages() => _album.GetItems()
            .Where(app => app.IsSelected).Select(app => app.PackageName).ToList();

        public void DeselectAllItems()
        {
            for (int i = 0; i < _album.ItemCount; i++)
            {
                if (_album[i]?.IsSelected == true)
                {
                    _album.SetSelected(i, false);
                }
            }
        }

        public string GetFirstSelectedItemPackageName()
            => _album.GetItems().FirstOrDefault(a => a.IsSelected)?.PackageName ?? string.Empty;

        public AppItem? GetFirstSelectedAppItem()
            => _album.GetItems().FirstOrDefault(a => a.IsSelected);

        public string GetCurrentSearchQuery() => _album.SearchQuery;
        public string GetCurrentFilterCategory() => _album.FilterCategory;
        public string GetCurrentFilterNotificationCategory() => _album.FilterNotificationCategory;

        // ItemTouchHelperAdapter implementation
        public void OnLongClick(int position)
        {
            if (_album.FavoritesModeFixed || _album[position] is not { } app || app.IsFolder) return;

            app.IsSelected = !app.IsSelected;
            _dataManager.RecyclerView.Post(() => { try { NotifyItemChanged(position); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); } });

            ItemsSelectionChanged?.Invoke(this, _album.GetSelectedCount());
            ItemLongClick?.Invoke(this, app);
        }

        public void OnItemDismiss(int position)
        {
            _album.RemoveItem(position);
            NotifyItemRemoved(position);
            ItemsSelectionChanged?.Invoke(this, _album.GetSelectedCount());
        }

        public void OnItemMove(int fromPosition, int toPosition)
        {
            // Saving is deferred to the end of the drag (OnDragFinished)
            _album.MoveItem(fromPosition, toPosition, save: false);
            _dragOrderChanged = true;
            NotifyItemMoved(fromPosition, toPosition);
        }

        private bool _dragOrderChanged;

        public bool CanDropOn(int source, int target) =>
            !_album.FavoritesModeFixed && !IsFolderOpen && source != target && _album[source] is { IsFolder: false } && _album[target] is not null;

        public bool IsFolderOpen => AppFolders.IsFolder(_album.FilterCategory);

        public void FinishDrag(int sourcePosition, int targetPosition)
        {
            var source = _album[sourcePosition];
            var target = _album[targetPosition];
            OnDragFinished(_dataManager.RecyclerView, null!, 0, 0);
            if (!CanDropOn(sourcePosition, targetPosition) || source is null || target is null) return;
            try
            {
                DeselectAllItems();
                ItemsSelectionChanged?.Invoke(this, 0);
                if (target.IsFolder)
                    AppFolders.Add(target.FolderKey, source.PackageName);
                else
                    AppFolders.Create(GetNewFolderName(_dataManager.RecyclerView.Context!, target, source),
                        target.PackageName, source.PackageName);
            }
            catch (Exception ex)
            {
                AppLog.Swallowed(ex);
                var context = _dataManager.RecyclerView.Context;
                if (context is not null)
                    _ = new Dialogs(context).MessageBox(context.GetString(Resource.String.AppFolderDefault),
                        context.GetString(Resource.String.AppFolderError), context.GetString(Resource.String.OK));
            }
        }

        private static string GetNewFolderName(Android.Content.Context context, AppItem first, AppItem second)
        {
            if (!string.IsNullOrEmpty(first.Category) && first.Category != "none" &&
                string.Equals(first.Category, second.Category, StringComparison.OrdinalIgnoreCase))
            {
                string label = DataPoolApps.GetCategoryLabel(first.Category);
                if (!string.IsNullOrWhiteSpace(label)) return label;
            }
            return context.GetString(Resource.String.AppFolderNew);
        }

        public void RefreshFolders() => DataLoad(false, true, _album.SearchQuery, _album.FilterCategory, _album.FilterNotificationCategory);

        public bool CanMove(int fromPosition, int toPosition) => true;

        public void OnDragFinished(RecyclerView recyclerView, RecyclerView.ViewHolder draggedHolder, float x, float y)
        {
            if (!_dragOrderChanged) return;
            _dragOrderChanged = false;
            try
            {
                _album.CommitSortOrder();
            }
            catch (Exception ex)
            {
                AppLog.Swallowed(ex);
                var context = recyclerView.Context;
                if (context is not null)
                    _ = new Dialogs(context).MessageBox(context.GetString(Resource.String.AppGroupsManage),
                        context.GetString(Resource.String.AppGroupsError), context.GetString(Resource.String.OK));
                DataLoad(false, true, _album.SearchQuery, _album.FilterCategory, _album.FilterNotificationCategory);
            }
        }

        public void OnItemMoved(int fromPosition, int toPosition)
        {
            // Data already moved and UI notified in OnItemMove
        }
        
        /// <summary>
        /// AppsAdapter has no interactive controls that need special handling.
        /// </summary>
        public bool IsInteractiveControlBeingTouched => false;
    }

    public sealed class AppsDiffCallback(List<AppItem> oldList, List<AppItem> newList) : DiffUtil.Callback
    {
        private readonly List<AppItem> _oldList = oldList ?? [];
        private readonly List<AppItem> _newList = newList ?? [];
        private readonly bool _doNotReallyCompare = Math.Abs((oldList?.Count ?? 0) - (newList?.Count ?? 0)) > 100;

        public override int OldListSize => _oldList.Count;
        public override int NewListSize => _newList.Count;

        public override bool AreItemsTheSame(int oldItemPosition, int newItemPosition)
        {
            try
            {
                var oldSpan = CollectionsMarshal.AsSpan(_oldList);
                var newSpan = CollectionsMarshal.AsSpan(_newList);
                
                return oldItemPosition < oldSpan.Length && 
                       newItemPosition < newSpan.Length &&
                       oldSpan[oldItemPosition].ID == newSpan[newItemPosition].ID &&
                       oldSpan[oldItemPosition].PackageName == newSpan[newItemPosition].PackageName;
            }
            catch { return true; }
        }

        public override bool AreContentsTheSame(int oldItemPosition, int newItemPosition)
        {
            if (_doNotReallyCompare) 
                return false;
            
            try
            {
                var oldItem = _oldList[oldItemPosition];
                var newItem = _newList[newItemPosition];
                return oldItem.FolderMembers.Select(app => app.PackageName)
                    .SequenceEqual(newItem.FolderMembers.Select(app => app.PackageName), StringComparer.OrdinalIgnoreCase)
                    && Newtonsoft.Json.JsonConvert.SerializeObject(oldItem)
                        .Equals(Newtonsoft.Json.JsonConvert.SerializeObject(newItem), StringComparison.Ordinal);
            }
            catch { return true; }
        }

        public override Java.Lang.Object? GetChangePayload(int oldItemPosition, int newItemPosition) => 
            base.GetChangePayload(oldItemPosition, newItemPosition);
    }
}
