namespace GeoMap.App.Droid
{
    using System;
    using System.IO;
    using System.Threading.Tasks;
    using Android.Locations;
    using Android.OS;
    using GeoMap.Core.Gnss;

    /// <summary>
    /// The NMEA of the phone's GNSS chip as a receiver connection. When the chip sends no GGA or GST, they are built from
    /// the position and accuracy that Android reports, so the app always has a position and an accuracy.
    /// </summary>
    /// <param name="name">The name shown for the receiver.</param>
    /// <param name="manager">The system's location service.</param>
    internal sealed class BuiltInGnssConnection(string name, LocationManager manager) : Java.Lang.Object, IGnssConnection, IOnNmeaMessageListener, ILocationListener
    {
        // Without a GGA or GST from the chip for this long, they are built from the reported position.
        private static readonly TimeSpan FallbackAfter = TimeSpan.FromSeconds(3);

        private readonly NmeaFeedStream input = new();
        private DateTime lastGga = DateTime.MinValue;
        private DateTime lastGst = DateTime.MinValue;

        /// <inheritdoc />
        public string Name { get; } = name;

        /// <inheritdoc />
        public Stream Input => input;

        /// <summary>The chip takes no commands or corrections: what is written goes nowhere.</summary>
        public Stream Output { get; } = Stream.Null;

        /// <summary>Starts the chip at one position a second and listens to its NMEA, on the main thread.</summary>
        public void Start()
        {
            var looper = Looper.MainLooper!;
            manager.AddNmeaListener(this, new Handler(looper));
            manager.RequestLocationUpdates(LocationManager.GpsProvider, 1000, 0, this, looper);
        }

        /// <summary>Passes the chip's sentences on.</summary>
        /// <param name="message">One or more NMEA sentences.</param>
        /// <param name="timestamp">When it came, milliseconds since 1970.</param>
        public void OnNmeaMessage(string? message, long timestamp)
        {
            if (string.IsNullOrWhiteSpace(message))
            {
                return;
            }

            foreach (var part in message.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (part.Length > 6 && part.AsSpan(3, 3) is "GGA")
                {
                    lastGga = DateTime.UtcNow;
                }
                else if (part.Length > 6 && part.AsSpan(3, 3) is "GST")
                {
                    lastGst = DateTime.UtcNow;
                }

                input.AddLine(part);
            }
        }

        /// <summary>Builds GGA and GST from the position when the chip does not send them.</summary>
        /// <param name="location">The position from the chip.</param>
        public void OnLocationChanged(Location location)
        {
            var now = DateTime.UtcNow;
            var time = DateTimeOffset.FromUnixTimeMilliseconds(location.Time);

            if (now - lastGga > FallbackAfter)
            {
                double? altitude = location.HasAltitude ? location.Altitude : null;
                double? separation = 0;
                if (altitude is double ellipsoidal && OperatingSystem.IsAndroidVersionAtLeast(34) && location.HasMslAltitude)
                {
                    altitude = location.MslAltitudeMeters;
                    separation = ellipsoidal - location.MslAltitudeMeters;
                }

                int? satellites = location.Extras?.ContainsKey("satellites") == true ? location.Extras.GetInt("satellites") : null;
                input.AddLine(NmeaWriter.Gga(time, location.Latitude, location.Longitude, altitude, separation, satellites));
            }

            if (now - lastGst > FallbackAfter && location.HasAccuracy)
            {
                double? vertical = location.HasVerticalAccuracy ? location.VerticalAccuracyMeters : null;
                input.AddLine(NmeaWriter.Gst(time, location.Accuracy, vertical));
            }
        }

        /// <summary>Location was switched off: the connection ends.</summary>
        /// <param name="provider">The provider.</param>
        public void OnProviderDisabled(string provider)
        {
            if (provider == LocationManager.GpsProvider)
            {
                input.Complete();
            }
        }

        /// <summary>Nothing to do: the connection already ended when location was switched off.</summary>
        /// <param name="provider">The provider.</param>
        public void OnProviderEnabled(string provider)
        {
        }

        /// <summary>Not used: Android stopped calling it in version 10.</summary>
        /// <param name="provider">The provider.</param>
        /// <param name="status">The provider's status.</param>
        /// <param name="extras">Extra details.</param>
        public void OnStatusChanged(string? provider, Availability status, Bundle? extras)
        {
        }

        /// <summary>Stops the chip and ends the stream.</summary>
        /// <returns>A completed task.</returns>
        public ValueTask DisposeAsync()
        {
            manager.RemoveNmeaListener(this);
            manager.RemoveUpdates(this);
            input.Complete();
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
