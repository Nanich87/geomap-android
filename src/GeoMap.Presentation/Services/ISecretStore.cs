namespace GeoMap.Presentation.Services
{
    using System.Threading.Tasks;

    /// <summary>Encrypted storage for secrets such as the NTRIP password.</summary>
    public interface ISecretStore
    {
        /// <summary>Reads a secret.</summary>
        /// <param name="key">The secret's name.</param>
        /// <returns>The secret, or null when it is not stored.</returns>
        public Task<string?> GetAsync(string key);

        /// <summary>Stores a secret.</summary>
        /// <param name="key">The secret's name.</param>
        /// <param name="value">The secret.</param>
        /// <returns>A task that completes when it is stored.</returns>
        public Task SetAsync(string key, string value);

        /// <summary>Removes a secret.</summary>
        /// <param name="key">The secret's name.</param>
        /// <returns>True when it was stored.</returns>
        public bool Remove(string key);
    }
}
