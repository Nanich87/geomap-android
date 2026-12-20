namespace GeoMap.App.Services
{
    using GeoMap.Presentation.Services;
    using Microsoft.Maui.ApplicationModel;
    using Microsoft.Maui.Devices;
    using Microsoft.Maui.Networking;
    using Microsoft.Maui.Storage;

    /// <summary>The app's folders, version, device and network from MAUI Essentials.</summary>
    public sealed class MauiAppEnvironment : IAppEnvironment
    {
        /// <inheritdoc />
        public string AppDataDirectory => FileSystem.AppDataDirectory;

        /// <inheritdoc />
        public string CacheDirectory => FileSystem.CacheDirectory;

        /// <inheritdoc />
        public string AppVersion => $"{AppInfo.VersionString} ({AppInfo.BuildString})";

        /// <inheritdoc />
        public string DeviceDescription =>
            $"{DeviceInfo.Manufacturer} {DeviceInfo.Model}, {DeviceInfo.Platform} {DeviceInfo.VersionString}";

        /// <inheritdoc />
        public bool IsOnline => Connectivity.Current.NetworkAccess == NetworkAccess.Internet;
    }
}
