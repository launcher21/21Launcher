namespace Launcher21
{
    /// <summary>
    /// Provides a simplified wrapper around MAUI Preferences with optional storage grouping.
    /// </summary>
    public sealed class SimpleStorage
    {
        private readonly string _storageGroup;

        public SimpleStorage(string storageGroup)
        {
            _storageGroup = storageGroup ?? string.Empty;
        }

        public bool Put(string key, bool value)
        {
            try
            {
                Microsoft.Maui.Storage.Preferences.Set(GetFullKey(key), value);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public bool Put(string key, string value)
        {
            try
            {
                Microsoft.Maui.Storage.Preferences.Set(GetFullKey(key), value);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public bool Put(string key, DateTime value)
        {
            try
            {
                Microsoft.Maui.Storage.Preferences.Set(GetFullKey(key), value);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public bool Put(string key, int value)
        {
            try
            {
                Microsoft.Maui.Storage.Preferences.Set(GetFullKey(key), value);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public bool Put(string key, double value)
        {
            try
            {
                Microsoft.Maui.Storage.Preferences.Set(GetFullKey(key), value);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public bool Put(string key, float value)
        {
            try
            {
                Microsoft.Maui.Storage.Preferences.Set(GetFullKey(key), value);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public bool Get(string key, bool defaultValue)
        {
            try
            {
                return Microsoft.Maui.Storage.Preferences.Get(GetFullKey(key), defaultValue);
            }
            catch (Exception)
            {
                return defaultValue;
            }
        }

        public string Get(string key, string defaultValue)
        {
            try
            {
                return Microsoft.Maui.Storage.Preferences.Get(GetFullKey(key), defaultValue ?? string.Empty);
            }
            catch (Exception)
            {
                return defaultValue ?? string.Empty;
            }
        }

        public DateTime Get(string key, DateTime defaultValue)
        {
            try
            {
                return Microsoft.Maui.Storage.Preferences.Get(GetFullKey(key), defaultValue);
            }
            catch (Exception)
            {
                return defaultValue;
            }
        }

        public int Get(string key, int defaultValue)
        {
            try
            {
                return Microsoft.Maui.Storage.Preferences.Get(GetFullKey(key), defaultValue);
            }
            catch (Exception)
            {
                return defaultValue;
            }
        }

        public double Get(string key, double defaultValue)
        {
            try
            {
                return Microsoft.Maui.Storage.Preferences.Get(GetFullKey(key), defaultValue);
            }
            catch (Exception)
            {
                return defaultValue;
            }
        }

        public float Get(string key, float defaultValue)
        {
            try
            {
                return Microsoft.Maui.Storage.Preferences.Get(GetFullKey(key), defaultValue);
            }
            catch (Exception)
            {
                return defaultValue;
            }
        }

        public void Delete(string key)
        {
            try
            {
                Microsoft.Maui.Storage.Preferences.Remove(GetFullKey(key));
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private string GetFullKey(string key) =>
            string.IsNullOrEmpty(_storageGroup) ? key : $"{_storageGroup}|{key}";
    }
}
