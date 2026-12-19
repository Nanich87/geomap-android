namespace GeoMap.App.Services
{
    using GeoMap.Presentation.Services;
    using Microsoft.Maui.Storage;

    /// <summary>Settings in the platform's preferences (SharedPreferences on Android).</summary>
    public sealed class MauiSettings : ISettings
    {
        /// <inheritdoc />
        public T Get<T>(string key, T defaultValue)
        {
            return Preferences.Default.Get(key, defaultValue);
        }

        /// <inheritdoc />
        public void Set<T>(string key, T value)
        {
            Preferences.Default.Set(key, value);
        }

        /// <inheritdoc />
        public bool ContainsKey(string key)
        {
            return Preferences.Default.ContainsKey(key);
        }

        /// <inheritdoc />
        public void Remove(string key)
        {
            Preferences.Default.Remove(key);
        }
    }
}
