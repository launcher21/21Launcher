using System.IO.Compression;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Android.Content;
using Launcher21.Models.Apps;
using Launcher21.Models.Devices;
using Launcher21.Models.Devices.Matter;

namespace Launcher21.Helpers
{
    /// <summary>
    /// Transfers all app data (devices, connections incl. credentials, rooms, settings, files, Matter fabric)
    /// to another phone/tablet - either as encrypted file or directly over the local WLAN.
    /// </summary>
    public static class DataTransfer
    {
        public const string FileExtension = ".l21transfer";
        public const int TcpPort = 47820;
        public const int DiscoveryPort = 47821;

        private static readonly byte[] Magic = "L21T1"u8.ToArray();
        private const string DiscoverRequest = "L21-DISCOVER";
        private const string DiscoverResponse = "L21-HERE|";
        private const int Pbkdf2Iterations = 200_000;
        private const int MaxPackageSize = 256 * 1024 * 1024;

        private static readonly string[] ExcludedPrefsPrefixes = ["WebView", "com.google", "androidx", "MultiDex"];
        // MAUI SecureStorage is encrypted with a device-bound Keystore key and cannot be decrypted on another device/installation
        private const string SecureStoragePrefsMarker = "microsoft.maui.essentials";
        private static readonly string[] ExcludedFiles = ["matter_dcl_cache.json"];

        /// <summary>Fixed key for packages without credentials (automatic backups without user-defined code).</summary>
        public const string NoSecretsCode = "Launcher21-NoSecrets";
        // Credentials of services (passwords, API keys, tokens) - only included in packages protected by a user code
        private static readonly string[] SecretKeyPrefixes = ["DeviceConnections|Secret_"];
        private static readonly string[] SecretKeys = ["NavigationTierKeys|UserHereApiKey", "NavigationTierKeys|UserGoogleMapsApiKey"];

        private static bool IsSecretKey(string key) =>
            SecretKeyPrefixes.Any(p => key.StartsWith(p, StringComparison.Ordinal)) || SecretKeys.Contains(key, StringComparer.Ordinal);

        // Backup state (enabled, last backup, code known) belongs to the local installation and is never transferred
        private static bool IsLocalOnlyKey(string key) => key.StartsWith("DataBackup|", StringComparison.Ordinal);

        public sealed record Receiver(string Name, IPAddress Address);

        [Flags]
        public enum TransferScope
        {
            None = 0,
            /// <summary>Devices, rooms, groups, locations, connection credentials and Matter fabric.</summary>
            Devices = 1,
            /// <summary>All other app settings and layout.</summary>
            Settings = 2,
            All = Devices | Settings
        }

        // SharedPreferences files that belong completely to the devices area
        private static readonly string[] DevicePrefsFiles = ["DevicesPrefs"];
        // SimpleStorage groups (key prefix "Group|") that belong to the devices area
        private static readonly string[] DeviceKeyPrefixes =
            ["DeviceConnections|", "DeviceLocations|", "DevicesOverview_", "SettingsDevices", "PhilipsHueBridges|"];
        // Single device-related keys stored in the UserSettings group
        private static readonly string[] DeviceKeys =
            ["UserSettings|ActiveLocationId", "UserSettings|HaDuplicatePreference", "UserSettings|LightEffectSpeed", "UserSettings|DevicesDisableSsidFilter"];
        private static readonly string[] DeviceFiles = ["Devices.json"];

        private static TransferScope GetPreferenceScope(string prefsName, string key) =>
            DevicePrefsFiles.Contains(prefsName, StringComparer.Ordinal)
            || DeviceKeyPrefixes.Any(p => key.StartsWith(p, StringComparison.Ordinal))
            || DeviceKeys.Contains(key, StringComparer.Ordinal)
                ? TransferScope.Devices
                : TransferScope.Settings;

        private static TransferScope GetFileScope(string file) =>
            DeviceFiles.Contains(Path.GetFileName(file), StringComparer.OrdinalIgnoreCase) ? TransferScope.Devices : TransferScope.Settings;

        public static string CreateCode() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

        public static bool IsPackage(byte[] data) => data.Length >= Magic.Length + 44 && data.AsSpan(0, Magic.Length).SequenceEqual(Magic);

