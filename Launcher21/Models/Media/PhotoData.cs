using Android.Content;
using Android.OS;
using Android.Provider;
using Newtonsoft.Json;

namespace Launcher21
{
    public sealed class Photo
    {
        public int PhotoID { get; }
        public string Source { get; }
        public bool SourceInternet { get; }
        public bool Favorite { get; set; }
        // Stored as string: a Java Uri per photo would pin one JNI global reference each
        // (thousands for large galleries).
        public string FileUriString { get; }
        public Android.Net.Uri FileUri => Android.Net.Uri.Parse(FileUriString)!;
        public string Caption { get; }
        public DateTime CreationDate { get; }
        public string Photographer { get; }
        public string PhotographerUrl { get; }
        public bool ShowFavoriteButton { get; set; }
        public bool ZoomEnabled { get; set; }
        public bool IsSelected { get; set; }
        public bool DateIsEstimated { get; }

        public Photo(int id, string source, bool sourceInternet, Android.Net.Uri fileUri, string caption, 
            DateTime creationDate, bool favorite, bool showFavoriteIcon = false,
            string photographer = "", string photographerUrl = "", bool dateIsEstimated = false)
        {
            DateIsEstimated = dateIsEstimated;
            PhotoID = id;
            Source = source ?? throw new ArgumentNullException(nameof(source));
            SourceInternet = sourceInternet;
            FileUriString = (fileUri ?? throw new ArgumentNullException(nameof(fileUri))).ToString()!;
            Caption = caption ?? "";
            CreationDate = creationDate;
            Favorite = favorite;
            ShowFavoriteButton = showFavoriteIcon;
            Photographer = photographer ?? "";
            PhotographerUrl = photographerUrl ?? "";
            ZoomEnabled = false;
            IsSelected = false;
        }
    }

    public static class DataPoolPhoto
    {
        private const int UpdateIntervalHours = 6;
        private const int UpdateIntervalMinutes = 1; // ? Minimum 1 minute between ANY refresh attempts
        private const int PoolID = 2;
        private const int PexelsRefreshIntervalHours = 24;

        // Progressive local-photo scan: try these year-ranges in order until
        // at least PhotoLoadMinTarget photos are found. This keeps the initial
        // MediaStore query fast while still surfacing very old copied photos.
        private static readonly int[] PhotoLoadYearSteps = [2, 5, 10, 20, 50];
        private const int PhotoLoadMinTarget = 50; // desired minimum result count

        public static event EventHandler<DataPoolInitEventArgs>? InitFinished;

        // ? Thread-Safe Properties mit backing fields
        private static DateTime _updateLastTime = DateTime.MinValue;
        private static bool _isInitialized;

        public static DateTime UpdateLastTime
        {
            get { lock (_lockObject) { return _updateLastTime; } }
            private set { lock (_lockObject) { _updateLastTime = value; } }
        }

        public static bool IsInitialized
        {
            get { lock (_lockObject) { return _isInitialized; } }
            private set { lock (_lockObject) { _isInitialized = value; } }
        }

        public static List<Photo> Photos { get; private set; } = [];

        private static int _photoCountLocal;
        private static int _photoCountPexels;

        public static int PhotoCountLocal
        {
            get { lock (_lockObject) { return _photoCountLocal; } }
            private set { lock (_lockObject) { _photoCountLocal = value; } }
        }

        public static int PhotoCountPexels
        {
            get { lock (_lockObject) { return _photoCountPexels; } }
            private set { lock (_lockObject) { _photoCountPexels = value; } }
        }

        private static List<Photo> _photosBing = [];
        private static DateTime _bingLastFetch = DateTime.MinValue;
        private static List<Photo> _photosPexels = [];
        private static DateTime _pexelsLastFetch = DateTime.MinValue;
        private static List<Photo> _photosLocal = [];
        private static volatile bool _isBlocked;
        private static DateTime _updateLastTry = DateTime.MinValue;
        private static bool _isDataChanged;
        private static string _mediaStoreVersion = "";
        private static readonly SemaphoreSlim _initSemaphore = new(1, 1);
        private static readonly object _lockObject = new();
        private static Handler? _mainHandler;

        static DataPoolPhoto()
        {
            // Initialize handler safely
            InitializeMainHandler();
        }

        private static void InitializeMainHandler()
        {
            if (Looper.MainLooper is not null)
            {
                _mainHandler = new Handler(Looper.MainLooper);
            }
        }

