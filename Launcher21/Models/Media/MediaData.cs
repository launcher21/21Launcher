using Android.Graphics;
using Android.Graphics.Drawables;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using IOPath = System.IO.Path;

namespace Launcher21;

public enum MediaView { TV, Radio, Spotify }
public enum MediaCategory { None, TV, Radio, Video, Spotify }

public sealed class MediaStation
{
    public int ID { get; init; }
    public string Label { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Icon { get; init; } = string.Empty;
    public string IconLink { get; init; } = string.Empty;
    public string StreamLink { get; init; } = string.Empty;
    public string MediaLink { get; set; } = string.Empty;
    public string MediaLinkLastCheck { get; set; } = "12/31/2000";
    public int SortPosition { get; set; }
    public int SortPositionDefault { get; init; }
    public bool Favorite { get; set; }
    public bool FavoriteDefault { get; init; }
    public int FavoriteSortPosition { get; set; }
    public int FavoriteSortPositionDefault { get; init; }
    public bool FavoriteButtonShow { get; init; }
    public int Calls { get; set; }
    public int RepeatMode { get; set; } // REPEAT_MODE_OFF = 0; REPEAT_MODE_ONE = 1; REPEAT_MODE_ALL = 2
    
    [JsonIgnore]
    public bool IsPlaying { get; set; }

    [JsonConstructor]
    public MediaStation(
        int id, 
        string label, 
        string description, 
        string category, 
        string icon, 
        string iconLink, 
        string streamLink, 
        string mediaLink, 
        string mediaLinkLastCheck, 
        int sortPosition, 
        int sortPositionDefault, 
        bool favorite, 
        bool favoriteDefault, 
        int favoriteSortPosition, 
        int favoriteSortPositionDefault, 
        bool favoriteButtonShow, 
        int calls, 
        int repeatMode, 
        bool isPlaying)
    {
        ID = id;
        Label = label;
        Description = description;
        Category = category;
        Icon = icon;
        IconLink = iconLink;
        StreamLink = streamLink;
        MediaLink = mediaLink;
        MediaLinkLastCheck = mediaLinkLastCheck;
        SortPosition = sortPosition;
        SortPositionDefault = sortPositionDefault;
        Favorite = favorite;
        FavoriteDefault = favoriteDefault;
        FavoriteSortPosition = favoriteSortPosition;
        FavoriteSortPositionDefault = favoriteSortPositionDefault;
        FavoriteButtonShow = favoriteButtonShow;
        Calls = calls;
        RepeatMode = repeatMode;
        IsPlaying = isPlaying;
    }
}

public static class DataPoolMedia
{
    public static event EventHandler<DataPoolInitEventArgs>? InitFinished;
    
    // ? Thread-Safe Properties mit backing fields
    private static DateTime _updateLastTime = DateTime.MinValue;
    private static List<MediaStation> _stations = [];
    private static bool _isInitialized;
    
    public static DateTime UpdateLastTime
    {
        get { lock (_lockObject) { return _updateLastTime; } }
        private set { lock (_lockObject) { _updateLastTime = value; } }
    }
    
    public static List<MediaStation> Stations
    {
        get { lock (_lockObject) { return _stations; } }
        private set { lock (_lockObject) { _stations = value; } }
    }
    
    public static bool IsInitialized
    {
        get { lock (_lockObject) { return _isInitialized; } }
        private set { lock (_lockObject) { _isInitialized = value; } }
    }
    
    private static DateTime _updateLastTry = DateTime.MinValue;
    private static bool _isDataChanged;
    private static bool _saveRequired;
    
    private const int UpdateIntervalHours = 24;
    private const int UpdateIntervalMinutes = 1;
    private const int PoolID = 16;
    private const string DataFileName = "MediaStations.json";
    private const bool DoReset = false;

    private static readonly SemaphoreSlim _initLock = new(1, 1);
    private static bool _spotifyPlaylistsAdded;

    public static bool SpotifyPlaylistsAdded
    {
        get { lock (_lockObject) { return _spotifyPlaylistsAdded; } }
        set { lock (_lockObject) { _spotifyPlaylistsAdded = value; } }
    }

    private static readonly object _lockObject = new();
    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true
    };

    private static readonly object _initQueueLock = new();
    private static Task? _currentInit;
    private static Task? _pendingInit;
    private static bool _pendingForce;

    /// <summary>
    /// Coalesces concurrent init requests: while a load is running, all further requests
    /// share a single follow-up load instead of queueing one full reload per caller.
    /// </summary>
    public static Task Init(bool forceInit = false)
    {
        TaskCompletionSource tcs;
        lock (_initQueueLock)
        {
            if (_pendingInit is not null)
            {
                _pendingForce |= forceInit;
                return _pendingInit;
            }

            if (_currentInit is { IsCompleted: false } running)
            {
                _pendingForce = forceInit;
                _pendingInit = RunAfterAsync(running);
                return _pendingInit;
            }

            tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _currentInit = tcs.Task;
        }

        _ = RunInitAsync(forceInit, tcs);
        return tcs.Task;
    }

    private static async Task RunAfterAsync(Task previous)
    {
        try { await previous.ConfigureAwait(false); }
        catch (Exception ex) { LogError("Init", ex); }

        bool force;
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_initQueueLock)
        {
            force = _pendingForce;
            _pendingForce = false;
            _pendingInit = null;
            _currentInit = tcs.Task;
        }

