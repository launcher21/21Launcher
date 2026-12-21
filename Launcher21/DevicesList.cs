using Android.Views;
using AndroidX.RecyclerView.Widget;
using Launcher21.Models.Devices;
using System.Drawing;

namespace Launcher21
{
    public partial class DevicesList : AndroidX.Fragment.App.Fragment
    {
        private const int DataRefreshIntervalSeconds = 30;

        public event EventHandler<double>? DisableViewPager;

        private ModuleParentPageInfo myParentPage = null!;
        private SimpleStorage mySettings = null!;
        private DevicesView _viewType;

        private View myView = null!;
        private Size myViewSize;
        private bool myViewIsDrawn = false;
        private AppLayout.AppModuleFrameStyle myViewFrameStyle = AppLayout.AppModuleFrameStyle.single;

        private bool FavoritesPrefered = false;
        private DeviceAlbumAdapter myDataAdapter = null!;
        private System.Timers.Timer? _pollingTimer;
        private readonly object _pollSync = new();
        private bool _pollInProgress = false;
        private DateTime _lastPollStarted = DateTime.MinValue;
        private static readonly TimeSpan PollMinInterval = TimeSpan.FromSeconds(2);

        // Flags to prevent SeekBar updates while user is dragging
        private bool _isDraggingBrightness = false;
        private bool _isDraggingTRVTemperature = false;
        private bool _isRecalculatingThumbPosition = false;

        // Guard against opening a dialog twice when the user taps quickly
        private bool _isDialogOpen = false;

        // Suppress intermediate layout passes during data reload
        private bool _isReloading = false;
        private bool _pendingReloadShow = false;

        private DateTime UpdateLastTime = DateTime.MinValue;
        private DateTime UpdateLastTry = DateTime.MinValue;

        private bool VisibleToUser = false;
        private bool isInitilizing = false;
        private bool isInitilized = false;
        private bool _needsReload = false;

        private Android.Graphics.Color LastSetColor = Android.Graphics.Color.White;
        private int LastSetWhiteIntensity = 0;

        private static int GetMiredsForColor(Android.Graphics.Color color)
            => Launcher21.Models.Devices.DataPoolDevices.GetWhiteToneMireds(color);
        
        private SwitchPresetContainer? _switchPresetContainer;
        private readonly Android.OS.Handler _mainHandler = new Android.OS.Handler(Android.OS.Looper.MainLooper!);

        private string? _groupFilter;
        public string? GroupFilter
        {
            get => _groupFilter;
            set
            {
                _groupFilter = value;
                if (myDataAdapter != null)
                {
                    myDataAdapter.CustomGroupFilterName = _groupFilter;
                }
            }
        }

        public bool CompactMode { get; set; } = false;
        public bool ShowFavoritesFab { get; set; } = true;

        /// <summary>The FAB toggles the favorites mode directly instead of opening the FAB menu (e.g. group dialog of the overview).</summary>
        public bool FavoritesFabOnly { get; set; } = false;

        public event EventHandler<bool>? FavoritesModeChanged;

        public bool IsFavoritesMode => myDataAdapter?.GetFavoritesMode() ?? false;

        public void ToggleFavorites()
        {
            if (myDataAdapter == null) return;
            SwitchFavorites(this, EventArgs.Empty);
        }

        public DevicesList() { }

        public DevicesList(ModuleParentPageInfo parentPage, DevicesView viewType = DevicesView.Lights, bool favoritesPrefered = false, AppLayout.AppModuleFrameStyle frameStyle = AppLayout.AppModuleFrameStyle.single)
        {
            myParentPage = parentPage;
            _viewType = viewType;
            myViewFrameStyle = frameStyle;
            FavoritesPrefered = favoritesPrefered;
        }
    }
}
