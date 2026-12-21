using Android.Content;
using Android.OS;
using Android.Provider;

namespace Launcher21.Helpers
{
    /// <summary>
    /// Daily automatic backups based on <see cref="DataTransfer"/> packages.
    /// Backups are stored in Documents/Launcher21/Backups (survives uninstall) and kept for <see cref="KeepDays"/> days.
    /// The backup code is kept in SecureStorage (Android Keystore). Only if the user actively created/viewed a code,
    /// backups contain service credentials; otherwise they are created without credentials.
    /// </summary>
    public static class DataBackup
    {
        public const int KeepDays = 7;
        public const string EnabledKey = "AutoBackupEnabled";
        private const string LastBackupKey = "AutoBackupLast";
        private const string CodeKey = "AutoBackupCode";
        private const string CodeAcknowledgedKey = "AutoBackupCodeAcknowledged";
        private const string SecretsKeyName = "AutoBackupSecretsKey";
        // Separate SharedPreferences file which is the only content included in Android Auto Backup (see Resources/xml/backup_rules.xml),
        // so the code survives a reinstall although the Keystore-bound SecureStorage does not
        public const string RecoveryPrefsName = "Launcher21BackupRecovery";
        private const string FilePrefix = "Launcher21_Backup_";
        private static readonly string RelativeFolder = Path.Combine(Android.OS.Environment.DirectoryDocuments!, "Launcher21", "Backups") + "/";
        private static readonly SimpleStorage Storage = new("DataBackup");
        private static int _running;

        public sealed record BackupFile(string Name, DateTime Created, Android.Net.Uri? Uri, string? Path);

        public static bool Enabled
        {
            get => Storage.Get(EnabledKey, true);
            set => Storage.Put(EnabledKey, value);
        }

        public static DateTime LastBackup => Storage.Get(LastBackupKey, DateTime.MinValue);

        /// <summary>Returns the stored backup code without creating one; null if none is stored or it cannot be read.</summary>
        public static async Task<string?> GetStoredCodeAsync()
        {
            string? code = null;
            try { code = await Microsoft.Maui.Storage.SecureStorage.Default.GetAsync(CodeKey).ConfigureAwait(false); }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            if (!string.IsNullOrEmpty(code))
            {
                if (GetRecoveryCode() != code) SetRecoveryCode(code);
                return code;
            }

            // Reinstall
            code = GetRecoveryCode();
            if (string.IsNullOrEmpty(code)) return null;
            try { await Microsoft.Maui.Storage.SecureStorage.Default.SetAsync(CodeKey, code).ConfigureAwait(false); }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            Storage.Put(CodeAcknowledgedKey, true);
            return code;
        }

        /// <summary>True once the user has seen the backup code (or entered it himself).</summary>
        public static bool CodeAcknowledged
        {
            get => Storage.Get(CodeAcknowledgedKey, false);
            set => Storage.Put(CodeAcknowledgedKey, value);
        }

        private static ISharedPreferences? RecoveryPrefs =>
            Android.App.Application.Context.GetSharedPreferences(RecoveryPrefsName, FileCreationMode.Private);

