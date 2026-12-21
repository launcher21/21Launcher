using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Views.Animations;
using AndroidX.CardView.Widget;
using AndroidX.RecyclerView.Widget;
using Launcher21.Helpers;

namespace Launcher21
{
    public sealed class NavigationPlace
    {
        public int SearchID { get; }
        public string Type { get; }
        public string Description { get; }
        public Drawable Image { get; }
        public Color Markercolor { get; }

        public NavigationPlace(int id, string type, string description, Drawable image, Color markercolor)
        {
            SearchID = id;
            Type = type;
            Description = description;
            Image = image;
            Markercolor = markercolor;
        }
    }

    public sealed class NavigationPlacesAlbum : IDisposable
    {
        public event EventHandler<bool>? DataLoaded;
        public event EventHandler<int>? DataCleared;

        private readonly Context _context;
        private List<NavigationPlace> _listItems = [];
        private DateTime _lastLoadTry = DateTime.MinValue;
        private bool _isDisposed;

        public int ItemCount => _listItems.Count;
        public NavigationPlace? this[int i] => i < _listItems.Count ? _listItems[i] : null;

        public NavigationPlacesAlbum(Context appContext)
        {
            _context = appContext ?? throw new ArgumentNullException(nameof(appContext));
        }

        public void Dispose()
        {
            if (_isDisposed) return;
            
            _listItems.Clear();
            _isDisposed = true;
            
            GC.SuppressFinalize(this);
        }

