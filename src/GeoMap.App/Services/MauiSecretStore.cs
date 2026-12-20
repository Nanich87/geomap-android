namespace GeoMap.App.Services
{
    using System.Threading.Tasks;
    using GeoMap.Presentation.Services;
    using Microsoft.Maui.Storage;

    /// <summary>Secrets in the platform's secure storage (the Android Keystore).</summary>
    public sealed class MauiSecretStore : ISecretStore
    {
        /// <inheritdoc />
        public Task<string?> GetAsync(string key)
        {
            return SecureStorage.Default.GetAsync(key);
        }

        /// <inheritdoc />
        public Task SetAsync(string key, string value)
        {
            return SecureStorage.Default.SetAsync(key, value);
        }

        /// <inheritdoc />
        public bool Remove(string key)
        {
            return SecureStorage.Default.Remove(key);
        }
    }
}