        public static async Task Init(bool forceInit = false)
        {
            // Use semaphore instead of simple bool flag for better thread safety
            if (!await _initSemaphore.WaitAsync(0))
            {
                // Already initializing - trigger event with current state
                TriggerInitFinishedEvent();
                return;
            }

            try
            {
                var now = DateTime.Now;
                
                // ? Thread-Safe: Initialize if needed
                lock (_lockObject)
                {
                    if (Photos.Count == 0)
                    {
                        _isInitialized = false;
                        _isBlocked = false;
                        _updateLastTime = DateTime.MinValue;
                        _updateLastTry = DateTime.MinValue;
                    }
                }

                // ? Thread-Safe: Read state under lock
                bool isInitialized;
                DateTime updateLastTry;
                DateTime updateLastTime;
                lock (_lockObject)
                {
                    isInitialized = _isInitialized;
                    updateLastTry = _updateLastTry;
                    updateLastTime = _updateLastTime;
                }

                // ? FIX: ALWAYS enforce 1-minute cooldown between ANY refresh attempts
                var minutesSinceLastTry = (now - updateLastTry).TotalMinutes;
                if (minutesSinceLastTry < UpdateIntervalMinutes)
                {
                    TriggerInitFinishedEvent(); // Trigger with current state
                    return;
                }

                // Check if MediaStore version changed
                string currentMediaStoreVersion = MediaStore.GetVersion(Android.App.Application.Context);
                bool mediaStoreChanged = _mediaStoreVersion != currentMediaStoreVersion;
                
                // FIX: Use _updateLastTry for cooldown ("when did we last check?"),
                // not _updateLastTime ("when did data last change?").
                var hoursSinceLastTry = (now - updateLastTry).TotalHours;

                bool needsUpdate = !isInitialized || 
                                 mediaStoreChanged ||
                                 hoursSinceLastTry >= UpdateIntervalHours ||
                                 forceInit;
                

                if (needsUpdate)
                {
                    // ? Thread-Safe: Set _updateLastTry
                    lock (_lockObject)
                    {
                        _updateLastTry = now;
                        _mediaStoreVersion = currentMediaStoreVersion;
                    }

                    // Trigger MediaScanner for freshly copied/transferred files.
                    // Files placed via USB or file manager are not always indexed
                    // immediately by Android, so they would be invisible to the
                    // MediaStore query without an explicit scan request.
                    if (forceInit)
                    {
                        await TriggerMediaScanAsync();
                    }

                    await LoadPhotos(forceInit);
                }
            }
            catch (Exception ex)
            {
                LogError("Init", ex);
            }
            finally
            {
                TriggerInitFinishedEvent();
                _initSemaphore.Release();
            }
        }

        private static void TriggerInitFinishedEvent()
        {
            try
            {
                bool isInitialized;
                bool dataChanged;
                DateTime lastUpdate;
                
                // ? Thread-Safe: Read all state under ONE lock
                lock (_lockObject)
                {
                    _isInitialized = Photos.Count > 0;
                    isInitialized = _isInitialized;
                    dataChanged = _isDataChanged;
                    lastUpdate = _updateLastTime;
                    _isDataChanged = false; // Reset after reading
                }

                // Always invoke on UI thread for consistency - with null-check
                if (_mainHandler is not null)
                {
                    _mainHandler.Post(() =>
                    {
                        try
                        {
                            InitFinished?.Invoke(Android.App.Application.Context, 
                                new DataPoolInitEventArgs(PoolID, "photos", isInitialized, dataChanged, lastUpdate));
                        }
                        catch (Exception ex)
                        {
                            LogError("TriggerInitFinishedEvent", ex);
                        }
                    });
                }
                else
                {
                    // Fallback: invoke directly if handler not available
                    try
                    {
                        InitFinished?.Invoke(Android.App.Application.Context, 
                            new DataPoolInitEventArgs(PoolID, "photos", isInitialized, dataChanged, lastUpdate));
                    }
                    catch (Exception ex)
                    {
                        LogError("TriggerInitFinishedEvent direct", ex);
                    }
                }
            }
            catch (Exception ex)
            {
                LogError("TriggerInitFinishedEvent outer", ex);
            }
        }

