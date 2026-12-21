using AndroidX.RecyclerView.Widget;

namespace Launcher21
{
    /// <summary>
    /// Legacy RecyclerView data management tools.
    /// This class is a thin wrapper around <see cref="RecyclerViewDataManager"/>.
    /// </summary>
    /// <remarks>
    /// Please migrate to <see cref="RecyclerViewDataManager"/> directly for better features and maintainability.
    /// This wrapper exists only for backward compatibility and will be removed in a future version.
    /// </remarks>
    [Obsolete("Use RecyclerViewDataManager instead. This wrapper will be removed in a future version.")]
    public sealed class RecyclerViewDataTools : IDisposable
    {
        private readonly RecyclerViewDataManager _manager;
        private readonly RecyclerView _recyclerView;

        public event EventHandler<bool>? DataSet
        {
            add => _manager.DataSet += value;
            remove => _manager.DataSet -= value;
        }

        public event EventHandler? ItemStartDrag
        {
            add => _manager.ItemStartDrag += value;
            remove => _manager.ItemStartDrag -= value;
        }

        public bool IsInitialized => _manager.IsInitialized;

        public RecyclerViewDataTools(
            Activity contextActivity,
            RecyclerView recyclerView,
            RecyclerView.Adapter dataAdapter,
            int recyclerViewCacheSize = 25,
            int expectedMaxSecondsForDataLoad = 3)
        {
            ArgumentNullException.ThrowIfNull(recyclerView);

            _recyclerView = recyclerView;
            _manager = new RecyclerViewDataManager(
                contextActivity,
                recyclerView,
                dataAdapter,
                recyclerViewCacheSize,
                expectedMaxSecondsForDataLoad,
                enableShowHideAnimation: false); // Legacy behavior: no animation
        }

        public void StartDataLoad(RecyclerView recyclerView)
        {
            ArgumentNullException.ThrowIfNull(recyclerView);
            ValidateRecyclerView(recyclerView);
            
            _manager.StartDataLoad();
        }

        public void SetData(RecyclerView recyclerView, CardSize cardSize, bool dataChanged = false, int jumpToPosition = -1)
        {
            ArgumentNullException.ThrowIfNull(recyclerView);
            ArgumentNullException.ThrowIfNull(cardSize);
            ValidateRecyclerView(recyclerView);
            
            _manager.SetData(cardSize, dataChanged, jumpToPosition);
        }

        public void Refresh(RecyclerView recyclerView, bool dataChanged = false)
        {
            ArgumentNullException.ThrowIfNull(recyclerView);
            ValidateRecyclerView(recyclerView);
            
            _manager.Refresh(dataChanged);
        }

        public void Reload(RecyclerView recyclerView, CardSize newCardSize, bool dataChanged = false, int jumpToPosition = 0)
        {
            ArgumentNullException.ThrowIfNull(recyclerView);
            ArgumentNullException.ThrowIfNull(newCardSize);
            ValidateRecyclerView(recyclerView);
            
            _manager.Reload(newCardSize, dataChanged, jumpToPosition);
        }

        public void ClearViewPool(RecyclerView recyclerView)
        {
            ArgumentNullException.ThrowIfNull(recyclerView);
            ValidateRecyclerView(recyclerView);
            
            _manager.ClearViewPool();
        }

        private void ValidateRecyclerView(RecyclerView recyclerView)
        {
            if (recyclerView != _recyclerView)
            {
                throw new ArgumentException(
                    "The provided RecyclerView does not match the one used during initialization. " +
                    "RecyclerViewDataTools works with a single RecyclerView instance.", 
                    nameof(recyclerView));
            }
        }

        public void Dispose()
        {
            _manager?.Dispose();
        }
    }
}
