using System.Collections.Concurrent;
using Launcher21.Helpers;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Stores credentials per source connection (Hue bridge, Home Assistant instance, ...).
    /// Devices only reference a connection via <see cref="DeviceItem.SourceConnectionId"/>.
    /// </summary>
    public static class DeviceConnectionStore
    {
        private const string StorageName = "DeviceConnections";
        private static readonly ConcurrentDictionary<string, string> _secrets = new(StringComparer.OrdinalIgnoreCase);

        public static string? GetSecret(string? connectionId)
        {
            if (string.IsNullOrEmpty(connectionId)) return null;
            if (_secrets.TryGetValue(connectionId, out var cached)) return cached;

            try
            {
                var storage = new SimpleStorage(StorageName);
                string value = storage.Get($"Secret_{connectionId}", string.Empty);
                if (string.IsNullOrEmpty(value)) return null;
                _secrets[connectionId] = value;
                return value;
            }
            catch (Exception exSwallowed)
            {
                global::Launcher21.AppLog.Swallowed(exSwallowed);
                return null;
            }
        }

        public static void RemoveSecret(string connectionId)
        {
            if (string.IsNullOrEmpty(connectionId)) return;
            _secrets.TryRemove(connectionId, out _);
            Write(connectionId, string.Empty);
        }

        public static void SetSecret(string connectionId, string secret)
        {
            if (string.IsNullOrEmpty(connectionId)) return;
            _secrets[connectionId] = secret;
            Write(connectionId, secret);
        }

        // Rotating tokens (tado°) must survive an immediate process kill: MAUI Preferences only uses apply(),
        // so the value is committed synchronously to the same preferences file first.
        private static void Write(string connectionId, string value)
        {
            string key = $"{StorageName}|Secret_{connectionId}";
            try
            {
                var context = Android.App.Application.Context;
                var prefs = context.GetSharedPreferences($"{context.PackageName}_preferences", Android.Content.FileCreationMode.Private);
                using var editor = prefs?.Edit();
                if (editor is not null && editor.PutString(key, value)?.Commit() == true) return;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            try { new SimpleStorage(StorageName).Put($"Secret_{connectionId}", value); }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
}
