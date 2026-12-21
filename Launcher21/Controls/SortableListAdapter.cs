using Android.Views;
using AndroidX.CardView.Widget;
using AndroidX.RecyclerView.Widget;

namespace Launcher21
{
    public sealed class SortableListItem
    {
        public int ID { get; }
        public string Title { get; }
        public int ImageID { get; }
        public bool Enabled { get; set; }

        public SortableListItem(int id, string title, int imageID, bool enabled = true)
        {
            ID = id;
            Title = title ?? throw new ArgumentNullException(nameof(title));
            ImageID = imageID;
            Enabled = enabled;
        }
    }

    public sealed class SortableListAlbum
    {
        private readonly List<SortableListItem> _listItems;

        public int ItemsCount => _listItems.Count;

        public SortableListItem? this[int i] => 
            i >= 0 && i < _listItems.Count ? _listItems[i] : null;

        public SortableListAlbum(List<SortableListItem>? listItems)
        {
            _listItems = listItems ?? [];
        }

        public List<SortableListItem> GetItems() => [.. _listItems];

        public void Remove(int position)
        {
            if (position >= 0 && position < _listItems.Count)
            {
                _listItems.RemoveAt(position);
            }
        }

        public void Move(int fromPosition, int toPosition)
        {
            if (fromPosition == toPosition || 
                fromPosition < 0 || fromPosition >= _listItems.Count ||
                toPosition < 0 || toPosition >= _listItems.Count)
            {
                return;
            }

            var item = _listItems[fromPosition];
            _listItems.RemoveAt(fromPosition);
            _listItems.Insert(toPosition, item);
        }
    }

    public sealed class SortableListAlbumAdapter : RecyclerView.Adapter, ItemTouchHelperAdapter
    {
        public event EventHandler<SortableListItem>? ItemClick;
        public event EventHandler<SortableListAlbum>? OrderChanged;

        private readonly SortableListAlbum _dataAlbum;
        private RecyclerView? _recyclerView;

        public int CardHeight { get; set; } = 150;
        public override int ItemCount => _dataAlbum?.ItemsCount ?? 0;

        public override long GetItemId(int position)
            => _dataAlbum?[position]?.ID ?? RecyclerView.NoId;

        public SortableListAlbumAdapter(SortableListAlbum sortableListAlbum)
        {
            _dataAlbum = sortableListAlbum ?? throw new ArgumentNullException(nameof(sortableListAlbum));
            HasStableIds = true;
        }

        public override void OnAttachedToRecyclerView(RecyclerView recyclerView)
        {
            base.OnAttachedToRecyclerView(recyclerView);
            _recyclerView = recyclerView;
        }

        public override void OnDetachedFromRecyclerView(RecyclerView recyclerView)
        {
            base.OnDetachedFromRecyclerView(recyclerView);
            _recyclerView = null;
        }

        public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
        {
            var itemView = LayoutInflater.From(parent.Context)!
                .Inflate(Resource.Layout.SortableListCard, parent, false)!;
            return new SortableListViewHolder(itemView, OnClick);
        }