        await RunInitAsync(force, tcs).ConfigureAwait(false);
        await tcs.Task.ConfigureAwait(false);
    }

    private static async Task RunInitAsync(bool forceInit, TaskCompletionSource tcs)
    {
        try
        {
            await InitCore(forceInit);
            tcs.TrySetResult();
        }
        catch (Exception ex)
        {
            tcs.TrySetException(ex);
        }
    }

    private static async Task InitCore(bool forceInit)
    {
        await _initLock.WaitAsync();

        try
        {
            bool isInitialized;
            DateTime updateLastTry;
            DateTime updateLastTime;
            lock (_lockObject)
            {
                isInitialized = _isInitialized;
                updateLastTry = _updateLastTry;
                updateLastTime = _updateLastTime;
            }

            // ? FIX: Improved update logic (same as Weather/News/Apps)
            var now = DateTime.Now;
            // FIX: Use _updateLastTry for cooldown ("when did we last check?"),
            // not _updateLastTime ("when did data last change?").
            var hoursSinceLastTry = (now - updateLastTry).TotalHours;
            var minutesSinceLastTry = (now - updateLastTry).TotalMinutes;

            bool shouldLoad = !isInitialized || 
                               hoursSinceLastTry >= UpdateIntervalHours ||
                               forceInit ||
                               minutesSinceLastTry >= UpdateIntervalMinutes;
                

            if (shouldLoad)
            {
                lock (_lockObject)
                {
                    _updateLastTry = now;
                }

                await LoadStations(forceInit);
            }
        }
        catch (Exception ex)
        {
            LogError("Init", ex);
        }
        finally
        {
            bool isInit;
            bool dataChanged;
            DateTime lastUpdate;
            lock (_lockObject)
            {
                _isInitialized = _stations.Count > 0;
                isInit = _isInitialized;
                dataChanged = _isDataChanged;
                lastUpdate = _updateLastTime;
                _isDataChanged = false;
            }
            
            InitFinished?.Invoke(null, new DataPoolInitEventArgs(PoolID, "media", isInit, dataChanged, lastUpdate));
            _initLock.Release();
        }
    }

    public static async Task Dispose()
    {
        try
        {
            // ? Thread-Safe: Check and save if required
            bool saveRequired;
            lock (_lockObject)
            {
                saveRequired = _saveRequired;
            }
            
            if (saveRequired)
            {
                await SaveData(DataFileName, Stations);
            }
            
            // ? Thread-Safe: Clear state
            lock (_lockObject)
            {
                _stations.Clear();
                _isInitialized = false;
                _updateLastTime = DateTime.MinValue;
                _updateLastTry = DateTime.MinValue;
                _isDataChanged = false;
                _saveRequired = false;
            }
        }
        catch (Exception ex)
        {
            LogError("Dispose", ex);
        }
    }

    public static async Task CheckToSave()
    {
        try
        {
            // ? Thread-Safe: Check state under lock
            bool isInitialized;
            bool saveRequired;
            lock (_lockObject)
            {
                isInitialized = _isInitialized;
                saveRequired = _saveRequired;
            }
            
            if (isInitialized && saveRequired)
            {
                await SaveData(DataFileName, Stations);
            }
        }
        catch (Exception ex)
        {
            LogError("CheckToSave", ex);
        }
    }

    private static async Task LoadStations(bool forceRefresh = false)
    {
        try
        {
            // Save pending changes (e.g. drag & drop sort order) before reloading from file
            bool saveRequired;
            lock (_lockObject)
            {
                saveRequired = _saveRequired;
            }
            if (saveRequired)
            {
                await SaveData(DataFileName, Stations);
            }

            // Capture sort positions for dynamic stations (ID >= 5000) before reload -
            // these are not persisted to file but should survive data pool refreshes
            Dictionary<int, (int SortPosition, int FavoriteSortPosition)> dynamicSortPositions;
            lock (_lockObject)
            {
                dynamicSortPositions = _stations
                    .Where(s => s.ID >= 5000)
                    .ToDictionary(s => s.ID, s => (s.SortPosition, s.FavoriteSortPosition));
            }

            var newStations = await ReadData(DataFileName, DoReset);
            await RefreshRelaxVideoList(forceRefresh);
            SyncVideoStations(newStations);
            newStations = await CheckSpotifyPlaylists(newStations);

            // Load radio/ARD stations - only force a re-fetch from API if RadioBrowserService
            // hasn't been refreshed yet in this call chain. RefreshStations() already called
            // Init(true), so passing forceRefresh again would redundantly re-fetch and risk
            // clearing in-memory stations if the second API call fails.
            bool radioBrowserNeedsRefresh = forceRefresh && !RadioBrowserService.IsInitialized;
            bool freeTVNeedsRefresh = forceRefresh && !FreeTVService.IsInitialized;
            await Task.WhenAll(
                RadioBrowserService.Init(radioBrowserNeedsRefresh),
                FreeTVService.Init(freeTVNeedsRefresh));

            var radioBrowserStations = RadioBrowserService.GetStations();
            if (radioBrowserStations.Count > 0)
            {
                var existingIds = new HashSet<int>(newStations.Select(s => s.ID));
                foreach (var station in radioBrowserStations)
                {
                    if (!existingIds.Contains(station.ID))
                    {
                        newStations.Add(station);
                    }
                }

                // Preload favicons in the background; tiles are shown immediately and
                // redrawn once the icons are available
                StartIconPreload(RadioBrowserService.PreloadFavicons(radioBrowserStations));
            }

            // Load free IPTV stations for TV
            var freeTVStations = FreeTVService.GetStations();
            if (freeTVStations.Count > 0)
            {
                var existingIds = new HashSet<int>(newStations.Select(s => s.ID));
                foreach (var station in freeTVStations)
                {
                    if (!existingIds.Contains(station.ID))
                    {
                        newStations.Add(station);
                    }
                }

                StartIconPreload(FreeTVService.PreloadLogos(freeTVStations));
            }

            // Restore sort positions for dynamic stations that were captured before reload
            foreach (var station in newStations.Where(s => s.ID >= 5000))
            {
                if (dynamicSortPositions.TryGetValue(station.ID, out var positions))
                {
                    station.SortPosition = positions.SortPosition;
                    station.FavoriteSortPosition = positions.FavoriteSortPosition;
                }
            }

            lock (_lockObject)
            {
                _isDataChanged = IsDataChanged(_stations, newStations);

                _stations.Clear();
                _stations.AddRange(newStations);

                if (_isDataChanged)
                {
                    _updateLastTime = DateTime.Now;
                }
            }

            await CheckMediaLinks(Stations);
        }
        catch (Exception ex)
        {
            LogError("LoadStations", ex);
        }
    }

    private static void StartIconPreload(Task preloadTask)
    {
        _ = preloadTask.ContinueWith(_ =>
        {
            DateTime lastUpdate;
            lock (_lockObject)
            {
                _updateLastTime = DateTime.Now;
                lastUpdate = _updateLastTime;
            }
            InitFinished?.Invoke(null, new DataPoolInitEventArgs(PoolID, "media", IsInitialized, true, lastUpdate));
        }, TaskScheduler.Default);
    }

    private static bool IsDataChanged(List<MediaStation> oldList, List<MediaStation> newList)
    {
        if (oldList.Count != newList.Count)
        {
            return true;
        }

        for (int i = 0; i < oldList.Count; i++)
        {
            if (oldList[i].StreamLink != newList[i].StreamLink)
            {
                return true;
            }
        }

        return false;
    }

    public static List<MediaStation> GetStations(List<MediaCategory> mediaTypes)
    {
        int stationCount;
        lock (_lockObject)
        {
            stationCount = _stations.Count;
        }
        
        if (stationCount == 0)
        {
            return [];
        }

        try
        {
            var searchTypes = mediaTypes.Select(GetMediaCategoryString).ToHashSet();
            
            lock (_lockObject)
            {
                return _stations.Where(s => searchTypes.Contains(s.Category)).ToList();
            }
        }
        catch (Exception ex)
        {
            LogError("GetStations", ex);
            return [];
        }
    }

    public static void RemoveStations(List<int> stationIDList)
    {
        int stationCount;
        lock (_lockObject)
        {
            stationCount = _stations.Count;
        }
        
        if (stationCount == 0)
        {
            return;
        }

        try
        {
            lock (_lockObject)
            {
                _stations.RemoveAll(s => stationIDList.Contains(s.ID));
                _saveRequired = true;
            }
        }
        catch (Exception ex)
        {
            LogError("RemoveStations", ex);
        }
    }

    public static string GetStationLabel(int stationID) =>
        GetStationProperty(stationID, s => s.Label);

    public static string GetStationDescription(int stationID) =>
        GetStationProperty(stationID, s => s.Description);

    public static string GetStationDrawable(int stationID) =>
        GetStationProperty(stationID, s => s.Icon);

    public static string GetStationImageLink(int stationID) =>
        GetStationProperty(stationID, s => s.IconLink);

    public static string GetStationLink(int stationID) =>
        GetStationProperty(stationID, s => s.MediaLink);

    private static string GetStationProperty(int stationID, Func<MediaStation, string> selector)
    {
        try
        {
            var station = Stations.Find(s => s.ID == stationID);
            return station is not null ? selector(station) : string.Empty;
        }
        catch (Exception ex)
        {
            LogError("GetStationProperty", ex);
            return string.Empty;
        }
    }

    public static MediaCategory GetStationSourceType(int stationID)
    {
        try
        {
            var station = Stations.Find(s => s.ID == stationID);
            return station is not null ? GetMediaCategoryFromString(station.Category) : MediaCategory.None;
        }
        catch (Exception ex)
        {
            LogError("GetStationSourceType", ex);
            return MediaCategory.None;
        }
    }

    public static int GetStationRepeatMode(int stationID)
    {
        try
        {
            var station = Stations.Find(s => s.ID == stationID);
            return station?.RepeatMode ?? 0;
        }
        catch (Exception ex)
        {
            LogError("GetStationRepeatMode", ex);
            return 0;
        }
    }

    /// <summary>
    /// Returns the station logo on a uniform rounded square tile, so that logos with
    /// different shapes and built-in margins appear equally large in Android Auto.
    /// </summary>
    public static Bitmap? GetStationLogoSquareBitmap(int stationID, int size = 200)
    {
        try
        {
            string imageLink = GetStationImageLink(stationID);
            if (string.IsNullOrEmpty(imageLink)) return null;

            string imageName = GraphicFunctions.GetSaveFileName(
                $"{GetStationLabel(stationID)}{GetStationDescription(stationID)}");
            Bitmap? bitmapLogo = GraphicFunctions.LoadBitmapFromPool(imageName, size);
            if (bitmapLogo is null) return null;

            return CreateLogoTile(bitmapLogo, size);
        }
        catch (Exception) { return null; }
    }

    private static Bitmap CreateLogoTile(Bitmap logo, int size)
    {
        const float contentFraction = 0.8f;
        const float maxZoom = 1.6f;     // keeps small symbols on large backgrounds from being blown up
        const float cornerFraction = 0.12f;

        int width = logo.Width;
        int height = logo.Height;
        var pixels = new int[width * height];
        logo.GetPixels(pixels, 0, width, 0, 0, width, height);

        int[] corners = [pixels[0], pixels[width - 1], pixels[^width], pixels[^1]];
        bool transparentBackground = corners.All(c => Alpha(c) < 32);
        bool solidBackground = !transparentBackground && corners.All(c => Alpha(c) >= 224 && IsSimilarColor(c, corners[0]));

        // Find the visible content, ignoring the margins of the image
        int left = width, top = height, right = -1, bottom = -1;
        double luminanceSum = 0;
        int contentCount = 0;
        if (transparentBackground || solidBackground)
        {
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int pixel = pixels[y * width + x];
                    if (Alpha(pixel) < 32 || (solidBackground && IsSimilarColor(pixel, corners[0]))) continue;

                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                    top = Math.Min(top, y);
                    bottom = Math.Max(bottom, y);
                    luminanceSum += (0.299 * ((pixel >> 16) & 0xFF) + 0.587 * ((pixel >> 8) & 0xFF) + 0.114 * (pixel & 0xFF)) / 255;
                    contentCount++;
                }
            }
        }

        float scale = (float)size / Math.Max(width, height);
        if (contentCount > 0)
        {
            int contentSize = Math.Max(right - left + 1, bottom - top + 1);
            scale = Math.Min(size * contentFraction / contentSize, scale * maxZoom);
        }
        else
        {
            left = 0;
            top = 0;
            right = width - 1;
            bottom = height - 1;
        }

        Color background = Color.White;
        if (solidBackground)
            background = new Color(corners[0]);
        else if (transparentBackground && contentCount > 0 && luminanceSum / contentCount > 0.85)
            background = new Color(48, 48, 48);   // white logos would vanish on a white tile

        // A colored badge on a white or transparent background gets a tile in its own color
        if ((transparentBackground || (solidBackground && IsNearWhite(corners[0]))) && contentCount > 0
            && TryGetBadgeColor(pixels, width, left, top, right, bottom,
                                p => Alpha(p) < 32 || (solidBackground && IsSimilarColor(p, corners[0])), out int badgeColor))
        {
            background = new Color(badgeColor);
            logo = Bitmap.CreateBitmap(pixels, width, height, Bitmap.Config.Argb8888!)!;
        }

        // Logos made of two colored bands continue these colors to the edges of the tile
        Color? secondBackground = null;
        bool sideBySide = false;
        if (!transparentBackground && !solidBackground && corners.All(c => Alpha(c) >= 224))
        {
            bool topBottom = IsSimilarColor(corners[0], corners[1]) && IsSimilarColor(corners[2], corners[3]);
            sideBySide = !topBottom && IsSimilarColor(corners[0], corners[2]) && IsSimilarColor(corners[1], corners[3]);
            if (topBottom || sideBySide)
            {
                background = new Color(corners[0]);
                secondBackground = new Color(corners[3]);
            }
        }

        Bitmap result = Bitmap.CreateBitmap(size, size, Bitmap.Config.Argb8888!)!;
        using Canvas canvas = new(result);
        float radius = size * cornerFraction;
        using var paint = new Paint(PaintFlags.AntiAlias | PaintFlags.FilterBitmap) { Color = background };
        canvas.DrawRoundRect(0, 0, size, size, radius, radius, paint);

        using var clip = new Android.Graphics.Path();
        clip.AddRoundRect(0, 0, size, size, radius, radius, Android.Graphics.Path.Direction.Cw!);
        canvas.ClipPath(clip);

        if (secondBackground is { } second)
        {
            paint.Color = second;
            canvas.DrawRect(sideBySide ? size / 2f : 0, sideBySide ? 0 : size / 2f, size, size, paint);
        }

        float drawWidth = (right - left + 1) * scale;
        float drawHeight = (bottom - top + 1) * scale;
        using var source = new Rect(left, top, right + 1, bottom + 1);
        using var destination = new RectF((size - drawWidth) / 2f, (size - drawHeight) / 2f,
                                          (size + drawWidth) / 2f, (size + drawHeight) / 2f);
        paint.Color = Color.Black;
        canvas.DrawBitmap(logo, source, destination, paint);

        return result;
    }

    /// <summary>
    /// Detects a logo that is a filled, colored shape with details inside (circle, sign, button).
    /// Returns its main color and makes the pixels around the shape transparent.
    /// </summary>
    private static bool TryGetBadgeColor(int[] pixels, int width, int left, int top, int right, int bottom,
                                         Func<int, bool> isBackground, out int color)
    {
        color = 0;
        var outside = new bool[pixels.Length];
        var pending = new Stack<int>();
        int outsideCount = 0;

        void Visit(int x, int y)
        {
            if (x < left || x > right || y < top || y > bottom) return;
            int index = y * width + x;
            if (outside[index] || !isBackground(pixels[index])) return;
            outside[index] = true;
            outsideCount++;
            pending.Push(index);
        }

        // Flood fill from the border: what cannot be reached belongs to the shape
        for (int x = left; x <= right; x++) { Visit(x, top); Visit(x, bottom); }
        for (int y = top; y <= bottom; y++) { Visit(left, y); Visit(right, y); }
        while (pending.Count > 0)
        {
            int index = pending.Pop();
            int x = index % width;
            int y = index / width;
            Visit(x - 1, y);
            Visit(x + 1, y);
            Visit(x, y - 1);
            Visit(x, y + 1);
        }

        int area = (right - left + 1) * (bottom - top + 1);
        int enclosed = area - outsideCount;
        if (enclosed < area * 0.7) return false;   // text or an open symbol

        var shapeColors = new List<int>();
        for (int y = top; y <= bottom; y++)
        {
            for (int x = left; x <= right; x++)
            {
                int pixel = pixels[y * width + x];
                if (!outside[y * width + x] && Alpha(pixel) >= 224 && !IsNearWhite(pixel))
                    shapeColors.Add(pixel);
            }
        }
        if (shapeColors.Count == 0) return false;

        var dominant = shapeColors.GroupBy(c => c & 0x00F0F0F0).MaxBy(g => g.Count())!;
        int red = (int)dominant.Average(c => (c >> 16) & 0xFF);
        int green = (int)dominant.Average(c => (c >> 8) & 0xFF);
        int blue = (int)dominant.Average(c => c & 0xFF);
        int average = unchecked((int)0xFF000000) | (red << 16) | (green << 8) | blue;
        int colored = shapeColors.Count(c => IsSimilarColor(c, average));

        // Without details inside, the shape would disappear on a tile of the same color
        if (colored < area * 0.35 || colored > enclosed * 0.92) return false;

        color = average;
        for (int i = 0; i < pixels.Length; i++)
            if (outside[i]) pixels[i] = 0;
        return true;
    }

    private static int Alpha(int argb) => (argb >> 24) & 0xFF;

    private static bool IsNearWhite(int argb) =>
        ((argb >> 16) & 0xFF) >= 225 && ((argb >> 8) & 0xFF) >= 225 && (argb & 0xFF) >= 225;

    private static bool IsSimilarColor(int a, int b)
    {
        const int tolerance = 24;   // JPEG noise
        return Math.Abs(((a >> 16) & 0xFF) - ((b >> 16) & 0xFF)) <= tolerance
            && Math.Abs(((a >> 8) & 0xFF) - ((b >> 8) & 0xFF)) <= tolerance
            && Math.Abs((a & 0xFF) - (b & 0xFF)) <= tolerance;
    }

    public static byte[]? GetStationLogoAsJPGStream(int stationID, int imageSize = 500, bool withBackground = true)
    {
        try
        {
            string drawable = GetStationDrawable(stationID);
            string imageLink = GetStationImageLink(stationID);
            MediaCategory sourceType = GetStationSourceType(stationID);

            Bitmap? bitmapLogo = null;

            if (!string.IsNullOrEmpty(drawable) && sourceType == MediaCategory.Video)
            {
                int resID = Android.App.Application.Context.Resources!
                    .GetIdentifier(drawable.ToLower(), "drawable", Android.App.Application.Context.PackageName);

                // New videos from the website have no app drawable
                Drawable? myDrawable = resID == 0 ? null : Android.App.Application.Context.GetDrawable(resID);

                if (myDrawable is not null)
                {
                    bitmapLogo = Bitmap.CreateBitmap(myDrawable.IntrinsicWidth, myDrawable.IntrinsicHeight, Bitmap.Config.Argb8888!);
                    Canvas canvas = new(bitmapLogo);
                    myDrawable.SetBounds(0, 0, canvas.Width, canvas.Height);
                    myDrawable.Draw(canvas);
                }
            }
            else if (!string.IsNullOrEmpty(imageLink))
            {
                string imageName = GraphicFunctions.GetSaveFileName($"{GetStationLabel(stationID)}{GetStationDescription(stationID)}");
                // Load from cache only (non-blocking) - PreloadFavicons handles downloading in background
                bitmapLogo = GraphicFunctions.LoadBitmapFromPool(imageName, imageSize);
            }

            if (bitmapLogo is null)
            {
                return null;
            }

            // Calculate scaled dimensions
            int targetSize = withBackground ? (int)(imageSize / 1.5) : imageSize;
            int newWidth = targetSize;
            int newHeight = targetSize;

            if (bitmapLogo.Width > bitmapLogo.Height)
            {
                newHeight = (int)(bitmapLogo.Height / ((double)bitmapLogo.Width / targetSize));
            }
            else
            {
                newWidth = (int)(bitmapLogo.Width / ((double)bitmapLogo.Height / targetSize));
            }

            bitmapLogo = Bitmap.CreateScaledBitmap(bitmapLogo, newWidth, newHeight, false)!;

            if (!withBackground)
            {
                using MemoryStream streamNoBackground = new();
                bitmapLogo.Compress(Bitmap.CompressFormat.Jpeg!, 100, streamNoBackground);
                return streamNoBackground.ToArray();
            }

            // Create final image with background
            Bitmap background = Bitmap.CreateBitmap(imageSize, imageSize, Bitmap.Config.Argb8888!)!;
            background.EraseColor(Color.Gray);

            float marginLeft = (background.Width - bitmapLogo.Width) / 2f;
            float marginTop = (background.Height - bitmapLogo.Height) / 2f;

            Bitmap final = Bitmap.CreateBitmap(background.Width, background.Height, background.GetConfig()!)!;
            Canvas finalCanvas = new(final);
            finalCanvas.DrawBitmap(background, new Matrix(), null);
            finalCanvas.DrawBitmap(bitmapLogo, marginLeft, marginTop, null);

            using MemoryStream stream = new();
            final.Compress(Bitmap.CompressFormat.Jpeg!, 100, stream);
            return stream.ToArray();
        }
        catch (Exception ex)
        {
            LogError("GetStationLogoAsJPGStream", ex);
            return null;
        }
    }

    public static void SortOrderSet(List<MediaCategory> mediaTypes, List<int> sortedIDs, bool forFavorites = false)
    {
        int stationCount;
        lock (_lockObject)
        {
            stationCount = _stations.Count;
        }

        if (stationCount == 0)
        {
            return;
        }

        try
        {
            var searchTypes = mediaTypes.Select(GetMediaCategoryString).ToHashSet();

            // Build O(1) position lookup from the sorted ID list
            var positionMap = new Dictionary<int, int>(sortedIDs.Count);
            for (int i = 0; i < sortedIDs.Count; i++)
            {
                positionMap.TryAdd(sortedIDs[i], i);
            }

            lock (_lockObject)
            {
                foreach (var station in _stations.Where(s => searchTypes.Contains(s.Category)))
                {
                    if (positionMap.TryGetValue(station.ID, out int position))
                    {
                        if (forFavorites)
                            station.FavoriteSortPosition = position;
                        else
                            station.SortPosition = position;
                    }
                    else
                    {
                        // Stations not in the sorted list get pushed to the end
                        if (forFavorites)
                            station.FavoriteSortPosition = sortedIDs.Count + station.FavoriteSortPosition;
                        else
                            station.SortPosition = sortedIDs.Count + station.SortPosition;
                    }
                }

                _updateLastTime = DateTime.Now;
                _saveRequired = true;
            }
        }
        catch (Exception ex)
        {
            LogError("SortOrderSet", ex);
        }
    }

    public static void SortOrderReset(MediaCategory mediaType, bool onlyForFavorites = false)
    {
        if (Stations.Count == 0)
        {
            return;
        }

        try
        {
            string searchType = GetMediaCategoryString(mediaType);

            foreach (var station in Stations.Where(s => s.Category == searchType))
            {
                if (onlyForFavorites)
                {
                    station.FavoriteSortPosition = station.FavoriteSortPositionDefault;
                }
                else
                {
                    station.SortPosition = station.SortPositionDefault;
                    station.FavoriteSortPosition = station.FavoriteSortPositionDefault;
                }
            }

            UpdateLastTime = DateTime.Now;
            _saveRequired = true;
        }
        catch (Exception ex)
        {
            LogError("SortOrderReset", ex);
        }
    }

    public static bool PlayingSet(MediaCategory mediaType, int stationID, bool isPlaying)
    {
        if (Stations.Count == 0)
        {
            return false;
        }

        try
        {
            if (isPlaying)
            {
                PlayingReset();
            }

            string searchType = GetMediaCategoryString(mediaType);
            var station = Stations.Find(x => x.Category == searchType && x.ID == stationID);
            
            if (station is not null)
            {
                station.IsPlaying = isPlaying;
                return station.IsPlaying;
            }

            return false;
        }
        catch (Exception ex)
        {
            LogError("PlayingSet", ex);
            return false;
        }
    }

    public static void PlayingReset()
    {
        if (Stations.Count == 0)
        {
            return;
        }

        try
        {
            foreach (var station in Stations)
            {
                station.IsPlaying = false;
            }
        }
        catch (Exception ex)
        {
            LogError("PlayingReset", ex);
        }
    }

    public static bool FavoriteSet(MediaCategory mediaType, int stationID, bool isFavorite)
    {
        if (Stations.Count == 0)
        {
            return false;
        }

        try
        {
            string searchType = GetMediaCategoryString(mediaType);
            var station = Stations.Find(x => x.Category == searchType && x.ID == stationID);

            if (station is not null)
            {
                station.Favorite = isFavorite;
                UpdateLastTime = DateTime.Now;
                _saveRequired = true;

                // Sync favorites for radio-browser stations (IDs >= 10000)
                if (mediaType == MediaCategory.Radio && stationID >= 10000)
                {
                    _ = RadioBrowserService.SetFavorite(stationID, isFavorite);
                }

                // Sync favorites for free TV stations (IDs >= 5000)
                if (mediaType == MediaCategory.TV && stationID >= 5000)
                {
                    _ = FreeTVService.SetFavorite(stationID, isFavorite);
                }

                // Sync favorites for Spotify playlists
                if (mediaType == MediaCategory.Spotify)
                {
                    _ = SpotifyPlayer.SetFavorite(station.MediaLink, isFavorite);
                }

                return station.Favorite;
            }

            return false;
        }
        catch (Exception ex)
        {
            LogError("FavoriteSet", ex);
            return false;
        }
    }

    public static void FavoritesReset(MediaCategory mediaType)
    {
        if (Stations.Count == 0)
        {
            return;
        }

        try
        {
            string searchType = GetMediaCategoryString(mediaType);

            foreach (var station in Stations.Where(s => s.Category == searchType))
            {
                station.Favorite = false;
            }

            if (mediaType == MediaCategory.Radio)
            {
                _ = RadioBrowserService.ClearAllFavorites();
            }

            if (mediaType == MediaCategory.TV)
            {
                _ = FreeTVService.ClearAllFavorites();
            }

            UpdateLastTime = DateTime.Now;
            _saveRequired = true;
        }
        catch (Exception ex)
        {
            LogError("FavoritesReset", ex);
        }
    }

    public static int CallsIncrement(MediaCategory mediaType, int stationID, bool checkInfluenceOnSortOrder, ref bool changeToSortOrderByUsage)
    {
        try
        {
            string searchType = GetMediaCategoryString(mediaType);
            int currentPosition = 0;

            if (checkInfluenceOnSortOrder)
            {
                var sortedList = Stations
                    .Where(s => s.Category == searchType)
                    .Select(s => (s.ID, s.Calls))
                    .OrderByDescending(x => x.Calls)
                    .ToList();
                
                currentPosition = sortedList.FindIndex(x => x.ID == stationID);
            }

            var station = Stations.Find(x => x.Category == searchType && x.ID == stationID);
            
            if (station is null)
            {
                return 0;
            }

            station.Calls++;
            _saveRequired = true;

            // Dynamically loaded stations (ID >= 5000) are NOT persisted via SaveData (which
            // filters ID < 5000); their usage counter therefore has to be written back to
            // the source cache so the "frequently played" list survives reloads.
            if (station.ID >= 5000)
            {
                PersistDynamicStationCalls(mediaType);
            }

            if (checkInfluenceOnSortOrder)
            {
                var newSortedList = Stations
                    .Where(s => s.Category == searchType)
                    .Select(s => (s.ID, s.Calls))
                    .OrderByDescending(x => x.Calls)
                    .ToList();
                
                int newPosition = newSortedList.FindIndex(x => x.ID == stationID);
                
                if (currentPosition != newPosition)
                {
                    changeToSortOrderByUsage = true;
                }
            }

            return station.Calls;
        }
        catch (Exception ex)
        {
            LogError("CallsIncrement", ex);
            return 0;
        }
    }

    public static void CallsReset(MediaCategory mediaType)
    {
        try
        {
            string searchType = GetMediaCategoryString(mediaType);
            
            foreach (var station in Stations.Where(s => s.Category == searchType))
            {
                station.Calls = 0;
            }

            PersistDynamicStationCalls(mediaType);

            UpdateLastTime = DateTime.Now;
            _saveRequired = true;
        }
        catch (Exception ex)
        {
            LogError("CallsReset", ex);
        }
    }

    private static void PersistDynamicStationCalls(MediaCategory mediaType)
    {
        if (mediaType == MediaCategory.Radio)
            _ = RadioBrowserService.PersistStationCalls();
        else if (mediaType == MediaCategory.TV)
            _ = FreeTVService.PersistStationCalls();
    }

    // Carries usage counters (Calls) from a previous station list over to a freshly
    // rebuilt one (matched by stable station ID), so periodic source refreshes don't
    // reset the "frequently played" ranking.
    internal static void CarryOverStationCalls(IEnumerable<MediaStation> previous, IEnumerable<MediaStation> current)
    {
        var calls = new Dictionary<int, int>();
        foreach (var s in previous)
        {
            if (s.Calls > 0 && (!calls.TryGetValue(s.ID, out int c) || s.Calls > c))
                calls[s.ID] = s.Calls;
        }
        if (calls.Count == 0) return;

        foreach (var s in current)
        {
            if (calls.TryGetValue(s.ID, out int c) && c > s.Calls)
                s.Calls = c;
        }
    }

    private static async Task SaveData(string fileName, List<MediaStation> listToSave)
    {
        try
        {
            // Don't save dynamically loaded stations - they have their own caches
            // Radio-browser (IDs >= 10000), FreeTVService (IDs >= 5000 in tv category)
            var stationsToSave = listToSave.Where(s => s.ID < 5000 || s.Category == "spotify").ToList();

            string filePath = IOPath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), fileName);
            string json = JsonSerializer.Serialize(stationsToSave, _jsonOptions);

            await File.WriteAllTextAsync(filePath, json);
            _saveRequired = false;
        }
        catch (Exception ex)
        {
            LogError("SaveData", ex);
        }
    }

    private static async Task<List<MediaStation>> ReadData(string fileName, bool resetToDefault = false)
    {
        try
        {
            if (resetToDefault || !IsFilePresent(fileName))
            {
                var stations = new List<MediaStation>();
                // TV stations now loaded dynamically from FreeTVService, relax videos from the website list
                //stations.AddRange(GetDefaultStationsRadio());

                await SaveData(fileName, stations);
                return stations;
            }

            string filePath = IOPath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), fileName);
            string json = await File.ReadAllTextAsync(filePath);
            
            return JsonSerializer.Deserialize<List<MediaStation>>(json, _jsonOptions) ?? [];
        }
        catch (Exception ex)
        {
            LogError("ReadData", ex);
            return [];
        }
    }

    private static bool IsFilePresent(string fileName)
    {
        try
        {
            string path = IOPath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), fileName);
            return File.Exists(path);
        }
        catch (Exception ex)
        {
            LogError("IsFilePresent", ex);
            return false;
        }
    }

    private static async Task CheckMediaLinks(List<MediaStation> stationsToCheck)
    {
        try
        {
            // Skip dynamically loaded stations (IDs >= 5000) - their stream URLs don't need playlist resolution
            var tasks = stationsToCheck
                .Where(s => s.ID < 5000)
                .Select(s => CheckMediaLink(s.ID)).ToArray();
            await Task.WhenAll(tasks);

            if (_saveRequired)
            {
                await SaveData(DataFileName, Stations);
            }
        }
        catch (Exception ex)
        {
            LogError("CheckMediaLinks", ex);
        }
    }

    private static async Task CheckMediaLink(int stationID)
    {
        try
        {
            var station = Stations.Find(x => x.ID == stationID);
            if (station is null)
            {
                return;
            }

            if (!DateTime.TryParse(station.MediaLinkLastCheck, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out DateTime lastCheck))
            {
                lastCheck = DateTime.MinValue;
            }

            bool isInternal = station.StreamLink?.StartsWith("appinternal/") == true;
            if (!isInternal && lastCheck.AddDays(1) >= DateTime.Now)
            {
                return;
            }

            string newLink = await GetStationMediaLink(station.StreamLink);
            
            if (newLink != station.MediaLink)
            {
                station.MediaLink = newLink;
                UpdateLastTime = DateTime.Now;
                _saveRequired = true;
            }

            station.MediaLinkLastCheck = DateTime.Now.ToString("MM/dd/yyyy", System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception ex)
        {
            LogError("CheckMediaLink", ex);
        }
    }

    private static async Task<List<MediaStation>> CheckSpotifyPlaylists(List<MediaStation> currentStations)
    {
        try
        {
            SimpleStorage storageUserSettings = new("UserSettings");
            
            if (!storageUserSettings.Get("MediaSpotifyConnected", false))
            {
                if (currentStations.RemoveAll(x => x.Category == "spotify") > 0)
                {
                    _saveRequired = true;
                }
                return currentStations;
            }

            if (!SpotifyPlayer.SpotifyConnected && !await SpotifyPlayer.Init(false).WaitAsync(TimeSpan.FromSeconds(10)))
            {
                return currentStations;
            }

            var spotifyList = await SpotifyPlayer.GetPlaylists().WaitAsync(TimeSpan.FromSeconds(20));

            if (spotifyList is null || spotifyList.Count == 0)
            {
                return currentStations;
            }

            // Load saved favorites to apply to fresh playlists
            await SpotifyPlayer.LoadFavorites();

            // Update or add playlists
            foreach (var playlist in spotifyList)
            {
                var existingIndex = currentStations.FindIndex(x => x.MediaLink == playlist.MediaLink);
                
                if (existingIndex != -1)
                {
                    var existingStation = currentStations[existingIndex];
                    bool hasChanges = false;
                    
                    // Check if any data has changed
                    if (existingStation.ID != playlist.ID || 
                        existingStation.Label != playlist.Label ||
                        existingStation.Description != playlist.Description ||
                        existingStation.MediaLink != playlist.MediaLink ||
                        existingStation.StreamLink != playlist.StreamLink ||
                        existingStation.IconLink != playlist.IconLink)
                    {
                        hasChanges = true;
                    }

                    if (hasChanges)
                    {
                        // Replace with updated station (preserving user settings)
                        var updatedStation = new MediaStation(
                            playlist.ID,
                            playlist.Label,
                            playlist.Description,
                            playlist.Category,
                            playlist.Icon,
                            playlist.IconLink,
                            playlist.StreamLink,
                            playlist.MediaLink,
                            DateTime.Now.ToString("MM/dd/yyyy", System.Globalization.CultureInfo.InvariantCulture),
                            existingStation.SortPosition,
                            existingStation.SortPositionDefault,
                            existingStation.Favorite,
                            existingStation.FavoriteDefault,
                            existingStation.FavoriteSortPosition,
                            existingStation.FavoriteSortPositionDefault,
                            existingStation.FavoriteButtonShow,
                            existingStation.Calls,
                            existingStation.RepeatMode,
                            false
                        );
                        
                        currentStations[existingIndex] = updatedStation;
                        
                        // ? FIX: Use consistent filename format with string interpolation
                        string imageName = GraphicFunctions.GetSaveFileName($"{playlist.Label}{playlist.Description}");
                        _ = GraphicFunctions.GetBitmapFromUrlAsync(playlist.IconLink, imageName, true);

                        _saveRequired = true;
                    }
                }
                else
                {
                    // Apply saved favorite status to new playlist
                    if (SpotifyPlayer.IsFavorite(playlist.MediaLink))
                    {
                        playlist.Favorite = true;
                    }

                    currentStations.Add(playlist);

                    // ? FIX: Preload image with consistent filename format
                    string imageName = GraphicFunctions.GetSaveFileName($"{playlist.Label}{playlist.Description}");
                    _ = GraphicFunctions.GetBitmapFromUrlAsync(playlist.IconLink, imageName, true);

                    _saveRequired = true;
                    _spotifyPlaylistsAdded = true;
                }
            }

            // Remove deleted playlists
            var savedSpotifyPlaylists = currentStations.Where(x => x.Category == "spotify").ToList();
            
            foreach (var station in savedSpotifyPlaylists)
            {
                if (!spotifyList.Exists(x => x.MediaLink == station.MediaLink))
                {
                    currentStations.Remove(station);
                    _saveRequired = true;
                }
            }

            return currentStations;
        }
        catch (Exception ex)
        {
            LogError("CheckSpotifyPlaylists", ex);
            return currentStations;
        }
    }

    private static RelaxVideoStore? _relaxVideos;

    public static RelaxVideoStore RelaxVideos => _relaxVideos ??= new(
        IOPath.Combine(Android.App.Application.Context.NoBackupFilesDir!.AbsolutePath, "videos"),
        new HttpClient(new Xamarin.Android.Net.AndroidMessageHandler { ReadTimeout = TimeSpan.FromSeconds(30) })
        {
            Timeout = TimeSpan.FromSeconds(30)
        });

    public static string? GetRelaxVideoName(string? streamLink) =>
        streamLink?.StartsWith("appinternal/") == true ? streamLink["appinternal/".Length..] : null;

    public static MediaCategory GetMediaCategoryFromString(string category) => category switch
    {
        "tv" => MediaCategory.TV,
        "video" => MediaCategory.Video,
        "radio" => MediaCategory.Radio,
        "spotify" => MediaCategory.Spotify,
        _ => MediaCategory.None
    };

    public static string GetMediaCategoryString(MediaCategory category) => category switch
    {
        MediaCategory.TV => "tv",
        MediaCategory.Video => "video",
        MediaCategory.Radio => "radio",
        MediaCategory.Spotify => "spotify",
        _ => "none"
    };

    private static async Task<string> GetStationMediaLink(string stationLink)
    {
        try
        {
            if (string.IsNullOrEmpty(stationLink))
            {
                return stationLink;
            }

            if (GetRelaxVideoName(stationLink) is { } videoName)
            {
                return Android.Net.Uri.FromFile(new Java.IO.File(RelaxVideos.GetPath(videoName)))!.ToString()!;
            }

            // Handle playlist files
            if (stationLink.Length < 4)
            {
                return stationLink;
            }

            string extension = stationLink[^4..].ToLowerInvariant();
            string? playlistType = extension switch
            {
                ".m3u" => "m3u",
                ".pls" => "pls",
                ".wpl" => "wpl",
                ".zpl" => "zpl",
                _ => null
            };

            if (playlistType is null)
            {
                return stationLink;
            }

            using var httpClient = new HttpClient();
            using var stream = await httpClient.GetStreamAsync(stationLink);

            string firstUrl = ParseFirstPlaylistUrl(stream, playlistType);
            return string.IsNullOrEmpty(firstUrl) ? stationLink : firstUrl;
        }
        catch (Exception ex)
        {
            LogError("GetStationMediaLink", ex);
            return stationLink;
        }
    }

    // The website is only contacted when relax videos are switched on in at least one media module
    private static async Task RefreshRelaxVideoList(bool forceRefresh)
    {
        try
        {
            if (!forceRefresh && RelaxVideos.ListTimeUtc > DateTime.UtcNow.AddHours(-6)) return;
            if (!IsRelaxVideoEnabled()) return;

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            await Task.Run(() => RelaxVideos.RefreshAsync(timeout.Token));
        }
        catch (Exception ex)
        {
            LogError("RefreshRelaxVideoList", ex);
        }
    }

    private static bool IsRelaxVideoEnabled()
    {
        // All modules share the default preferences file, keys are "SettingsMedia{module}|{key}"
        var context = Android.App.Application.Context;
        var preferences = context.GetSharedPreferences(context.PackageName + "_preferences", Android.Content.FileCreationMode.Private);
        return preferences?.All?.Keys.Any(key =>
            key.EndsWith("|MediaTVShowRelaxVideos", StringComparison.Ordinal) && preferences.GetBoolean(key, false)) == true;
    }

    private static void SyncVideoStations(List<MediaStation> stations)
    {
        try
        {
            // Without a list (never received) the saved stations are kept as they are
            if (RelaxVideos.Videos is not { } videos) return;

            var links = videos.Select(video => "appinternal/" + video.Name).ToHashSet();
            if (stations.RemoveAll(s => s.Category == "video" && !links.Contains(s.StreamLink)) > 0)
            {
                _saveRequired = true;
            }

            string language = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            var usedIds = stations.Select(s => s.ID).ToHashSet();

            foreach (var video in videos)
            {
                string link = "appinternal/" + video.Name;
                string title = video.Title(language);
                string icon = video.Icon ?? (video.Name.StartsWith("video_") ? video.Name : "video_" + video.Name);
                int index = stations.FindIndex(s => s.StreamLink == link);
                var old = index < 0 ? null : stations[index];
                if (old is not null && old.Label == title && old.Description == title && old.Icon == icon) continue;

                // IDs below 5000 are persisted, so favorites and sort order survive
                int id = old?.ID ?? Enumerable.Range(200, 4800).First(candidate => !usedIds.Contains(candidate));
                usedIds.Add(id);

                var station = new MediaStation(id, title, title, "video", icon, "", link, "", "12/31/2000",
                    old?.SortPosition ?? id, id, old?.Favorite ?? false, false,
                    old?.FavoriteSortPosition ?? 1000, 1000, false, old?.Calls ?? 0, 1, false);

                if (index < 0) stations.Add(station);
                else stations[index] = station;
                _saveRequired = true;
            }
        }
        catch (Exception ex)
        {
            LogError("SyncVideoStations", ex);
        }
    }

    private static void LogError(string methodName, Exception ex)
    {
    }

    internal static string ParseFirstPlaylistUrl(Stream stream, string playlistType)
    {
        try
        {
            using var reader = new System.IO.StreamReader(stream, leaveOpen: true);
            string content = reader.ReadToEnd();
            return playlistType switch
            {
                "m3u" => ParseM3uFirstUrl(content),
                "pls" => ParsePlsFirstUrl(content),
                "wpl" or "zpl" => ParseXmlPlaylistFirstUrl(content),
                _ => string.Empty
            };
        }
        catch { return string.Empty; }
    }

    private static string ParseM3uFirstUrl(string content)
    {
        foreach (string line in content.Split('\n'))
        {
            string trimmed = line.Trim();
            if (trimmed.Length > 0 && !trimmed.StartsWith('#'))
                return trimmed;
        }
        return string.Empty;
    }

    private static string ParsePlsFirstUrl(string content)
    {
        foreach (string line in content.Split('\n'))
        {
            string trimmed = line.Trim();
            if (trimmed.StartsWith("File1=", StringComparison.OrdinalIgnoreCase))
                return trimmed[6..].Trim();
        }
        return string.Empty;
    }

    private static string ParseXmlPlaylistFirstUrl(string content)
    {
        try
        {
            var doc = System.Xml.Linq.XDocument.Parse(content);
            return doc.Descendants()
                .FirstOrDefault(e => e.Name.LocalName.Equals("media", StringComparison.OrdinalIgnoreCase))
                ?.Attribute("src")?.Value ?? string.Empty;
        }
        catch { return string.Empty; }
    }
}