        private static async Task TriggerMediaScanAsync()
        {
            try
            {
                await Task.Run(() =>
                {
                    try
                    {
                        var context = Android.App.Application.Context;

                        // Collect standard image directories to scan
                        var dirsToScan = new List<string>();

                        // Primary external storage pictures/DCIM
                        var extStorage = Android.OS.Environment.ExternalStorageDirectory?.AbsolutePath;
                        if (!string.IsNullOrEmpty(extStorage))
                        {
                            dirsToScan.Add(System.IO.Path.Combine(extStorage, "DCIM"));
                            dirsToScan.Add(System.IO.Path.Combine(extStorage, "Pictures"));
                            dirsToScan.Add(System.IO.Path.Combine(extStorage, "Download"));
                        }

                        // All external volumes (SD cards, USB)
                        var externalDirs = context.GetExternalFilesDirs(null);
                        if (externalDirs is not null)
                        {
                            foreach (var dir in externalDirs)
                            {
                                if (dir is null) continue;
                                // GetExternalFilesDirs returns app-specific paths like
                                // /storage/XXXX/Android/data/pkg/files – navigate up to the volume root
                                var root = dir.AbsolutePath;
                                for (int i = 0; i < 4; i++)
                                {
                                    var parent = System.IO.Path.GetDirectoryName(root);
                                    if (string.IsNullOrEmpty(parent)) break;
                                    root = parent;
                                }
                                if (!string.IsNullOrEmpty(root))
                                {
                                    dirsToScan.Add(System.IO.Path.Combine(root, "DCIM"));
                                    dirsToScan.Add(System.IO.Path.Combine(root, "Pictures"));
                                }
                            }
                        }

                        // Deduplicate and keep only existing directories
                        var existingPaths = dirsToScan
                            .Distinct()
                            .Where(System.IO.Directory.Exists)
                            .ToArray();

                        if (existingPaths.Length == 0) return;

                        // MediaScannerConnection.ScanFile accepts individual files;
                        // we collect all image files in the target directories first.
                        var imageExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                        {
                            ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".heic", ".heif"
                        };

                        var filesToScan = new List<string>();
                        foreach (var dir in existingPaths)
                        {
                            try
                            {
                                var files = System.IO.Directory.EnumerateFiles(
                                    dir, "*", System.IO.SearchOption.AllDirectories);
                                foreach (var file in files)
                                {
                                    if (imageExtensions.Contains(System.IO.Path.GetExtension(file)))
                                        filesToScan.Add(file);
                                }
                            }
                            catch { /* directory not accessible */ }
                        }

                        if (filesToScan.Count == 0) return;

                        // Scan asynchronously via MediaScannerConnection – fire and forget.
                        // The MediaStore will be updated in the background; the subsequent
                        // LoadLocalPhotos call will pick up any newly indexed files.
                        Android.Media.MediaScannerConnection.ScanFile(
                            context,
                            filesToScan.ToArray(),
                            null,
                            null);

                        // Give the scanner a moment to register files before we query MediaStore
                        System.Threading.Thread.Sleep(800);
                    }
                    catch (Exception ex)
                    {
                        LogError("TriggerMediaScanAsync inner", ex);
                    }
                });
            }
            catch (Exception ex)
            {
                LogError("TriggerMediaScanAsync", ex);
            }
        }