        public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
        {
            if (holder is not SortableListViewHolder vh || _dataAlbum[position] is not { } item)
                return;

            try
            {
                ConfigureCardLayout(vh);
                ConfigureCardContent(vh, item, CardHeight);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ConfigureCardLayout(SortableListViewHolder vh)
        {
            if (vh.SortableListCardView.LayoutParameters is null || AppLayout.AppSize is null)
                return;

            int margin = AppLayout.AppSize.LayoutBaseSize / 2;
            var layoutParams = new CardView.LayoutParams(vh.SortableListCardView.LayoutParameters!)
            {
                TopMargin = margin,
                BottomMargin = margin,
                LeftMargin = margin,
                RightMargin = margin,
                Height = CardHeight
            };
            vh.SortableListCardView.LayoutParameters = layoutParams;
        }

        private static void ConfigureCardContent(SortableListViewHolder vh, SortableListItem item, int tileSize = 0)
        {
            vh.Title.Text = item.Title;
            vh.IconButton.SetImageResource(item.ImageID);

            if (AppLayout.AppStyle is not null)
            {
            AppLayout.SetCardViewStyle(vh.SortableListCardView, true, false, 
                AppLayout.AppStyle.ColorAccentAlternativ, tileSize);
            AppLayout.SetTextViewStyle(vh.Title);
            vh.IconButton.SetColorFilter(AppLayout.AppStyle.ColorText);
            }
            
            vh.Disabled.Visibility = item.Enabled ? ViewStates.Gone : ViewStates.Visible;
        }

        public RecyclerView.Adapter GetAdapter() => this;

        private void OnClick(int position)
        {
            if (_dataAlbum[position] is { } item)
            {
                ItemClick?.Invoke(this, item);
            }
        }

        public void OnLongClick(int position)
        {
            // Placeholder for future implementation
        }

        public void OnItemDismiss(int position)
        {
            _dataAlbum.Remove(position);
            if (_recyclerView is not null)
                _recyclerView.Post(() => NotifyItemRemoved(position));
            else
                NotifyItemRemoved(position);
        }

        public void OnItemMove(int fromPosition, int toPosition)
        {
            if (_recyclerView is not null)
                _recyclerView.Post(() => NotifyItemMoved(fromPosition, toPosition));
            else
                NotifyItemMoved(fromPosition, toPosition);
        }

        public void OnItemMoved(int fromPosition, int toPosition)
        {
            _dataAlbum.Move(fromPosition, toPosition);
            OrderChanged?.Invoke(this, _dataAlbum);
        }
        
        /// <summary>
        /// SortableList has no interactive controls that need special handling.
        /// </summary>
        public bool IsInteractiveControlBeingTouched => false;

        public void SetEnabled(int id, bool enabled)
        {
            for (int i = 0; i < _dataAlbum.ItemsCount; i++)
            {
                var item = _dataAlbum[i];
                if (item?.ID == id)
                {
                    item.Enabled = enabled;
                    if (_recyclerView is not null)
                        _recyclerView.Post(() => NotifyItemChanged(i));
                    else
                        NotifyItemChanged(i);
                    break;
                }
            }
        }
    }

    public sealed class SortableListDiffCallback : DiffUtil.Callback
    {
        private readonly List<SortableListItem> _oldList;
        private readonly List<SortableListItem> _newList;

        public override int OldListSize => _oldList.Count;
        public override int NewListSize => _newList.Count;

        public SortableListDiffCallback(List<SortableListItem> oldList, List<SortableListItem> newList)
        {
            _oldList = oldList ?? [];
            _newList = newList ?? [];
        }

        public override bool AreItemsTheSame(int oldItemPosition, int newItemPosition)
        {
            try
            {
                if (oldItemPosition >= _oldList.Count || newItemPosition >= _newList.Count)
                    return false;

                return _oldList[oldItemPosition].ID == _newList[newItemPosition].ID &&
                       _oldList[oldItemPosition].Title == _newList[newItemPosition].Title;
            }
            catch (Exception)
            {
                return true;
            }
        }

        public override bool AreContentsTheSame(int oldItemPosition, int newItemPosition)
        {
            try
            {
                if (oldItemPosition >= _oldList.Count || newItemPosition >= _newList.Count)
                    return false;

                string oldJson = Newtonsoft.Json.JsonConvert.SerializeObject(_oldList[oldItemPosition]);
                string newJson = Newtonsoft.Json.JsonConvert.SerializeObject(_newList[newItemPosition]);
                
                return oldJson.Equals(newJson, StringComparison.Ordinal);
            }
            catch (Exception)
            {
                return true;
            }
        }

        public override Java.Lang.Object? GetChangePayload(int oldItemPosition, int newItemPosition) =>
            base.GetChangePayload(oldItemPosition, newItemPosition);
    }

    public sealed class SortableListViewHolder : RecyclerView.ViewHolder
    {
        public CardView SortableListCardView { get; }
        public ImageButton IconButton { get; }
        public TextView Title { get; }
        public View Disabled { get; }

        public SortableListViewHolder(View itemView, Action<int> listener) : base(itemView)
        {
            SortableListCardView = itemView.FindViewById<CardView>(Resource.Id.cardViewSortableList)!;
            IconButton = itemView.FindViewById<ImageButton>(Resource.Id.imageButtonSortableList)!;
            Title = itemView.FindViewById<TextView>(Resource.Id.textViewSortableListTitle)!;
            Disabled = itemView.FindViewById<View>(Resource.Id.spaceSortableListDisabled)!;
            
            IconButton.Click += (sender, e) => listener(LayoutPosition);
            itemView.Click += (sender, e) => listener(LayoutPosition);
        }
    }
}