        public void DataLoad()
        {
            if (_isDisposed) return;
            
            try
            {
                LoadData();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void LoadData()
        {
            bool retval = false;
            
            try
            {
                if (_lastLoadTry.AddMinutes(1) < DateTime.Now)
                {
                    _lastLoadTry = DateTime.Now;
                    var newListItems = GetNavigationSearches();
                    
                    if (newListItems.Count > 0)
                    {
                        int itemsToRemove = _listItems.Count;
                        if (itemsToRemove > 0)
                        {
                            _listItems.Clear();
                            DataCleared?.Invoke(this, itemsToRemove);
                        }
                        
                        _listItems.AddRange(newListItems);
                        _listItems.Sort((x, y) => x.SearchID.CompareTo(y.SearchID));
                        retval = true;
                    }
                    
                    DataLoaded?.Invoke(this, retval);
                }
                else
                {
                    DataLoaded?.Invoke(this, _listItems.Count > 0);
                }
            }
            catch (Exception)
            {
                DataLoaded?.Invoke(this, false);
            }
        }

        private List<NavigationPlace> GetNavigationSearches()
        {
            try
            {
                var retList = new List<NavigationPlace>();

                // Helper method to safely create navigation place
                void AddPlace(int id, string type, int stringRes, int drawableRes, Color color)
                {
                    var description = _context.GetString(stringRes);
                    var drawable = _context.GetDrawable(drawableRes);

                    if (!string.IsNullOrEmpty(description) && drawable is not null)
                    {
                        retList.Add(new NavigationPlace(id, type, description, drawable, color));
                    }
                }

                AddPlace(1, "cafe", Resource.String.PlaceCafe, Resource.Drawable.PlaceCafe, Color.Peru);
                AddPlace(2, "restaurant", Resource.String.PlaceRestaurant, Resource.Drawable.PlaceRestaurant, Color.Chocolate);
                AddPlace(3, "bar", Resource.String.PlaceBar, Resource.Drawable.PlaceBar, Color.Firebrick);
                AddPlace(4, "night_club", Resource.String.PlaceClub, Resource.Drawable.PlaceClub, Color.Maroon);
                AddPlace(5, "meal_delivery", Resource.String.PlaceDelivery, Resource.Drawable.PlaceDelivery, Color.DarkOliveGreen);
                AddPlace(6, "meal_takeaway", Resource.String.PlaceTakeAway, Resource.Drawable.PlaceTakeAway, Color.OliveDrab);
                AddPlace(7, "supermarket", Resource.String.PlaceSupermarket, Resource.Drawable.PlaceSupermarket, Color.LightSeaGreen);
                AddPlace(8, "bakery", Resource.String.PlaceBakery, Resource.Drawable.PlaceBakery, Color.Goldenrod);
                AddPlace(9, "store|shopping_mall", Resource.String.PlaceStore, Resource.Drawable.PlaceStore, Color.CornflowerBlue);
                AddPlace(10, "lodging", Resource.String.PlaceHotel, Resource.Drawable.PlaceHotel, Color.Teal);
                AddPlace(11, "campground", Resource.String.PlaceCamping, Resource.Drawable.PlaceCamping, Color.SeaGreen);
                AddPlace(12, "transit_station", Resource.String.PlaceTransit, Resource.Drawable.PlaceBusses, Color.Orange);
                AddPlace(13, "bus_station", Resource.String.PlaceBus, Resource.Drawable.PlaceBus, Color.Coral);
                AddPlace(14, "subway_station|light_rail_station", Resource.String.PlaceSubway, Resource.Drawable.PlaceSubway, Color.DimGray);
                AddPlace(15, "train_station", Resource.String.PlaceTrain, Resource.Drawable.PlaceTrain, Color.DarkOrange);
                AddPlace(16, "taxi_stand", Resource.String.PlaceTaxi, Resource.Drawable.PlaceTaxi, Color.Gold);
                AddPlace(17, "movie_theater", Resource.String.PlaceMovieTheater, Resource.Drawable.PlaceMovieTheater, Color.Black);
                AddPlace(18, "museum", Resource.String.PlaceMuseum, Resource.Drawable.PlaceMuseum, Color.SlateGray);
                AddPlace(19, "park", Resource.String.PlaceForest, Resource.Drawable.PlaceForest, Color.ForestGreen);
                AddPlace(20, "zoo", Resource.String.PlaceZoo, Resource.Drawable.PlaceZoo, Color.Olive);
                AddPlace(21, "tourist_attraction", Resource.String.PlaceAttraction, Resource.Drawable.PlaceAttraction, Color.MidnightBlue);
                AddPlace(22, "stadium", Resource.String.PlaceStadium, Resource.Drawable.PlaceStadium, Color.Turquoise);
                AddPlace(23, "gas_station", Resource.String.PlaceGasStation, Resource.Drawable.PlaceGasStation, Color.SteelBlue);
                AddPlace(24, "parking", Resource.String.PlaceParking, Resource.Drawable.PlaceParking, Color.RoyalBlue);
                AddPlace(25, "car_repair", Resource.String.PlaceRepair, Resource.Drawable.PlaceRepair, Color.DodgerBlue);
                AddPlace(26, "airport", Resource.String.PlaceAirport, Resource.Drawable.PlaceAirport, Color.MediumVioletRed);
                AddPlace(27, "police", Resource.String.PlacePolice, Resource.Drawable.PlacePolice, Color.Navy);
                AddPlace(28, "drugstore", Resource.String.PlaceDrugstore, Resource.Drawable.PlaceDrugstore, Color.Salmon);
                AddPlace(29, "pharmacy", Resource.String.PlacePharmacy, Resource.Drawable.PlacePharmacy, Color.Tomato);
                AddPlace(30, "doctor", Resource.String.PlaceDoctor, Resource.Drawable.PlaceDoctor, Color.Crimson);
                AddPlace(31, "dentist", Resource.String.PlaceDentist, Resource.Drawable.PlaceDentist, Color.OrangeRed);
                AddPlace(32, "hospital", Resource.String.PlaceHospital, Resource.Drawable.PlaceHospital, Color.Red);

                return retList;
            }
            catch (Exception)
            {
                return [];
            }
        }

        public List<NavigationPlace> GetItems() => new(_listItems);
    }

    public sealed class NavigationPlacesAlbumAdapter : RecyclerView.Adapter, IDisposable
    {
        private const int RecyclerViewCacheSize = 25;
        private const int ExpectedMaxSecondsForDataLoad = 2;

        public event EventHandler<bool>? DataSet;
        public event EventHandler<NavigationPlace>? ItemClick;

        private readonly RecyclerViewDataManager _recyclerViewDataManager;
        private readonly SimpleStorage _settings;
        private readonly NavigationPlacesAlbum _dataAlbum;
        private readonly List<NavigationPlace> _dataListLastSet = [];
        
        private CardSize _cardSize = new();
        private bool _isDisposed;

        public override int ItemCount => _dataAlbum?.ItemCount ?? 0;

        public override long GetItemId(int position)
            => _dataAlbum?[position]?.SearchID ?? RecyclerView.NoId;

        public NavigationPlacesAlbumAdapter(Activity contextActivity, RecyclerView recyclerView, int settingsID)
        {
            _settings = new SimpleStorage($"SettingsNavigation{settingsID}");
            _dataAlbum = new NavigationPlacesAlbum(contextActivity);
            HasStableIds = true;

            _recyclerViewDataManager = new RecyclerViewDataManager(
                contextActivity, 
                recyclerView, 
                this, 
                RecyclerViewCacheSize, 
                ExpectedMaxSecondsForDataLoad);

            SubscribeToEvents();
        }

        private void SubscribeToEvents()
        {
            _recyclerViewDataManager.DataSet += OnDataManagerDataSet;
            _dataAlbum.DataLoaded += OnDataLoadFinished;
            _dataAlbum.DataCleared += OnDataCleared;
        }

        private void UnsubscribeFromEvents()
        {
            _recyclerViewDataManager.DataSet -= OnDataManagerDataSet;
            _dataAlbum.DataLoaded -= OnDataLoadFinished;
            _dataAlbum.DataCleared -= OnDataCleared;
        }

        public new void Dispose()
        {
            if (_isDisposed) return;

            UnsubscribeFromEvents();
            _recyclerViewDataManager.Dispose();
            _dataAlbum.Dispose();
            _dataListLastSet.Clear();
            
            _isDisposed = true;
            base.Dispose();
            
            GC.SuppressFinalize(this);
        }

        public void DataLoad(bool forceReload = false, List<string>? filterCategories = null)
        {
            _recyclerViewDataManager.StartDataLoad();
            
            if (_dataAlbum.ItemCount > 0)
            {
                _dataListLastSet.Clear();
                _dataListLastSet.AddRange(_dataAlbum.GetItems().Take(RecyclerViewCacheSize * 2));
            }
            
            _dataAlbum.DataLoad();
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

                _recyclerViewDataManager.WhenLayoutReady(() =>
                {
                    _cardSize = GetCardSize();
                    _recyclerViewDataManager.SetData(_cardSize, success);
                });
            }, "NavigationPlacesAlbumAdapter.OnDataLoadFinished");
        }

