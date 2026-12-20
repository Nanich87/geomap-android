namespace GeoMap.App.Droid
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using Android.Content;
    using Android.Locations;
    using GeoMap.Core.Gnss;
    using GeoMap.Presentation.Resources;
    using GeoMap.Presentation.Services;
    using Microsoft.Maui.ApplicationModel;

    /// <summary>The phone's own GNSS chip as a receiver, through the system's location service.</summary>
    public sealed class AndroidBuiltInGnss : IBuiltInGnss
    {
        /// <inheritdoc />
        public bool IsAvailable => Manager?.AllProviders?.Contains(LocationManager.GpsProvider) == true;

        /// <inheritdoc />
        public bool IsEnabled => Manager?.IsProviderEnabled(LocationManager.GpsProvider) == true;

        private static LocationManager? Manager => Platform.AppContext.GetSystemService(Context.LocationService) as LocationManager;

        /// <inheritdoc />
        public async Task<bool> EnsurePermissionAsync()
        {
            var status = await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>();
            if (status != PermissionStatus.Granted)
            {
                status = await Permissions.RequestAsync<Permissions.LocationWhenInUse>();
            }

            // Optional: the foreground service notification, as for a Bluetooth receiver.
            if (await Permissions.CheckStatusAsync<NotificationPermission>() == PermissionStatus.Denied)
            {
                await Permissions.RequestAsync<NotificationPermission>();
            }

            return status == PermissionStatus.Granted;
        }

        /// <inheritdoc />
        public Task<IGnssConnection> OpenAsync(CancellationToken ct)
        {
            var manager = Manager ?? throw new InvalidOperationException(Strings.NoBuiltInGps);
            if (!manager.IsProviderEnabled(LocationManager.GpsProvider))
            {
                throw new InvalidOperationException(Strings.LocationOff);
            }

            ct.ThrowIfCancellationRequested();
            var connection = new BuiltInGnssConnection(Strings.BuiltInGps, manager);
            connection.Start();
            return Task.FromResult<IGnssConnection>(connection);
        }
    }
}
