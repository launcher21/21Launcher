using Android.Views;
using AndroidX.RecyclerView.Widget;

namespace Launcher21
{
    /// <summary>
    /// Drag-and-drop list for the order and visibility of the device category tabs.
    /// Uses the existing keys "FunctionsOrder" (ids 1-5) and "Devices{Key}" (visibility).
    /// </summary>
    internal sealed class DevicesTabOrderAdapter : RecyclerView.Adapter, ItemTouchHelperAdapter
    {
        private sealed record Entry(int Id, string Key, int Title);

        private static readonly Entry[] Entries =
        [
            new(1, "DevicesOverview", Resource.String.Overview),
            new(2, "DevicesLights", Resource.String.Lights),
            new(3, "DevicesSwitches", Resource.String.Switches),
            new(4, "DevicesClimate", Resource.String.Climate),
            new(5, "DevicesSensors", Resource.String.Sensors)
        ];

        private readonly SimpleStorage _settings;
        private readonly Action _changed;
        private readonly List<Entry> _items = [];
        private ItemTouchHelper? _touchHelper;

        public DevicesTabOrderAdapter(SimpleStorage settings, Action changed)
        {
            _settings = settings;
            _changed = changed;
            foreach (var val in _settings.Get("FunctionsOrder", "1,2,3,4,5").Split(','))
            {
                if (int.TryParse(val, out int id) && Entries.FirstOrDefault(e => e.Id == id) is { } entry && !_items.Contains(entry))
                    _items.Add(entry);
            }
            if (!_items.Contains(Entries[0])) _items.Insert(0, Entries[0]);
            _items.AddRange(Entries.Where(e => !_items.Contains(e)));
            HasStableIds = true;
        }

        public void Attach(RecyclerView recyclerView)
        {
            _touchHelper = new ItemTouchHelper(new SimpleItemTouchHelperCallback(this));
            _touchHelper.AttachToRecyclerView(recyclerView);
        }

        private Entry ItemAt(int position) => _items[position];

        public override int ItemCount => _items.Count;

        public override long GetItemId(int position) => ItemAt(position).Id;

        public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
        {
            var view = LayoutInflater.From(parent.Context)!.Inflate(Resource.Layout.SettingsDevicesTabOrderItem, parent, false)!;
            var holder = new Holder(view);
            holder.Visible.Click += (_, _) =>
            {
                if (holder.BindingAdapterPosition is int pos && pos >= 0 && pos < ItemCount)
                {
                    var entry = ItemAt(pos);
                    bool visible = !_settings.Get(entry.Key, true);
                    _settings.Put(entry.Key, visible);
                    SetVisibleIcon(holder.Visible, visible);
                    _changed();
                }
            };
            holder.Drag.Touch += (_, e) =>
            {
                if (e.Event?.Action == MotionEventActions.Down) _touchHelper?.StartDrag(holder);
                e.Handled = false;
            };
            return holder;
        }

        public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
        {
            if (holder is not Holder vh) return;
            var entry = ItemAt(position);
            vh.Title.Text = vh.ItemView.Context?.GetString(entry.Title);
            SetVisibleIcon(vh.Visible, _settings.Get(entry.Key, true));
            if (AppLayout.AppStyle is not null)
            {
                vh.Title.SetTextColor(AppLayout.AppStyle.ColorText);
                vh.Drag.SetColorFilter(AppLayout.AppStyle.ColorText);
                vh.Visible.SetColorFilter(AppLayout.AppStyle.ColorText);
            }
        }

        private static void SetVisibleIcon(ImageButton button, bool visible)
        {
            button.SetImageResource(visible ? Resource.Drawable.devicevisible : Resource.Drawable.devicevisibleoff);
            button.Alpha = visible ? 1f : 0.5f;
        }

        public void OnItemMove(int fromPosition, int toPosition) => NotifyItemMoved(fromPosition, toPosition);

        public void OnItemMoved(int fromPosition, int toPosition)
        {
            if (fromPosition == toPosition || fromPosition < 0 || toPosition < 0 || fromPosition >= _items.Count || toPosition >= _items.Count) return;
            var item = _items[fromPosition];
            _items.RemoveAt(fromPosition);
            _items.Insert(toPosition, item);
            _settings.Put("FunctionsOrder", string.Join(",", _items.Select(e => e.Id)));
            _changed();
        }

        public void OnItemDismiss(int position) { }

        public void OnLongClick(int position) { }

        public bool IsInteractiveControlBeingTouched => false;

        private sealed class Holder : RecyclerView.ViewHolder
        {
            public TextView Title { get; }
            public ImageButton Visible { get; }
            public ImageView Drag { get; }

            public Holder(View view) : base(view)
            {
                Title = view.FindViewById<TextView>(Resource.Id.textViewDevicesTabOrderTitle)!;
                Visible = view.FindViewById<ImageButton>(Resource.Id.imageButtonDevicesTabOrderVisible)!;
                Drag = view.FindViewById<ImageView>(Resource.Id.imageViewDevicesTabOrderDrag)!;
            }
        }
    }
}