        public static bool CanDecrypt(byte[] package, string code)
        {
            try { Decrypt(package, code); return true; }
            catch (CryptographicException) { return false; }
        }

        #region Package

        /// <summary>
        /// Creates an encrypted package. With <paramref name="includeSecrets"/> = false the credentials and the Matter fabric
        /// are not stored under <paramref name="code"/>, but separately encrypted with <paramref name="secretsKey"/> (omitted if null).
        /// </summary>
        public static byte[] CreatePackage(string code, TransferScope scope = TransferScope.All, bool includeSecrets = true, string? secretsKey = null)
        {
            var context = Android.App.Application.Context;
            using var secureStream = new MemoryStream();
            using (var secureZip = includeSecrets || secretsKey is null ? null : new ZipArchive(secureStream, ZipArchiveMode.Create, true))
            {
                using var zipStream = new MemoryStream();
                using (var zip = new ZipArchive(zipStream, ZipArchiveMode.Create, true))
                {
                    var info = new JsonObject
                    {
                        ["version"] = 1,
                        ["device"] = GetDeviceName(),
                        ["created"] = DateTime.UtcNow.ToString("O"),
                        ["scope"] = (int)scope,
                        ["secrets"] = includeSecrets
                    };
                    WriteEntry(zip, "info.json", Encoding.UTF8.GetBytes(info.ToJsonString()));
                    var secretTarget = includeSecrets ? zip : secureZip;

                    foreach (var name in GetPreferenceNames())
                    {
                        var prefs = context.GetSharedPreferences(name, FileCreationMode.Private);
                        if (prefs?.All is not { } all) continue;
                        var selected = all.Where(kv => scope.HasFlag(GetPreferenceScope(name, kv.Key)) && !IsLocalOnlyKey(kv.Key)).ToList();
                        var normal = selected.Where(kv => includeSecrets || !IsSecretKey(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
                        if (normal.Count > 0)
                            WriteEntry(zip, $"prefs/{name}.json", Encoding.UTF8.GetBytes(SerializePreferences(normal).ToJsonString()));
                        if (includeSecrets || secureZip is null) continue;
                        var secret = selected.Where(kv => IsSecretKey(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
                        if (secret.Count > 0)
                            WriteEntry(secureZip, $"prefs/{name}.json", Encoding.UTF8.GetBytes(SerializePreferences(secret).ToJsonString()));
                    }

                    if (context.FilesDir?.AbsolutePath is { } filesDir)
                    {
                        foreach (var file in EnumerateTransferFiles(filesDir).Where(f => scope.HasFlag(GetFileScope(f))))
                        {
                            string relative = Path.GetRelativePath(filesDir, file).Replace('\\', '/');
                            WriteEntry(zip, $"files/{relative}", File.ReadAllBytes(file));
                        }
                    }

                    try
                    {
                        if (secretTarget is not null && scope.HasFlag(TransferScope.Devices) && MatterService.ExportFabric() is { } fabric)
                            WriteEntry(secretTarget, "matter/fabric.bin", fabric);
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                    if (secureZip is not null)
                    {
                        secureZip.Dispose();
                        WriteEntry(zip, "secure.bin", Encrypt(secureStream.ToArray(), secretsKey!));
                    }
                }
                return Encrypt(zipStream.ToArray(), code);
            }
        }

        /// <summary>
        /// Replaces all local data with the package content. Throws <see cref="CryptographicException"/> on a wrong code.
        /// Returns false if the package contains no usable credentials (existing local credentials are kept then).
        /// </summary>
        public static bool ApplyPackage(byte[] package, string code, string? secretsKey = null)
        {
            byte[] zipData = Decrypt(package, code);
            var context = Android.App.Application.Context;

            using var zip = new ZipArchive(new MemoryStream(zipData), ZipArchiveMode.Read);
            var scope = ReadScope(zip);
            bool secrets = ReadHasSecrets(zip);

            // Credentials and Matter fabric of backups without user code, protected by the hidden recovery key
            ZipArchive? secureZip = null;
            if (!secrets && secretsKey is not null && zip.GetEntry("secure.bin") is { } secureEntry)
            {
                try
                {
                    using var source = secureEntry.Open();
                    using var ms = new MemoryStream();
                    source.CopyTo(ms);
                    secureZip = new ZipArchive(new MemoryStream(Decrypt(ms.ToArray(), secretsKey)), ZipArchiveMode.Read);
                    secrets = true;
                }
                catch (CryptographicException exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            using var secureZipDispose = secureZip;

            // Only the areas contained in the package are replaced, everything else stays untouched
            foreach (var name in GetPreferenceNames())
            {
                var prefs = context.GetSharedPreferences(name, FileCreationMode.Private);
                if (prefs?.All is not { } all) continue;
                using var editor = prefs.Edit();
                if (editor is null) continue;
                foreach (var key in all.Keys.Where(k => scope.HasFlag(GetPreferenceScope(name, k)) && !IsLocalOnlyKey(k) && (secrets || !IsSecretKey(k))).ToList())
                    editor.Remove(key);
                editor.Commit();
            }

            if (context.FilesDir?.AbsolutePath is { } filesDir)
            {
                foreach (var file in EnumerateTransferFiles(filesDir).Where(f => scope.HasFlag(GetFileScope(f))))
                {
                    try { File.Delete(file); }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }
            }

            ApplyEntries(context, zip);
            if (secureZip is not null) ApplyEntries(context, secureZip);
            return secrets;
        }

        private static void ApplyEntries(Context context, ZipArchive zip)
        {
            foreach (var entry in zip.Entries)
            {
                if (entry.FullName.StartsWith("prefs/", StringComparison.Ordinal) && entry.FullName.EndsWith(".json", StringComparison.Ordinal))
                {
                    string name = entry.FullName["prefs/".Length..^".json".Length];
                    using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
                    if (JsonNode.Parse(reader.ReadToEnd()) is JsonObject values)
                        RestorePreferences(context, name, values);
                }
                else if (entry.FullName.StartsWith("files/", StringComparison.Ordinal) && context.FilesDir?.AbsolutePath is { } targetDir)
                {
                    string target = Path.GetFullPath(Path.Combine(targetDir, entry.FullName["files/".Length..]));
                    if (!target.StartsWith(Path.GetFullPath(targetDir) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                        continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    using var source = entry.Open();
                    using var destination = File.Create(target);
                    source.CopyTo(destination);
                }
                else if (entry.FullName == "matter/fabric.bin")
                {
                    using var source = entry.Open();
                    using var ms = new MemoryStream();
                    source.CopyTo(ms);
                    MatterService.ImportFabric(ms.ToArray());
                }
            }
        }

        /// <summary>Rebuilds all in-memory data pools from the imported data (followed by the regular soft restart).</summary>
        public static async Task ReloadDataPools()
        {
            try
            {
                await Task.WhenAll(
                    DataPoolWeather.Init(true),
                    DataPoolApps.Init(true),
                    DataPoolCalendarEvents.Init(true),
                    DataPoolPhoto.Init(true),
                    DataPoolNews.Init(true),
                    DataPoolMedia.Init(true),
                    DataPoolDevices.Init(true)).ConfigureAwait(false);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>Restarts the app so that all in-memory caches are rebuilt from the imported data.</summary>
        public static void RestartApp(Context context)
        {
            try
            {
                var launchIntent = context.PackageManager?.GetLaunchIntentForPackage(context.PackageName!);
                // As default home app Android restarts the launcher by itself - a second start would collide with it
                if (launchIntent?.Component is { } component && !IsDefaultHome(context))
                {
                    var restartIntent = Intent.MakeRestartActivityTask(component)!;
                    var pending = Android.App.PendingIntent.GetActivity(context, 4721, restartIntent,
                        Android.App.PendingIntentFlags.CancelCurrent | Android.App.PendingIntentFlags.Immutable);
                    if (context.GetSystemService(Context.AlarmService) is Android.App.AlarmManager alarm && pending is not null)
                        alarm.Set(Android.App.AlarmType.Rtc, Java.Lang.JavaSystem.CurrentTimeMillis() + 500, pending);
                    else
                        context.StartActivity(restartIntent);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            // KillProcess instead of System.exit: exit runs native destructors while background threads
            // are still active, which crashes with "pthread_mutex_lock called on a destroyed mutex"
            Android.OS.Process.KillProcess(Android.OS.Process.MyPid());
        }

        private static bool IsDefaultHome(Context context)
        {
            try
            {
                var homeIntent = new Intent(Intent.ActionMain).AddCategory(Intent.CategoryHome);
                var resolved = context.PackageManager?.ResolveActivity(homeIntent, Android.Content.PM.PackageInfoFlags.MatchDefaultOnly);
                return resolved?.ActivityInfo?.PackageName == context.PackageName;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); return false; }
        }

        private static IEnumerable<string> GetPreferenceNames()
        {
            var dataDir = Android.App.Application.Context.DataDir?.AbsolutePath;
            if (dataDir is null) yield break;
            var prefsDir = Path.Combine(dataDir, "shared_prefs");
            if (!Directory.Exists(prefsDir)) yield break;

            foreach (var file in Directory.GetFiles(prefsDir, "*.xml"))
            {
                string name = Path.GetFileNameWithoutExtension(file);
                if (!ExcludedPrefsPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase))
                    && !name.Contains(SecureStoragePrefsMarker, StringComparison.OrdinalIgnoreCase)
                    // Backup code and recovery key must never be part of the package itself
                    && !name.Equals(DataBackup.RecoveryPrefsName, StringComparison.Ordinal))
                    yield return name;
            }
        }

        private static IEnumerable<string> EnumerateTransferFiles(string filesDir)
        {
            if (!Directory.Exists(filesDir)) yield break;
            foreach (var file in Directory.EnumerateFiles(filesDir, "*", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(filesDir, file);
                // Deployment folders (e.g. .__override__), Matter fabric (keystore-bound, transferred separately) and caches.
                // Hidden folders like .config/.local must be kept: SpecialFolder.ApplicationData maps to files/.config on Android.
                if (relative.Split(Path.DirectorySeparatorChar).Any(s => s.StartsWith(".__", StringComparison.Ordinal))) continue;
                string fileName = Path.GetFileName(file);
                if (fileName.StartsWith(MatterService.FabricFile, StringComparison.Ordinal)) continue;
                if (ExcludedFiles.Contains(fileName, StringComparer.OrdinalIgnoreCase)) continue;
                yield return file;
            }
        }

        private static JsonObject SerializePreferences(IDictionary<string, object?> all)
        {
            var result = new JsonObject();
            foreach (var (key, value) in all)
            {
                JsonObject? item = value switch
                {
                    bool b => new() { ["t"] = "b", ["v"] = b },
                    Java.Lang.Boolean b => new() { ["t"] = "b", ["v"] = b.BooleanValue() },
                    int i => new() { ["t"] = "i", ["v"] = i },
                    Java.Lang.Integer i => new() { ["t"] = "i", ["v"] = i.IntValue() },
                    long l => new() { ["t"] = "l", ["v"] = l },
                    Java.Lang.Long l => new() { ["t"] = "l", ["v"] = l.LongValue() },
                    float f => new() { ["t"] = "f", ["v"] = f },
                    Java.Lang.Float f => new() { ["t"] = "f", ["v"] = f.FloatValue() },
                    string s => new() { ["t"] = "s", ["v"] = s },
                    Java.Lang.String s => new() { ["t"] = "s", ["v"] = s.ToString() },
                    System.Collections.IEnumerable set => new() { ["t"] = "ss", ["v"] = new JsonArray(set.Cast<object>().Select(o => (JsonNode?)o?.ToString()).ToArray()) },
                    _ => null
                };
                if (item is not null) result[key] = item;
            }
            return result;
        }

        private static void RestorePreferences(Context context, string name, JsonObject values)
        {
            using var editor = context.GetSharedPreferences(name, FileCreationMode.Private)?.Edit();
            if (editor is null) return;
            foreach (var (key, node) in values)
            {
                if (IsLocalOnlyKey(key) || node is not JsonObject item || item["v"] is not { } v) continue;
                switch ((string?)item["t"])
                {
                    case "b": editor.PutBoolean(key, v.GetValue<bool>()); break;
                    case "i": editor.PutInt(key, v.GetValue<int>()); break;
                    case "l": editor.PutLong(key, v.GetValue<long>()); break;
                    case "f": editor.PutFloat(key, v.GetValue<float>()); break;
                    case "s": editor.PutString(key, v.GetValue<string>()); break;
                    case "ss": editor.PutStringSet(key, v.AsArray().Select(n => n?.GetValue<string>() ?? string.Empty).ToList()); break;
                }
            }
            editor.Commit();
        }

        /// <summary>Returns the areas contained in a package. Throws <see cref="CryptographicException"/> on a wrong code.</summary>
        public static TransferScope GetPackageScope(byte[] package, string code)
        {
            using var zip = new ZipArchive(new MemoryStream(Decrypt(package, code)), ZipArchiveMode.Read);
            return ReadScope(zip);
        }

        private static TransferScope ReadScope(ZipArchive zip)
        {
            var entry = zip.GetEntry("info.json") ?? throw new InvalidDataException("Invalid transfer package.");
            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            // Packages without scope (older versions) contain everything
            return JsonNode.Parse(reader.ReadToEnd())?["scope"] is { } s && (TransferScope)s.GetValue<int>() is var scope && scope != TransferScope.None
                ? scope
                : TransferScope.All;
        }

        private static bool ReadHasSecrets(ZipArchive zip)
        {
            var entry = zip.GetEntry("info.json") ?? throw new InvalidDataException("Invalid transfer package.");
            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            // Packages without flag (older versions) contain credentials
            return JsonNode.Parse(reader.ReadToEnd())?["secrets"]?.GetValue<bool>() ?? true;
        }

        private static void WriteEntry(ZipArchive zip, string name, byte[] data)
        {
            var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
            using var stream = entry.Open();
            stream.Write(data);
        }

        #endregion

        #region Encryption

        private static byte[] Encrypt(byte[] plain, string code)
        {
            var salt = RandomNumberGenerator.GetBytes(16);
            var nonce = RandomNumberGenerator.GetBytes(12);
            var key = Rfc2898DeriveBytes.Pbkdf2(code.Trim(), salt, Pbkdf2Iterations, HashAlgorithmName.SHA256, 32);

            var result = new byte[Magic.Length + 16 + 12 + 16 + plain.Length];
            Magic.CopyTo(result, 0);
            int o = Magic.Length;
            salt.CopyTo(result, o);
            nonce.CopyTo(result, o + 16);
            using var gcm = new AesGcm(key, 16);
            gcm.Encrypt(nonce, plain, result.AsSpan(o + 44), result.AsSpan(o + 28, 16), Magic);
            return result;
        }

        private static byte[] Decrypt(byte[] data, string code)
        {
            int o = Magic.Length;
            if (data.Length < o + 44 || !data.AsSpan(0, o).SequenceEqual(Magic))
                throw new InvalidDataException("Invalid transfer package.");

            var salt = data.AsSpan(o, 16).ToArray();
            var key = Rfc2898DeriveBytes.Pbkdf2(code.Trim(), salt, Pbkdf2Iterations, HashAlgorithmName.SHA256, 32);
            var plain = new byte[data.Length - o - 44];
            using var gcm = new AesGcm(key, 16);
            gcm.Decrypt(data.AsSpan(o + 16, 12), data.AsSpan(o + 44), data.AsSpan(o + 28, 16), plain, Magic);
            return plain;
        }

        #endregion

        #region WLAN

        public static string GetDeviceName()
        {
            string manufacturer = Android.OS.Build.Manufacturer ?? string.Empty;
            string model = Android.OS.Build.Model ?? string.Empty;
            return model.StartsWith(manufacturer, StringComparison.OrdinalIgnoreCase) ? model : $"{manufacturer} {model}".Trim();
        }

        public static string? GetLocalIpAddress()
        {
            try
            {
                return NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                    .OrderByDescending(n => n.Name.StartsWith("wlan", StringComparison.OrdinalIgnoreCase))
                    .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                    .Select(a => a.Address)
                    .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
                    ?.ToString();
            }
            catch (Exception exSwallowed)
            {
                global::Launcher21.AppLog.Swallowed(exSwallowed);
                return null;
            }
        }

        /// <summary>
        /// Waits for a sender in the local network, answers discovery requests and returns the
        /// decrypted package once a sender with the correct code has transmitted it.
        /// </summary>
        public static async Task<byte[]> ReceiveAsync(string code, CancellationToken token)
        {
            Android.Net.Wifi.WifiManager.MulticastLock? multicastLock = null;
            try
            {
                if (Android.App.Application.Context.GetSystemService(Context.WifiService) is Android.Net.Wifi.WifiManager wifi)
                {
                    multicastLock = wifi.CreateMulticastLock("L21Transfer");
                    multicastLock?.Acquire();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
            var discoveryTask = AnswerDiscoveryAsync(cts.Token);
            var listener = new TcpListener(IPAddress.Any, TcpPort);
            try
            {
                listener.Start();
                while (true)
                {
                    using var client = await listener.AcceptTcpClientAsync(cts.Token).ConfigureAwait(false);
                    using var stream = client.GetStream();
                    byte[]? package = await ReadPackageAsync(stream, cts.Token).ConfigureAwait(false);
                    if (package is null) continue;

                    bool valid;
                    try { Decrypt(package, code); valid = true; }
                    catch (Exception) { valid = false; }

                    await stream.WriteAsync(new[] { (byte)(valid ? 1 : 0) }, cts.Token).ConfigureAwait(false);
                    await stream.FlushAsync(cts.Token).ConfigureAwait(false);
                    if (valid) return package;
                }
            }
            finally
            {
                cts.Cancel();
                listener.Stop();
                try { await discoveryTask.ConfigureAwait(false); } catch (Exception) { }
                try { multicastLock?.Release(); } catch (Exception) { }
            }
        }

        private static async Task AnswerDiscoveryAsync(CancellationToken token)
        {
            using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, DiscoveryPort)) { EnableBroadcast = true };
            byte[] response = Encoding.UTF8.GetBytes(DiscoverResponse + GetDeviceName());
            while (!token.IsCancellationRequested)
            {
                try
                {
                    var request = await udp.ReceiveAsync(token).ConfigureAwait(false);
                    if (Encoding.UTF8.GetString(request.Buffer) == DiscoverRequest)
                        await udp.SendAsync(response, request.RemoteEndPoint, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { break; }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
        }

        private static async Task<byte[]?> ReadPackageAsync(NetworkStream stream, CancellationToken token)
        {
            try
            {
                var header = new byte[4];
                await stream.ReadExactlyAsync(header, token).ConfigureAwait(false);
                int length = IPAddress.NetworkToHostOrder(BitConverter.ToInt32(header));
                if (length <= 0 || length > MaxPackageSize) return null;
                var data = new byte[length];
                await stream.ReadExactlyAsync(data, token).ConfigureAwait(false);
                return data;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception exSwallowed)
            {
                global::Launcher21.AppLog.Swallowed(exSwallowed);
                return null;
            }
        }

        /// <summary>Searches for devices in the local WLAN that are ready to receive.</summary>
        public static async Task<List<Receiver>> DiscoverReceiversAsync(TimeSpan duration)
        {
            var result = new List<Receiver>();
            using var udp = new UdpClient(0) { EnableBroadcast = true };
            byte[] request = Encoding.UTF8.GetBytes(DiscoverRequest);
            using var cts = new CancellationTokenSource(duration);

            for (int i = 0; i < 3; i++)
                await udp.SendAsync(request, new IPEndPoint(IPAddress.Broadcast, DiscoveryPort)).ConfigureAwait(false);

            while (!cts.IsCancellationRequested)
            {
                try
                {
                    var response = await udp.ReceiveAsync(cts.Token).ConfigureAwait(false);
                    string text = Encoding.UTF8.GetString(response.Buffer);
                    if (!text.StartsWith(DiscoverResponse, StringComparison.Ordinal)) continue;
                    var address = response.RemoteEndPoint.Address;
                    if (result.Any(r => r.Address.Equals(address))) continue;
                    result.Add(new Receiver(text[DiscoverResponse.Length..], address));
                }
                catch (OperationCanceledException) { break; }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            return result;
        }

        /// <summary>Sends the package to a receiver. Returns false if the receiver rejected the code.</summary>
        public static async Task<bool> SendAsync(IPAddress address, byte[] package, CancellationToken token)
        {
            using var client = new TcpClient();
            await client.ConnectAsync(address, TcpPort, token).ConfigureAwait(false);
            using var stream = client.GetStream();
            await stream.WriteAsync(BitConverter.GetBytes(IPAddress.HostToNetworkOrder(package.Length)), token).ConfigureAwait(false);
            await stream.WriteAsync(package, token).ConfigureAwait(false);
            await stream.FlushAsync(token).ConfigureAwait(false);

            var answer = new byte[1];
            await stream.ReadExactlyAsync(answer, token).ConfigureAwait(false);
            return answer[0] == 1;
        }

        #endregion
    }
}