        private static async Task LoadPhotos(bool forceInit = false)
        {
            try
            {
                var tasks = new List<Task>();

                // Bing fallback: use when no Pexels API key and no photo permission
                string? pexelsKey = Android.App.Application.Context.Resources?.GetString(Resource.String.pexels_api_key);
                bool useBingFallback = string.IsNullOrEmpty(pexelsKey) &&
                                       !PermissionCheck.PermissionManager.HasPhotoPermission();

                if (useBingFallback)
                {
                    bool bingExpired;
                    lock (_lockObject)
                    {
                        bingExpired = (DateTime.Now - _bingLastFetch).TotalHours >= 24;
                    }
                    if (forceInit || _photosBing.Count == 0 || bingExpired)
                        tasks.Add(LoadBingPhotos());
                }
                else
                {
                    // Permission was granted in the meantime: drop the fallback images and scan all local photos
                    lock (_lockObject)
                    {
                        if (_photosBing.Count > 0)
                        {
                            _photosBing.Clear();
                            forceInit = true;
                        }
                    }

                    // Pexels: refresh every 24h or on forceInit
                    bool shouldLoadPexels;
                    lock (_lockObject)
                    {
                        bool pexelsExpired = (DateTime.Now - _pexelsLastFetch).TotalHours >= PexelsRefreshIntervalHours;
                        shouldLoadPexels = forceInit || _photosPexels.Count == 0 || pexelsExpired;
                    }
                    if (shouldLoadPexels)
                        tasks.Add(LoadPexelsPhotos());
                }

                bool isFirstLoad;
                lock (_lockObject)
                {
                    isFirstLoad = !_isInitialized || Photos.Count == 0;
                }

                if (!useBingFallback)
                {
                    if (isFirstLoad || forceInit)
                    {
                        // Full progressive scan: expand year range until enough photos found.
                        // This handles both first-load and user-triggered refresh (forceInit),
                        // and correctly finds photos copied from other devices that carry
                        // their original (possibly very old) DateModified timestamps.
                        tasks.Add(LoadLocalPhotosProgressive());
                    }
                    else
                    {
                        // Delta-update: only fetch photos newer than our last successful load.
                        tasks.Add(LoadLocalPhotos(UpdateLastTime));
                    }
                }

                await Task.WhenAll(tasks);

                if (_isBlocked) return;

                lock (_lockObject)
                {
                    _isBlocked = true;

                    try
                    {
                        List<Photo> newPhotos = [];

                        if (isFirstLoad || forceInit)
                        {
                            // Full load: Bing fallback OR Pexels + complete Local scan.
                            // forceInit replaces the entire local list so that files with
                            // old DateModified (copied from another device) are included.
                            if (_photosBing.Count > 0)
                            {
                                newPhotos.AddRange(_photosBing);
                            }
                            else
                            {
                                _photoCountPexels = _photosPexels.Count;
                                newPhotos.AddRange(_photosPexels);
                                _photoCountLocal = _photosLocal.Count;
                                newPhotos.AddRange(_photosLocal);
                                _photosLocal.Clear();
                            }
                        }
                        else
                        {
                            // Delta-Update - Merge changes intelligently
                            // 0. Bing fallback (mutually exclusive with Pexels + Local)
                            if (_photosBing.Count > 0)
                            {
                                newPhotos.AddRange(_photosBing);
                            }
                            else
                            {
                                // 1. Use current Pexels photos (refreshed or cached)
                                if (_photosPexels.Count > 0)
                                {
                                    newPhotos.AddRange(_photosPexels);
                                }
                                else
                                {
                                    var existingPexelsPhotos = Photos.Where(p => p.Source == "pexels").ToList();
                                    newPhotos.AddRange(existingPexelsPhotos);
                                }

                                // 2. Merge local photos: Remove deleted, Update modified, Add new
                                var existingLocalPhotos = Photos.Where(p => p.Source != "pexels").ToList();
                                var newLocalPhotoIds = _photosLocal.Select(p => p.PhotoID).ToHashSet();
                                var deltaPhotoIds = _photosLocal.Select(p => p.PhotoID).ToHashSet();

                                // Keep existing photos that are NOT in delta (unchanged)
                                foreach (var existingPhoto in existingLocalPhotos)
                                {
                                    if (!deltaPhotoIds.Contains(existingPhoto.PhotoID))
                                        newPhotos.Add(existingPhoto);
                                }

                                // Add/Update photos from delta
                                newPhotos.AddRange(_photosLocal);
                                _photosLocal.Clear();

                                _photoCountLocal = newPhotos.Count(p => p.Source != "pexels" && p.Source != "bing");
                            }
                        }

                        _isDataChanged = IsDataChanged(Photos, newPhotos);
                        Photos.Clear();
                        Photos.AddRange(newPhotos);

                        // FIX: _updateLastTime nur bei tatsächlicher Datenänderung aktualisieren.
                        if (_isDataChanged)
                        {
                            _updateLastTime = DateTime.Now;
                        }
                    }
                    finally
                    {
                        _isBlocked = false;
                    }
                }
            }
            catch (Exception ex)
            {
                LogError("LoadPhotos", ex);
                _isBlocked = false;
            }
        }

        private static bool IsDataChanged(List<Photo> oldList, List<Photo> newList)
        {
            try
            {
                if (oldList.Count != newList.Count) return true;

                for (int i = 0; i < oldList.Count; i++)
                {
                    if (oldList[i].FileUriString != newList[i].FileUriString) return true;
                }

                return false;
            }
            catch (Exception ex)
            {
                LogError("IsDataChanged", ex);
                return true;
            }
        }

        /// <summary>
        /// Progressively widens the date window (2 → 5 → 10 → 20 → 50 years) until
        /// at least <see cref="PhotoLoadMinTarget"/> photos are found, or all time is covered.
        /// This avoids loading thousands of photos unnecessarily while still surfacing
        /// very old images that were copied from another device.
        /// </summary>
        private static async Task LoadLocalPhotosProgressive()
        {
            foreach (int years in PhotoLoadYearSteps)
            {
                await LoadLocalPhotos(DateTime.Now.AddYears(-years));

                int count;
                lock (_lockObject) { count = _photosLocal.Count; }

                if (count >= PhotoLoadMinTarget)
                    return;
            }

            // Last resort: scan everything (year 1 as lower bound)
            await LoadLocalPhotos(new DateTime(1970, 1, 1));
        }

