namespace GeoMap.Presentation.Services
{
    /// <summary>Small values the app keeps between starts, such as the last receiver or the chosen base map.</summary>
    public interface ISettings
    {
        /// <summary>Reads a value.</summary>
        /// <typeparam name="T">The value's type: string, bool, int, long, double or DateTime.</typeparam>
        /// <param name="key">The setting's name.</param>
        /// <param name="defaultValue">The value when the setting is not stored.</param>
        /// <returns>The stored value or <paramref name="defaultValue"/>.</returns>
        public T Get<T>(string key, T defaultValue);

        /// <summary>Stores a value.</summary>
        /// <typeparam name="T">The value's type: string, bool, int, long, double or DateTime.</typeparam>
        /// <param name="key">The setting's name.</param>
        /// <param name="value">The value.</param>
        public void Set<T>(string key, T value);

        /// <summary>Whether a value is stored.</summary>
        /// <param name="key">The setting's name.</param>
        /// <returns>True when it is.</returns>
        public bool ContainsKey(string key);

        /// <summary>Removes a value.</summary>
        /// <param name="key">The setting's name.</param>
        public void Remove(string key);
    }
}