        private void OnDataCleared(object? sender, int removedItems)
        {
            TaskTracker.RunOnUiThread(() =>
            {
                _recyclerViewDataManager.ClearViewPool();
            }, "NavigationPlacesAlbumAdapter.OnDataCleared");
        }

        private void OnDataManagerDataSet(object? sender, bool success)
            => DataSet?.Invoke(this, success && _dataAlbum.ItemCount > 0);

        private void CheckDataDiff()
        {
            try
            {
                var currentList = _dataAlbum.GetItems().Take(RecyclerViewCacheSize * 2).ToList();
                var diffResult = DiffUtil.CalculateDiff(new NavigationPlacesDiffCallback(_dataListLastSet, currentList));
                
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

        /// <summary>
        /// Erzwingt Re-Layout der RecyclerView wenn der View wieder sichtbar wird.
        /// </summary>
        public void EnsureItemsVisible()
        {
            _recyclerViewDataManager.RecyclerView.Post(() => _recyclerViewDataManager.ForceRecyclerViewRefresh());
        }

        private CardSize GetCardSize()
        {
            try
            {
                var recyclerViewSize = new System.Drawing.Size(
                    _recyclerViewDataManager.RecyclerView.Width, 
                    _recyclerViewDataManager.RecyclerView.Height);
                
                if (recyclerViewSize.Width == 0 || recyclerViewSize.Height == 0)
                {
                    recyclerViewSize = AppDimension.GetReferenceRecyclerViewSize();
                }

                return new CardSize(
                    new Android.Util.Size(recyclerViewSize.Width, recyclerViewSize.Height),
                    _dataAlbum.ItemCount,
                    _settings.Get("NavigationMapCardsItemSize", 3),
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
                .Inflate(Resource.Layout.NavigationSearchCard, parent, false)!;
            return new NavigationPlacesViewHolder(itemView, OnClick);
        }

        public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
        {
            if (holder is not NavigationPlacesViewHolder vh)
                return;

            var place = _dataAlbum[position];
            if (place is null)
                return;

            try
            {
                var layoutParams = vh.NavigationPlaceCardView.LayoutParameters;
                if (layoutParams is not null)
                {
                    layoutParams.Height = _cardSize.CardHeight;
                }

                int halfGap = (AppLayout.AppStyle?.CardMargin ?? 0) / 2;
                vh.NavigationPlaceCardView.SetPadding(halfGap, halfGap, halfGap, halfGap);
                if (vh.NavigationPlaceCardView.GetChildAt(0) is NeoRectView placeShape && AppLayout.AppStyle is not null)
                    AppLayout.SetNeoShapeStyle(placeShape, AppLayout.AppStyle.CardColorBackground,
                        elementSize: Math.Min(_cardSize.CardWidth, _cardSize.CardHeight));
                AppLayout.SetTextViewStyle(vh.Description);

                vh.NavigationPlaceButton.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle?.ColorText ?? Color.White);
                vh.NavigationPlaceButton.SetImageResource(Resource.Drawable.AppArt);
                vh.Description.Text = place.Description;
                vh.NavigationPlaceButton.SetImageDrawable(place.Image);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void OnClick(ImageButton clickedButton, int position)
        {
            try
            {
                var place = _dataAlbum[position];
                if (place is not null)
                {
                    ItemClick?.Invoke(this, place);
                    PlayClickAnimation(clickedButton);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void PlayClickAnimation(ImageButton button)
        {
            try
            {
                var animation = AnimationUtils.LoadAnimation(Android.App.Application.Context, Resource.Animation.bounce);
                if (animation is not null)
                {
                    button.Animation?.Reset();
                    button.StartAnimation(animation);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }

    public sealed class NavigationPlacesDiffCallback : DiffUtil.Callback
    {
        private readonly List<NavigationPlace> _oldList;
        private readonly List<NavigationPlace> _newList;

        public override int OldListSize => _oldList.Count;
        public override int NewListSize => _newList.Count;

        public NavigationPlacesDiffCallback(List<NavigationPlace> oldList, List<NavigationPlace> newList)
        {
            _oldList = oldList ?? [];
            _newList = newList ?? [];
        }

        public override bool AreItemsTheSame(int oldItemPosition, int newItemPosition)
        {
            try
            {
                if (oldItemPosition < 0 || oldItemPosition >= _oldList.Count) return false;
                if (newItemPosition < 0 || newItemPosition >= _newList.Count) return false;

                return _oldList[oldItemPosition].SearchID == _newList[newItemPosition].SearchID 
                    && _oldList[oldItemPosition].Description == _newList[newItemPosition].Description;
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
                if (oldItemPosition < 0 || oldItemPosition >= _oldList.Count) return false;
                if (newItemPosition < 0 || newItemPosition >= _newList.Count) return false;

                return Newtonsoft.Json.JsonConvert.SerializeObject(_oldList[oldItemPosition])
                    .Equals(Newtonsoft.Json.JsonConvert.SerializeObject(_newList[newItemPosition]), 
                        StringComparison.Ordinal);
            }
            catch (Exception)
            {
                return true;
            }
        }

        public override Java.Lang.Object? GetChangePayload(int oldItemPosition, int newItemPosition) =>
            base.GetChangePayload(oldItemPosition, newItemPosition);
    }

    public sealed class NavigationPlacesViewHolder : RecyclerView.ViewHolder
    {
        public FrameLayout NavigationPlaceCardView { get; }
        public ImageButton NavigationPlaceButton { get; }
        public TextView Description { get; }

        public NavigationPlacesViewHolder(View itemView, Action<ImageButton, int> listener) : base(itemView)
        {
            NavigationPlaceCardView = itemView.FindViewById<FrameLayout>(Resource.Id.cardViewNavigationSearch)!;
            NavigationPlaceButton = itemView.FindViewById<ImageButton>(Resource.Id.imageButtonNavigationSearch)!;
            Description = itemView.FindViewById<TextView>(Resource.Id.textViewNavigationSearchDescription)!;
            
            NavigationPlaceButton.Click += (sender, e) => listener(NavigationPlaceButton, LayoutPosition);
            itemView.Click += (sender, e) => listener(NavigationPlaceButton, LayoutPosition);
        }
    }
}
