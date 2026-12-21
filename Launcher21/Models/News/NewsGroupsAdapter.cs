using Android.Content;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Views;
using Android.Views.Animations;
using AndroidX.RecyclerView.Widget;
using System.Runtime.InteropServices;
using Launcher21.Helpers;

namespace Launcher21
{
    public sealed class NewsGroup
    {
        public int GroupID { get; }
        public string Type { get; }
        public string Description { get; set; }
        public Drawable Image { get; }
        public bool Selected { get; set; }

        public NewsGroup(int id, string type, string description, Drawable image, bool isSelected = false)
        {
            GroupID = id;
            Type = type;
            Description = description;
            Image = image;
            Selected = isSelected;
        }
    }

    public sealed class NewsGroupsAlbum
    {
        public event EventHandler<bool>? DataLoaded;
#pragma warning disable CS0067 // Event is never used
        public event EventHandler<int>? DataCleared;
        public event EventHandler<int>? ElementRemoved;
#pragma warning restore CS0067
        public event EventHandler<int>? ElementChanged;
        
        private readonly SimpleStorage _settings;
        private List<NewsGroup> _listItems = [];

        public int ItemCount => _listItems.Count;
        public NewsGroup? this[int i] => i < _listItems.Count ? _listItems[i] : null;

        public NewsGroupsAlbum(SimpleStorage settings)
        {
            _settings = settings;
        }

