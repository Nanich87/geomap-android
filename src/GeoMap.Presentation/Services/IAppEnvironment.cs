namespace GeoMap.Presentation.Services
{
    /// <summary>Where the app keeps its files, what it runs on and whether it is online.</summary>
    public interface IAppEnvironment
    {
        /// <summary>Gets the folder for the app's own data (projects, tiles, logs).</summary>
        public string AppDataDirectory { get; }

        /// <summary>Gets the folder for files that may be deleted, such as exports to share.</summary>
        public string CacheDirectory { get; }

        /// <summary>Gets the app's version, e.g. "1.0 (1)".</summary>
        public string AppVersion { get; }

        /// <summary>Gets the device and its system, e.g. "Samsung SM-A546B, Android 15".</summary>
        public string DeviceDescription { get; }

        /// <summary>Gets a value indicating whether the internet can be reached.</summary>
        public bool IsOnline { get; }
    }
}