        private static async Task LoadLocalPhotos(DateTime fromDate)
        {
            await Task.Run(() =>
            {
                Android.Database.ICursor? cursor = null;
                try
                {
                    List<Photo> curPhotos = [];
                    var contentUri = MediaStore.Images.Media.ExternalContentUri;
                    
                    if (contentUri is null)
                    {
                        LogError("LoadLocalPhotos", new InvalidOperationException("ExternalContentUri is null"));
                        return;
                    }

                    int startDateSeconds = (int)(fromDate.ToUniversalTime()
                        .Subtract(new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc))
                        .TotalSeconds);
                    
                    string[] selectionArgs = [startDateSeconds.ToString()];
                    string? externalFilePath = Android.App.Application.Context.GetExternalFilesDir(null)?.AbsolutePath;

                    cursor = (int)Build.VERSION.SdkInt < 29
                        ? LoadLocalPhotosPreAndroid10(contentUri, selectionArgs, externalFilePath, curPhotos)
                        : LoadLocalPhotosAndroid10Plus(contentUri, selectionArgs, externalFilePath, curPhotos);

                    cursor?.Close();

                    if (curPhotos.Count > 0 && !_isBlocked)
                    {
                        lock (_lockObject)
                        {
                            _photosLocal.Clear();
                            _photosLocal.AddRange(curPhotos);
                        }
                    }
                }
                catch (Exception ex)
                {
                    LogError("LoadLocalPhotos", ex);
                    cursor?.Close();
                }
            });
        }

        private static Android.Database.ICursor? LoadLocalPhotosPreAndroid10(
            Android.Net.Uri contentUri, string[] selectionArgs, string? externalFilePath, List<Photo> curPhotos)
        {
            Android.Database.ICursor? cursor = null;
            try
            {
                string[] projection = 
                [ 
                    MediaStore.Images.Media.InterfaceConsts.Id, 
                    MediaStore.Images.Media.InterfaceConsts.DisplayName, 
                    MediaStore.Images.Media.InterfaceConsts.DateModified, 
                    MediaStore.Images.Media.InterfaceConsts.DateTaken 
                ];

                string selection = $"{MediaStore.Images.Media.InterfaceConsts.DateModified} >= ?";
                string sortOrder = $"{MediaStore.Images.Media.InterfaceConsts.DateModified} DESC";

                cursor = Android.App.Application.Context.ContentResolver?.Query(
                    contentUri, projection, selection, selectionArgs, sortOrder);

                if (cursor is null) return null;

                int columnIndexId = cursor.GetColumnIndexOrThrow(MediaStore.Images.Media.InterfaceConsts.Id);
                int columnIndexName = cursor.GetColumnIndexOrThrow(MediaStore.Images.Media.InterfaceConsts.DisplayName);
                int columnIndexDate = cursor.GetColumnIndexOrThrow(MediaStore.Images.Media.InterfaceConsts.DateModified);

                ProcessCursorPhotos(cursor, columnIndexId, columnIndexName, columnIndexDate, -1, externalFilePath, curPhotos);

                                return cursor;
            }
            catch (Exception ex)
            {
                cursor?.Close();
                LogError("LoadLocalPhotosPreAndroid10", ex);
                return null;
            }
        }

        private static Android.Database.ICursor? LoadLocalPhotosAndroid10Plus(
            Android.Net.Uri contentUri, string[] selectionArgs, string? externalFilePath, List<Photo> curPhotos)
        {
            Android.Database.ICursor? cursor = null;
            try
            {
                if (Build.VERSION.SdkInt < BuildVersionCodes.Q)
                {
                    return LoadLocalPhotosPreAndroid10(contentUri, selectionArgs, externalFilePath, curPhotos);
                }

                string[] projection = 
                [ 
                    MediaStore.Images.Media.InterfaceConsts.Id, 
                    MediaStore.Images.Media.InterfaceConsts.RelativePath, 
                    MediaStore.Images.Media.InterfaceConsts.DisplayName, 
                    MediaStore.Images.Media.InterfaceConsts.DateModified, 
                    MediaStore.Images.Media.InterfaceConsts.DateTaken 
                ];

                string selection = $"{MediaStore.Images.Media.InterfaceConsts.DateModified} >= ?";
                string sortOrder = $"{MediaStore.Images.Media.InterfaceConsts.DateModified} DESC";

                cursor = Android.App.Application.Context.ContentResolver?.Query(
                    contentUri, projection, selection, selectionArgs, sortOrder);

                if (cursor is null) return null;

                int columnIndexId = cursor.GetColumnIndexOrThrow(MediaStore.Images.Media.InterfaceConsts.Id);
                int columnIndexPath = cursor.GetColumnIndexOrThrow(MediaStore.Images.Media.InterfaceConsts.RelativePath);
                int columnIndexName = cursor.GetColumnIndexOrThrow(MediaStore.Images.Media.InterfaceConsts.DisplayName);
                int columnIndexDate = cursor.GetColumnIndexOrThrow(MediaStore.Images.Media.InterfaceConsts.DateModified);

                ProcessCursorPhotos(cursor, columnIndexId, columnIndexName, columnIndexDate, columnIndexPath, externalFilePath, curPhotos);

                return cursor;
            }
            catch (Exception ex)
            {
                cursor?.Close();
                LogError("LoadLocalPhotosAndroid10Plus", ex);
                return null;
            }
        }

