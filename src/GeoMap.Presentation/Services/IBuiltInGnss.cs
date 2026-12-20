namespace GeoMap.Presentation.Services
{
    using System.Threading;
    using System.Threading.Tasks;
    using GeoMap.Core.Gnss;

    /// <summary>
    /// The phone's own GNSS chip as a receiver: NMEA from the system, no RTK, accuracy of metres. The Android
    /// implementation is in Platforms/Android.
    /// </summary>
    public interface IBuiltInGnss
    {
        /// <summary>Whether the phone has a GNSS chip.</summary>
        public bool IsAvailable { get; }

        /// <summary>Whether location is switched on.</summary>
        public bool IsEnabled { get; }

        /// <summary>Asks for the location permission if needed. Returns false if the user refused.</summary>
        /// <returns>True when the app may use the location.</returns>
        public Task<bool> EnsurePermissionAsync();

        /// <summary>Starts the chip and returns its NMEA as a connection; writing to it does nothing.</summary>
        /// <param name="ct">Cancels the start.</param>
        /// <returns>The open connection.</returns>
        public Task<IGnssConnection> OpenAsync(CancellationToken ct);
    }
}
