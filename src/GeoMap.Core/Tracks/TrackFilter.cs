namespace GeoMap.Core.Tracks
{
    using System;

    /// <summary>Decides which positions go into a track, by time or by distance from the last point taken.</summary>
    /// <param name="spacing">How often to take a point.</param>
    public sealed class TrackFilter(TrackSpacing spacing)
    {
        private const double EarthRadius = 6_371_008.8;

        private TrackPoint? last;

        /// <summary>How often a point is taken.</summary>
        public TrackSpacing Spacing { get; } = spacing;

        /// <summary>The distance between two points on a sphere, metres; enough for tracks.</summary>
        /// <param name="a">The first point.</param>
        /// <param name="b">The second point.</param>
        /// <returns>The distance in metres.</returns>
        public static double Distance(TrackPoint a, TrackPoint b)
        {
            var lat1 = double.DegreesToRadians(a.Latitude);
            var lat2 = double.DegreesToRadians(b.Latitude);
            var dLat = lat2 - lat1;
            var dLon = double.DegreesToRadians(b.Longitude - a.Longitude);
            var h = (Math.Sin(dLat / 2) * Math.Sin(dLat / 2)) + (Math.Cos(lat1) * Math.Cos(lat2) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2));
            return 2 * EarthRadius * Math.Asin(Math.Min(1, Math.Sqrt(h)));
        }

        /// <summary>Whether to take the point; a point taken becomes the one the next is compared with.</summary>
        /// <param name="point">The new position.</param>
        /// <returns>True when the point belongs in the track.</returns>
        public bool Accept(TrackPoint point)
        {
            var take = last is null || Spacing switch
            {
                // A little under a second, so a 1 Hz receiver whose epochs jitter keeps every one.
                TrackSpacing.EverySecond => point.Time - last.Time >= TimeSpan.FromSeconds(0.9),
                TrackSpacing.Every5Metres => Distance(last, point) >= 5,
                _ => Distance(last, point) >= 10,
            };
            if (take)
            {
                last = point;
            }

            return take;
        }
    }
}