        private static void ProcessCursorPhotos(Android.Database.ICursor cursor, int columnIndexId, 
            int columnIndexName, int columnIndexDate, int columnIndexPath, string? externalFilePath, List<Photo> curPhotos)
        {
            try
            {
                while (cursor.MoveToNext())
                {
                    if (!int.TryParse(cursor.GetString(columnIndexId), out int imageId))
                        continue;

                    string imageName = cursor.GetString(columnIndexName) ?? "";
                    string imagePath = "";

                    if (columnIndexPath != -1 && externalFilePath is not null)
                    {
                        string? relativePath = cursor.GetString(columnIndexPath);
                        imagePath = $"{externalFilePath}/{relativePath}{imageName}";
                    }

                    string? dateString = cursor.GetString(columnIndexDate);
                    DateTime imageDate = DateTime.MinValue;
                    
                    if (!string.IsNullOrEmpty(dateString) && double.TryParse(dateString, out double seconds))
                    {
                        try
                        {
                            imageDate = new DateTime(1970, 1, 1) + TimeSpan.FromSeconds(seconds);
                        }
                        catch (Exception ex)
                        {
                            LogError("ProcessCursorPhotos date parse", ex);
                        }
                    }

                    bool dateIsEstimated = true;
                    int columnIndexTaken = cursor.GetColumnIndex(MediaStore.Images.Media.InterfaceConsts.DateTaken);
                    if (columnIndexTaken >= 0 && !cursor.IsNull(columnIndexTaken))
                    {
                        long takenMs = cursor.GetLong(columnIndexTaken);
                        if (takenMs > 0)
                        {
                            try
                            {
                                imageDate = DateTimeOffset.FromUnixTimeMilliseconds(takenMs).LocalDateTime;
                                dateIsEstimated = false;
                            }
                            catch (Exception ex)
                            {
                                LogError("ProcessCursorPhotos date taken", ex);
                            }
                        }
                    }

                    using var contentUri = ContentUris.WithAppendedId(MediaStore.Images.Media.ExternalContentUri!, imageId);
                    string source = imagePath.Contains("/camera/", StringComparison.OrdinalIgnoreCase) 
                        ? "camera" 
                        : "other";

                    curPhotos.Add(new Photo(imageId, source, false, contentUri, imageName, imageDate, false, false, "", "", dateIsEstimated));
                }
            }
            catch (Exception ex)
            {
                LogError("ProcessCursorPhotos", ex);
            }
        }

        public static List<Photo> GetPhotos()
        {
            try
            {
                lock (_lockObject)
                {
                    return !_isBlocked ? [.. Photos] : [];
                }
            }
            catch (Exception ex)
            {
                LogError("GetPhotos", ex);
                return [];
            }
        }

        public static void Dispose()
        {
            bool acquired = false;
            try
            {
                acquired = _initSemaphore.Wait(TimeSpan.FromSeconds(5));

                lock (_lockObject)
                {
                    Photos.Clear();
                    _photosBing.Clear();
                    _bingLastFetch = DateTime.MinValue;
                    _photosPexels.Clear();
                    _pexelsLastFetch = DateTime.MinValue;
                    _photosLocal.Clear();
                    _isInitialized = false;
                    _isBlocked = false;
                    _photoCountLocal = 0;
                    _photoCountPexels = 0;
                    _updateLastTime = DateTime.MinValue;
                    _updateLastTry = DateTime.MinValue;
                    _isDataChanged = false;
                }
            }
            catch (Exception ex)
            {
                LogError("Dispose", ex);
            }
            finally
            {
                if (acquired)
                    _initSemaphore.Release();
            }
        }

        /// <summary>
        /// Resets the cooldown so the next Init call loads the photos again.
        /// </summary>
        public static void Invalidate()
        {
            lock (_lockObject) { _updateLastTry = DateTime.MinValue; }
        }