        private static string? GetRecoveryCode()
        {
            try { return RecoveryPrefs?.GetString(CodeKey, null); }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); return null; }
        }

        private static void SetRecoveryCode(string code)
        {
            try
            {
                RecoveryPrefs?.Edit()?.PutString(CodeKey, code)?.Commit();
                new Android.App.Backup.BackupManager(Android.App.Application.Context).DataChanged();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Hidden random key protecting credentials and Matter fabric in backups without user code.
        /// Kept only in the recovery prefs (Android Auto Backup), so it is available again after a reinstall or on a new device with the same Google account.
        /// </summary>
        public static string? GetSecretsKey(bool create)
        {
            try
            {
                string? key = RecoveryPrefs?.GetString(SecretsKeyName, null);
                if (!string.IsNullOrEmpty(key) || !create) return key;
                key = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
                RecoveryPrefs?.Edit()?.PutString(SecretsKeyName, key)?.Commit();
                new Android.App.Backup.BackupManager(Android.App.Application.Context).DataChanged();
                return key;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); return null; }
        }

        /// <summary>Returns the backup code; a random code is created on first use (only on active user request).</summary>
        public static async Task<string> GetCodeAsync()
        {
            string? code = await GetStoredCodeAsync().ConfigureAwait(false);
            if (!string.IsNullOrEmpty(code)) return code;
            code = System.Security.Cryptography.RandomNumberGenerator.GetString("ABCDEFGHJKLMNPQRSTUVWXYZ23456789", 8);
            await SetCodeAsync(code).ConfigureAwait(false);
            CodeAcknowledged = false;
            return code;
        }

        public static async Task SetCodeAsync(string code)
        {
            await Microsoft.Maui.Storage.SecureStorage.Default.SetAsync(CodeKey, code).ConfigureAwait(false);
            SetRecoveryCode(code);
            CodeAcknowledged = true;
        }

        /// <summary>Shows the code with a copy button; returns the pressed button label (copy keeps the dialog loop open).</summary>
        public static async Task<string?> ShowCodeDialogAsync(Context context, string code, string? extraButton)
        {
            var dialogs = new Dialogs(context);
            string title = context.GetString(Resource.String.Backup);
            string message = context.GetString(Resource.String.BackupShowCode).Replace("#1", code);
            string copy = context.GetString(Resource.String.BackupCopyCode);
            string ok = context.GetString(Resource.String.OK);
            while (true)
            {
                string? answer = extraButton is null
                    ? await dialogs.QuestionBox(title, message, ok, null, copy)
                    : await dialogs.QuestionBox(title, message, extraButton, ok, copy);
                if (answer != copy) return answer;
                await Microsoft.Maui.ApplicationModel.DataTransfer.Clipboard.Default.SetTextAsync(code);
                Android.Widget.Toast.MakeText(context, Resource.String.BackupCodeCopied, Android.Widget.ToastLength.Short)?.Show();
            }
        }

        /// <summary>
        /// Creates a backup if enabled and the last backup is older than one day.
        /// No automatic backup during the first day after installation, so a fresh (empty) installation
        /// does not create backups before the user had the chance to restore an earlier one.
        /// </summary>
        public static async Task RunIfDueAsync()
        {
            if (!Enabled || DateTime.Now - LastBackup < TimeSpan.FromDays(1) || IsFreshInstallation()) return;
            try { await CreateBackupAsync().ConfigureAwait(false); }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static DateTime? _firstInstall;

        private static bool IsFreshInstallation()
        {
            try
            {
                if (_firstInstall is null)
                {
                    var context = Android.App.Application.Context;
                    var info = context.PackageManager?.GetPackageInfo(context.PackageName!, 0);
                    _firstInstall = info is null ? DateTime.MinValue : DateTimeOffset.FromUnixTimeMilliseconds(info.FirstInstallTime).LocalDateTime;
                }
                return _firstInstall > DateTime.Now.AddDays(-1);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); return false; }
        }

        public static async Task<bool> CreateBackupAsync()
        {
            if (Interlocked.Exchange(ref _running, 1) == 1) return false;
            try
            {
                // Credentials are only included if the user knows the code (actively created or viewed it)
                string? code = CodeAcknowledged ? await GetStoredCodeAsync().ConfigureAwait(false) : null;
                bool includeSecrets = !string.IsNullOrEmpty(code);

                byte[] package = await Task.Run(() => DataTransfer.CreatePackage(includeSecrets ? code! : DataTransfer.NoSecretsCode,
                    DataTransfer.TransferScope.All, includeSecrets, includeSecrets ? null : GetSecretsKey(true))).ConfigureAwait(false);
                WriteFile($"{FilePrefix}{DateTime.Now:yyyyMMdd_HHmmss}{DataTransfer.FileExtension}", package);
                Storage.Put(LastBackupKey, DateTime.Now);
                DeleteOldBackups();
                return true;
            }
            finally
            {
                Interlocked.Exchange(ref _running, 0);
            }
        }

        public static List<BackupFile> GetBackups()
        {
            var result = new List<BackupFile>();
            try
            {
                if (Build.VERSION.SdkInt >= BuildVersionCodes.Q)
                {
                    var resolver = Android.App.Application.Context.ContentResolver!;
                    var collection = MediaStore.Files.GetContentUri(MediaStore.VolumeExternal)!;
                    string[] projection = [IBaseColumns.Id, MediaStore.IMediaColumns.DisplayName, MediaStore.IMediaColumns.DateAdded];
                    using var cursor = resolver.Query(collection, projection,
                        $"{MediaStore.IMediaColumns.RelativePath}=? AND {MediaStore.IMediaColumns.DisplayName} LIKE ?",
                        [RelativeFolder, FilePrefix + "%"], null);
                    while (cursor?.MoveToNext() == true)
                    {
                        long id = cursor.GetLong(0);
                        string name = cursor.GetString(1) ?? string.Empty;
                        var created = DateTimeOffset.FromUnixTimeSeconds(cursor.GetLong(2)).LocalDateTime;
                        result.Add(new BackupFile(name, created, ContentUris.WithAppendedId(collection, id), null));
                    }

                    // MediaStore only lists files of the current installation - files of earlier
                    // installations (e.g. after reinstall) are only visible via direct folder access
                    var publicFolder = Path.Combine(Android.OS.Environment.ExternalStorageDirectory!.AbsolutePath, RelativeFolder);
                    if (Directory.Exists(publicFolder))
                    {
                        foreach (var file in Directory.GetFiles(publicFolder, FilePrefix + "*"))
                        {
                            string name = Path.GetFileName(file);
                            if (!result.Any(b => b.Name == name))
                                result.Add(new BackupFile(name, File.GetLastWriteTime(file), null, file));
                        }
                    }
                }
                else if (GetLegacyFolder() is { } folder && Directory.Exists(folder))
                {
                    foreach (var file in Directory.GetFiles(folder, FilePrefix + "*"))
                        result.Add(new BackupFile(Path.GetFileName(file), File.GetLastWriteTime(file), null, file));
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            return result.OrderByDescending(b => b.Created).ToList();
        }

        public static byte[] ReadBackup(BackupFile backup)
        {
            if (backup.Path is not null) return File.ReadAllBytes(backup.Path);
            using var stream = Android.App.Application.Context.ContentResolver!.OpenInputStream(backup.Uri!)!;
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            return ms.ToArray();
        }

        private static void WriteFile(string name, byte[] data)
        {
            if (Build.VERSION.SdkInt >= BuildVersionCodes.Q)
            {
                var resolver = Android.App.Application.Context.ContentResolver!;
                var values = new ContentValues();
                values.Put(MediaStore.IMediaColumns.DisplayName, name);
                values.Put(MediaStore.IMediaColumns.MimeType, "application/octet-stream");
                values.Put(MediaStore.IMediaColumns.RelativePath, RelativeFolder);
                var uri = resolver.Insert(MediaStore.Files.GetContentUri(MediaStore.VolumeExternalPrimary)!, values)
                    ?? throw new IOException("Backup file could not be created.");
                using var stream = resolver.OpenOutputStream(uri) ?? throw new IOException("Backup file could not be opened.");
                stream.Write(data, 0, data.Length);
            }
            else if (GetLegacyFolder() is { } folder)
            {
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(Path.Combine(folder, name), data);
            }
        }

        private static void DeleteOldBackups()
        {
            var limit = DateTime.Now.AddDays(-KeepDays);
            // Only backups of this installation are rotated (on Android 10+ these are the MediaStore entries);
            // backups of earlier installations stay untouched until the user restored or deleted them
            var backups = GetBackups().Where(b => b.Uri is not null || Build.VERSION.SdkInt < BuildVersionCodes.Q).ToList();
            if (backups.Count == 0) return;
            // Keep at most KeepDays backups and none older than KeepDays; the newest backup is always kept
            foreach (var backup in backups.Skip(KeepDays).Concat(backups.Take(KeepDays).Where(b => b.Created < limit && b != backups[0])))
            {
                try
                {
                    if (backup.Path is not null) File.Delete(backup.Path);
                    else Android.App.Application.Context.ContentResolver!.Delete(backup.Uri!, null, null);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
        }

        // Android 9: app-specific external storage (no permission required)
        private static string? GetLegacyFolder() =>
            Android.App.Application.Context.GetExternalFilesDir(Android.OS.Environment.DirectoryDocuments)?.AbsolutePath is { } dir
                ? Path.Combine(dir, "Backups")
                : null;
    }
}