        public void DataLoad(List<string>? selectedGroups = null)
        {
            bool result = false;
            
            try
            {
                selectedGroups ??= LoadSelected();
                _listItems.Clear();
                _listItems = GetNewsGroups(selectedGroups);
                _listItems.Sort((x, y) => x.GroupID.CompareTo(y.GroupID));
                
                result = _listItems.Count > 0;
                CheckAllItemLabel();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            finally
            {
                DataLoaded?.Invoke(this, result);
            }
        }

        private List<NewsGroup> GetNewsGroups(List<string> selectedGroups)
        {
            try
            {
                var context = Android.App.Application.Context!;
                var resources = context.Resources!;
                var retList = new List<NewsGroup>
                {
                    new(0, "all", resources.GetString(Resource.String.NewsAll)!, 
                        context.GetDrawable(Resource.Drawable.NewsAll)!, false)
                };

                AddGroupIfEnabled(retList, selectedGroups, "InfoNewsTop", 1, "topnews", Resource.String.NewsTop, Resource.Drawable.NewsTop);
                AddGroupIfEnabled(retList, selectedGroups, "InfoNewsSport", 2, "sport", Resource.String.NewsSport, Resource.Drawable.NewsSport);
                AddGroupIfEnabled(retList, selectedGroups, "InfoNewsPolitics", 3, "politics", Resource.String.NewsPolitics, Resource.Drawable.NewsPolitics);
                AddGroupIfEnabled(retList, selectedGroups, "InfoNewsEconomy", 4, "economy", Resource.String.NewsEconomy, Resource.Drawable.NewsEconomy);
                AddGroupIfEnabled(retList, selectedGroups, "InfoNewsTechnology", 5, "technology", Resource.String.NewsTechnology, Resource.Drawable.NewsTechnology);
                AddGroupIfEnabled(retList, selectedGroups, "InfoNewsPanorama", 6, "panorama", Resource.String.NewsPanorama, Resource.Drawable.NewsPanorama);
                AddGroupIfEnabled(retList, selectedGroups, "InfoNewsCulture", 7, "culture", Resource.String.NewsCulture, Resource.Drawable.NewsCulture);

                return retList;
            }
            catch { return []; }
        }

        private void AddGroupIfEnabled(List<NewsGroup> list, List<string> selectedGroups, 
            string settingKey, int id, string type, int nameResId, int drawableResId)
        {
            if (!_settings.Get(settingKey, true)) 
                return;

            var resources = Android.App.Application.Context!.Resources!;
            var context = Android.App.Application.Context!;
            list.Add(new NewsGroup(
                id, 
                type, 
                resources.GetString(nameResId)!, 
                context.GetDrawable(drawableResId)!, 
                selectedGroups.Contains(type)));
        }

        public List<NewsGroup> GetItems() => new(_listItems);

        public void SwitchSelected(int groupId)
        {
            try
            {
                if (groupId == 0)
                {
                    bool newVal = !AllItemsSelected();
                    for (int i = 1; i < ItemCount; i++)
                    {
                        if (_listItems[i].Selected != newVal)
                        {
                            _listItems[i].Selected = newVal;
                            ElementChanged?.Invoke(this, i);
                        }
                    }
                }
                else
                {
                    for (int i = 0; i < ItemCount; i++)
                    {
                        if (_listItems[i].GroupID == groupId)
                        {
                            _listItems[i].Selected = !_listItems[i].Selected;
                            ElementChanged?.Invoke(this, i);
                            break;
                        }
                    }
                }
                
                CheckAllItemLabel();
                SaveSelected();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SaveSelected()
        {
            try
            {
                var selectedTypes = _listItems
                    .Skip(1)
                    .Where(item => item.Selected)
                    .Select(item => item.Type);
                
                _settings.Put("NewsGroupsSelected", string.Join(",", selectedTypes));
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private List<string> LoadSelected()
        {
            try
            {
                string savedList = _settings.Get("NewsGroupsSelected", 
                    "topnews,panorama,sport,politics,economy,technology,culture");
                return [.. savedList.Split(',')];
            }
            catch { return []; }
        }

        private void CheckAllItemLabel()
        {
            try
            {
                if (_listItems.Count == 0) 
                    return;

                var resources = Android.App.Application.Context!.Resources!;
                _listItems[0].Description = AllItemsSelected()
                    ? resources.GetString(Resource.String.NewsNone)!
                    : resources.GetString(Resource.String.NewsAll)!;
                
                ElementChanged?.Invoke(this, 0);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private bool AllItemsSelected()
        {
            try
            {
                var span = CollectionsMarshal.AsSpan(_listItems);
                for (int i = 1; i < span.Length; i++)
                {
                    if (!span[i].Selected)
                        return false;
                }
                return true;
            }
            catch { return false; }
        }
    }

    public sealed class NewsGroupsAlbumAdapter : RecyclerView.Adapter
    {
        private const int RecyclerViewCacheSize = 10;
        private const int ExpectedMaxSecondsForDataLoad = 2;

        public event EventHandler<bool>? DataSet;
        public event EventHandler<List<string>>? SelectionChange;

        private readonly RecyclerViewDataManager _recyclerViewDataManager;
        private readonly NewsGroupsAlbum _dataAlbum;
        private CardSize _cardSize = new();
        private List<NewsGroup> _dataListLastSet = [];

        public override int ItemCount => _dataAlbum.ItemCount;

        public override long GetItemId(int position)
            => _dataAlbum[position]?.GroupID ?? RecyclerView.NoId;

        public NewsGroupsAlbumAdapter(Activity contextActivity, SimpleStorage settings, RecyclerView recyclerView)
        {
            _dataAlbum = new NewsGroupsAlbum(settings);
            HasStableIds = true;
            _recyclerViewDataManager = new RecyclerViewDataManager(
                contextActivity, recyclerView, this, RecyclerViewCacheSize, ExpectedMaxSecondsForDataLoad);

            SubscribeToEvents();
        }

        private void SubscribeToEvents()
        {
            _recyclerViewDataManager.DataSet += DataManagerDataSet;
            _dataAlbum.DataLoaded += DataLoadFinished;
            _dataAlbum.DataCleared += DataCleared;
            _dataAlbum.ElementChanged += ItemChanged;
            _dataAlbum.ElementRemoved += ItemRemoved;
        }

        private void UnsubscribeFromEvents()
        {
            _recyclerViewDataManager.DataSet -= DataManagerDataSet;
            _dataAlbum.DataLoaded -= DataLoadFinished;
            _dataAlbum.DataCleared -= DataCleared;
            _dataAlbum.ElementChanged -= ItemChanged;
            _dataAlbum.ElementRemoved -= ItemRemoved;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                UnsubscribeFromEvents();
                _recyclerViewDataManager.Dispose();
                _dataListLastSet.Clear();
            }
            base.Dispose(disposing);
        }

        public void DataLoad()
        {
            _recyclerViewDataManager.StartDataLoad();
            
            if (_dataAlbum.ItemCount > 0)
            {
                _dataListLastSet = _dataAlbum.GetItems().Take(RecyclerViewCacheSize * 2).ToList();
            }
            
            _dataAlbum.DataLoad();
        }

        private void DataLoadFinished(object? sender, bool success)
        {
            TaskTracker.RunOnUiThread(() =>
            {
                if (!success)
                {
                    DataSet?.Invoke(this, false);
                    return;
                }

                CheckDataDiff();

                _recyclerViewDataManager.WhenLayoutReady(() =>
                {
                    _cardSize = GetCardSize();
                    _recyclerViewDataManager.SetData(_cardSize, success);
                });
            }, "NewsGroupsAlbumAdapter.DataLoadFinished");
        }

        private void DataCleared(object? sender, int removedItems)
        {
            TaskTracker.RunOnUiThread(() =>
            {
                _recyclerViewDataManager.ClearViewPool();
            }, "NewsGroupsAlbumAdapter.DataCleared");
        }

        private void ItemChanged(object? sender, int changedItem)
        {
            _recyclerViewDataManager.RecyclerView.Post(() =>
            {
                try
                {
                    NotifyItemChanged(changedItem);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        private void ItemRemoved(object? sender, int removedItem)
        {
            _recyclerViewDataManager.RecyclerView.Post(() =>
            {
                try
                {
                    NotifyItemRemoved(removedItem);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        private void DataManagerDataSet(object? sender, bool success)
            => DataSet?.Invoke(this, success);

        private void CheckDataDiff()
        {
            try
            {
                var currentList = _dataAlbum.GetItems().Take(RecyclerViewCacheSize * 2).ToList();
                var diffResult = DiffUtil.CalculateDiff(new NewsGroupDiffCallback(_dataListLastSet, currentList));
                _dataListLastSet.Clear();
                _dataListLastSet.AddRange(currentList);
                diffResult.DispatchUpdatesTo(this);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void RecyclerViewReload(bool dataChanged = false, int jumpToPosition = -1)
        {
            _cardSize = GetCardSize();
            _recyclerViewDataManager.Reload(_cardSize, dataChanged, jumpToPosition);
        }

        private CardSize GetCardSize()
        {
            try
            {
                var recyclerViewSize = new System.Drawing.Size(
                    _recyclerViewDataManager.RecyclerView.Width,
                    _recyclerViewDataManager.RecyclerView.Height);

                if (recyclerViewSize.Width == 0 || recyclerViewSize.Height == 0)
                    recyclerViewSize = AppDimension.GetReferenceRecyclerViewSize();

                return new CardSize(
                    new Android.Util.Size(recyclerViewSize.Width, recyclerViewSize.Height),
                    _dataAlbum.ItemCount, 3, false, minItemsPerRow: 4);
            }
            catch { return new CardSize(); }
        }

        public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
        {
            var itemView = LayoutInflater.From(parent.Context)!
                .Inflate(Resource.Layout.InfoNewsGroupCard, parent, false)!;
            return new NewsGroupsViewHolder(itemView, OnClick);
        }

        public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
        {
            if (holder is not NewsGroupsViewHolder vh)
                return;

            var newsGroup = _dataAlbum[position];
            if (newsGroup is null)
                return;

            ConfigureCardView(vh, newsGroup, position);
            ConfigureButton(vh, newsGroup, position);
        }

        private void ConfigureCardView(NewsGroupsViewHolder vh, NewsGroup newsGroup, int position)
        {
            vh.NewsGroupCardView.Tag = newsGroup.Selected ? 1 : 0;
            vh.NewsGroupCardView.LayoutParameters!.Height = _cardSize.CardHeight;

            int halfGap = AppLayout.AppStyle!.CardMargin / 2;
            vh.NewsGroupCardView.SetPadding(halfGap, halfGap, halfGap, halfGap);
            vh.NewsGroupShape.Tag = newsGroup.Selected ? "1" : null;
            AppLayout.SetNeoShapeStyle(vh.NewsGroupShape, AppLayout.AppStyle.CardColorBackground, newsGroup.Selected,
                Math.Min(_cardSize.CardWidth, _cardSize.CardHeight));

            bool accentLabel = position == 0 || (newsGroup.Selected && AppLayout.AppStyle?.CardElevation == true);
            vh.Description.Tag = accentLabel ? "coloraccent" : null;
            AppLayout.SetTextViewStyle(vh.Description);
            vh.Description.Text = newsGroup.Description;
        }

        private void ConfigureButton(NewsGroupsViewHolder vh, NewsGroup newsGroup, int position)
        {
            if (AppLayout.AppStyle is null)
                return;

            var tintColor = position == 0 
                ? AppLayout.AppStyle.ColorAccent 
                : AppLayout.AppStyle.ColorText;

            vh.NewsGroupButton.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(tintColor);
            vh.NewsGroupButton.Tag = position == 0 ? "coloraccent" : null;

            vh.NewsGroupButton.SetImageResource(Resource.Drawable.Blank);
            vh.NewsGroupButton.SetImageDrawable(newsGroup.Image);
        }

        public List<string> GetSelected()
        {
            try
            {
                return _dataAlbum.GetItems()
                    .Skip(1)
                    .Where(item => item.Selected)
                    .Select(item => item.Type)
                    .ToList();
            }
            catch { return []; }
        }

        private void OnClick(ImageButton sender, int position)
        {
            try
            {
                CardClickedAnimation(sender);

                new Handler(Looper.MainLooper!).PostDelayed(() =>
                {
                    try
                    {
                        var newsGroup = _dataAlbum[position];
                        if (newsGroup is not null)
                        {
                            _dataAlbum.SwitchSelected(newsGroup.GroupID);
                            _recyclerViewDataManager.Refresh();

                            // Workaround: force layout refresh so changed selection states become visible
                            _recyclerViewDataManager.RecyclerView.Post(
                                () => _recyclerViewDataManager.ForceRecyclerViewRefresh());

                            SelectionChange?.Invoke(this, GetSelected());
                        }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }, 250);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void CardClickedAnimation(ImageButton newsGroupButton)
        {
            try
            {
                var animation = AnimationUtils.LoadAnimation(
                    Android.App.Application.Context, Resource.Animation.bounce);
                
                newsGroupButton.Animation?.Reset();
                newsGroupButton.StartAnimation(animation!);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }

    public sealed class NewsGroupDiffCallback : DiffUtil.Callback
    {
        private readonly List<NewsGroup> _oldList;
        private readonly List<NewsGroup> _newList;

        public override int OldListSize => _oldList.Count;
        public override int NewListSize => _newList.Count;

        public NewsGroupDiffCallback(List<NewsGroup> oldList, List<NewsGroup> newList)
        {
            _oldList = oldList;
            _newList = newList;
        }

        public override bool AreItemsTheSame(int oldItemPosition, int newItemPosition)
        {
            try
            {
                var oldSpan = CollectionsMarshal.AsSpan(_oldList);
                var newSpan = CollectionsMarshal.AsSpan(_newList);

                return oldItemPosition < oldSpan.Length &&
                       newItemPosition < newSpan.Length &&
                       oldSpan[oldItemPosition].GroupID == newSpan[newItemPosition].GroupID &&
                       oldSpan[oldItemPosition].Image == newSpan[newItemPosition].Image;
            }
            catch { return true; }
        }

        public override bool AreContentsTheSame(int oldItemPosition, int newItemPosition)
        {
            try
            {
                return Newtonsoft.Json.JsonConvert.SerializeObject(_oldList[oldItemPosition])
                    .Equals(Newtonsoft.Json.JsonConvert.SerializeObject(_newList[newItemPosition]), 
                        StringComparison.Ordinal);
            }
            catch { return true; }
        }

        public override Java.Lang.Object? GetChangePayload(int oldItemPosition, int newItemPosition) =>
            base.GetChangePayload(oldItemPosition, newItemPosition);
    }

    public sealed class NewsGroupsViewHolder : RecyclerView.ViewHolder
    {
        public FrameLayout NewsGroupCardView { get; }
        public NeoRectView NewsGroupShape { get; }
        public ImageButton NewsGroupButton { get; }
        public TextView Description { get; }

        public NewsGroupsViewHolder(View itemView, Action<ImageButton, int> listener) : base(itemView)
        {
            NewsGroupCardView = itemView.FindViewById<FrameLayout>(Resource.Id.cardViewNewsGroup)!;
            NewsGroupShape = itemView.FindViewById<NeoRectView>(Resource.Id.neoRectNewsGroup)!;
            NewsGroupButton = itemView.FindViewById<ImageButton>(Resource.Id.imageButtonNewsGroup)!;
            Description = itemView.FindViewById<TextView>(Resource.Id.textViewNewsGroupDescription)!;
            
            NewsGroupButton.Click += (sender, e) => listener(NewsGroupButton, LayoutPosition);
            itemView.Click += (sender, e) => listener(NewsGroupButton, LayoutPosition);
        }
    }
}