        public static void RemovePhotos(List<Photo> photoList)
        {
            if (photoList is null || photoList.Count == 0) return;

            try
            {
                lock (_lockObject)
                {
                    foreach (Photo curPhoto in photoList)
                    {
                        Photos.RemoveAll(x => x.PhotoID == curPhoto.PhotoID);
                    }
                }
            }
            catch (Exception ex)
            {
                LogError("RemovePhotos", ex);
            }
        }

        private static async Task LoadBingPhotos()
        {
            try
            {
                string countryCode = CountryService.DetectFromLocale().Code;
                var bingImages = await BingWallpaperService.GetImagesAsync(countryCode).ConfigureAwait(false);

                if (bingImages.Count > 0)
                {
                    var rnd = new Random();
                    var now = DateTime.Now;
                    var rangeStart = now.AddYears(-PhotoLoadYearSteps[^1]);
                    int rangeTotalDays = (int)(now - rangeStart).TotalDays;

                    List<Photo> photoList = [];
                    foreach (var img in bingImages)
                    {
                        var uri = Android.Net.Uri.Parse(img.Link);
                        if (uri is null) continue;
                        var date = img.Date != DateTime.MinValue ? img.Date : rangeStart.AddDays(rnd.Next(0, rangeTotalDays));
                        photoList.Add(new Photo(img.ID * -1, "bing", true, uri, img.Description, date, false));
                    }

                    if (photoList.Count > 0)
                    {
                        lock (_lockObject)
                        {
                            _photosBing.Clear();
                            _photosBing.AddRange(photoList);
                            _bingLastFetch = DateTime.Now;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                LogError("LoadBingPhotos", ex);
            }
        }

        private static async Task LoadPexelsPhotos()
        {
            try
            {
                PexelsImages pexelsImages = new();
                List<PexelsImage>? pexelsList = await pexelsImages.GetImages();

                if (pexelsList is not null && pexelsList.Count > 0)
                {
                    List<Photo> photoList = [];

                    // Spread Pexels photos across the local photo date range so they
                    // interleave naturally when sorted by date instead of all appearing
                    // at the top (the Pexels API does not provide a creation date).
                    var rnd = new Random();
                    var now = DateTime.Now;
                    var rangeStart = now.AddYears(-PhotoLoadYearSteps[^1]);
                    int rangeTotalDays = (int)(now - rangeStart).TotalDays;

                    foreach (PexelsImage image in pexelsList)
                    {
                        try
                        {
                            var uri = Android.Net.Uri.Parse(image.Link);
                            if (uri is not null)
                            {
                                var randomDate = rangeStart.AddDays(rnd.Next(0, rangeTotalDays));
                                photoList.Add(new Photo(image.ID * -1, "pexels", true, uri, image.Description, randomDate, true,
                                    photographer: image.Photographer, photographerUrl: image.PhotographerUrl));
                            }
                        }
                        catch (Exception ex)
                        {
                            LogError($"LoadPexelsPhotos Uri.Parse for {image.Link}", ex);
                        }
                    }

                    if (photoList.Count > 0)
                    {
                        lock (_lockObject)
                        {
                            _photosPexels.Clear();
                            _photosPexels.AddRange(photoList);
                            _pexelsLastFetch = DateTime.Now;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                LogError("LoadPexelsPhotos", ex);
            }
        }

        private static void LogError(string methodName, Exception ex)
        {
        }
    }

    // --- Pexels Integration ---

    public sealed class PexelsImage
    {
        public int ID { get; set; }
        public string Description { get; set; }
        public string Link { get; set; }
        public string Photographer { get; set; }
        public string PhotographerUrl { get; set; }

        public PexelsImage(int id, string description, string link, string photographer, string photographerUrl = "")
        {
            ID = id;
            Description = description ?? "";
            Link = link ?? throw new ArgumentNullException(nameof(link));
            Photographer = photographer ?? "";
            PhotographerUrl = photographerUrl ?? "";
        }
    }

    public sealed class PexelsSearchResponse
    {
        [JsonProperty("total_results")]
        public int TotalResults { get; set; }

        [JsonProperty("page")]
        public int Page { get; set; }

        [JsonProperty("per_page")]
        public int PerPage { get; set; }

        [JsonProperty("photos")]
        public List<PexelsPhoto>? Photos { get; set; }

        [JsonProperty("next_page")]
        public string? NextPage { get; set; }
    }

    public sealed class PexelsPhoto
    {
        [JsonProperty("id")]
        public int Id { get; set; }

        [JsonProperty("photographer")]
        public string? Photographer { get; set; }

        [JsonProperty("photographer_url")]
        public string? PhotographerUrl { get; set; }

        [JsonProperty("src")]
        public PexelsPhotoSrc? Src { get; set; }

        [JsonProperty("alt")]
        public string? Alt { get; set; }
    }

    public sealed class PexelsPhotoSrc
    {
        [JsonProperty("original")]
        public string? Original { get; set; }

        [JsonProperty("large2x")]
        public string? Large2x { get; set; }

        [JsonProperty("large")]
        public string? Large { get; set; }

        [JsonProperty("medium")]
        public string? Medium { get; set; }

        [JsonProperty("small")]
        public string? Small { get; set; }

        [JsonProperty("landscape")]
        public string? Landscape { get; set; }

        [JsonProperty("tiny")]
        public string? Tiny { get; set; }
    }

    public sealed class PexelsImages
    {
        private const string ApiBaseUrl = "https://api.pexels.com/v1/search";
        private const int MaxPerPage = 80;
        private const int TotalImagesTarget = 500;
        private const int ActiveCategoryCount = 6;
        private const int MaxRandomStartPage = 10;

        private static readonly string[] AllCategories =
        [
            "landscape", "nature", "travel", "architecture", "wallpaper", "abstract art",
            "mountains", "ocean", "forest", "sunset", "city skyline", "flowers",
            "wildlife", "desert", "aurora borealis", "waterfall", "autumn leaves",
            "snow winter", "tropical beach", "starry night sky", "countryside",
            "macro photography", "aerial view", "coastal cliffs", "garden",
            "cute animals", "birds", "underwater marine life", "horses", "puppies kittens"
        ];

        private List<PexelsImage>? _imageList;
        private bool _isInitialized;
        private readonly object _lockObject = new();
        private readonly string? _apiKey;
        private static readonly System.Net.Http.HttpClient _sharedHttpClient = new();
        private static bool _httpClientConfigured;

        public PexelsImages()
        {
            _apiKey = Android.App.Application.Context.Resources?.GetString(Resource.String.pexels_api_key);
        }

        public async Task Init()
        {
            lock (_lockObject)
            {
                if (_isInitialized) return;
            }

            if (string.IsNullOrEmpty(_apiKey)) return;

            try
            {
                var allImages = new List<PexelsImage>();
                var rnd = new Random();
                var selectedCategories = AllCategories
                    .OrderBy(_ => rnd.Next())
                    .Take(ActiveCategoryCount)
                    .ToArray();
                int imagesPerCategory = TotalImagesTarget / selectedCategories.Length;
                var seenIds = new HashSet<int>();

                if (!_httpClientConfigured && !string.IsNullOrEmpty(_apiKey))
                {
                    _sharedHttpClient.DefaultRequestHeaders.Remove("Authorization");
                    _sharedHttpClient.DefaultRequestHeaders.Add("Authorization", _apiKey);
                    _httpClientConfigured = true;
                }

                foreach (var category in selectedCategories)
                {
                    int remaining = imagesPerCategory;
                    int page = rnd.Next(1, MaxRandomStartPage + 1);

                    while (remaining > 0)
                    {
                        int perPage = Math.Min(remaining, MaxPerPage);
                        var url = $"{ApiBaseUrl}?query={Uri.EscapeDataString(category)}&per_page={perPage}&page={page}&orientation=landscape";

                        var response = await _sharedHttpClient.GetStringAsync(url);
                        var searchResult = JsonConvert.DeserializeObject<PexelsSearchResponse>(response);

                        if (searchResult?.Photos is null || searchResult.Photos.Count == 0)
                            break;

                        foreach (var photo in searchResult.Photos)
                        {
                            if (!seenIds.Add(photo.Id))
                                continue;

                            var imageUrl = photo.Src?.Landscape ?? photo.Src?.Large ?? photo.Src?.Medium;
                            if (string.IsNullOrEmpty(imageUrl)) continue;

                            string caption = !string.IsNullOrEmpty(photo.Alt)
                                ? $"{photo.Alt} (Photo: {photo.Photographer})"
                                : $"Photo: {photo.Photographer}";

                            allImages.Add(new PexelsImage(photo.Id, caption, imageUrl, photo.Photographer ?? "", photo.PhotographerUrl ?? ""));
                        }

                        remaining -= searchResult.Photos.Count;
                        page++;

                        if (string.IsNullOrEmpty(searchResult.NextPage))
                            break;
                    }
                }

                lock (_lockObject)
                {
                    _imageList = allImages;
                    _isInitialized = true;
                }
            }
            catch (Exception ex)
            {
                LogError("Init", ex);
            }
        }

        public async Task<List<PexelsImage>?> GetImages()
        {
            if (!_isInitialized)
            {
                await Init();
            }

            lock (_lockObject)
            {
                return _imageList?.ToList();
            }
        }

        private static void LogError(string methodName, Exception ex)
        {
        }
    }
}
