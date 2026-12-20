namespace GeoMap.Core.Tracks
{
    using System;
    using GeoMap.Core.Gnss;

    /// <summary>One position of a track.</summary>
    /// <param name="Time">When the position was measured, UTC.</param>
    /// <param name="Latitude">The latitude, degrees.</param>
    /// <param name="Longitude">The longitude, degrees.</param>
    /// <param name="Elevation">The height above the geoid, metres, when known.</param>
    /// <param name="Quality">The fix, when known.</param>
    /// <param name="Satellites">The satellites used, when known.</param>
    /// <param name="Hdop">The horizontal dilution of precision, when known.</param>
    public sealed record TrackPoint(
        DateTimeOffset Time,
        double Latitude,
        double Longitude,
        double? Elevation = null,
        FixQuality? Quality = null,
        int? Satellites = null,
        double? Hdop = null)
    {
        /// <summary>The point of a receiver's epoch; null when the epoch has no position.</summary>
        /// <param name="s">The epoch.</param>
        /// <returns>The point, or null.</returns>
        public static TrackPoint? From(GnssSnapshot s)
        {
            if (!s.HasPosition)
            {
                return null;
            }

            var time = s.UtcDateTime is DateTime utc ? new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)) : s.ReceivedAt;
            return new TrackPoint(time, s.Latitude!.Value, s.Longitude!.Value, s.AltitudeMsl, s.Quality, s.SatellitesUsed, s.Hdop);
        }
    }
}
