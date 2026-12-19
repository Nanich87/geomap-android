namespace GeoMap.Core.Coordinates
{
    using System;

    /// <summary>
    /// Bulgarian Coordinate System 2005: BGS2005 / CCS2005, EPSG:7801.
    /// Datum BGS2005 (an ETRS89 realization, GRS80 ellipsoid); projection Lambert Conformal Conic 2SP.
    ///
    /// Geodetic axis order: X is northing, Y is easting.
    ///
    /// Input latitude and longitude must be in BGS2005/ETRS89. With RTK corrections from a network that
    /// works in ETRS89 that is already the case. A standalone (autonomous) position is in WGS84 (ITRF),
    /// which in Bulgaria differs from ETRS89 by about 0.8 m (2026); that error is within autonomous
    /// accuracy anyway, so no transformation is applied.
    ///
    /// TODO: check against official AGCC control points before production use.
    /// </summary>
    public static class Ccs2005
    {
        public const int Epsg = 7801;

        // Parameters as published for EPSG:7801.
        private static readonly LambertConformalConic2SP Projection = new(
            semiMajorAxis: 6378137.0,
            inverseFlattening: 298.257222101,
            latitudeOfOrigin: 42.667875683333333,
            longitudeOfOrigin: 25.5,
            standardParallel1: 42.0,
            standardParallel2: 43.333333333333333,
            falseEasting: 500000.0,
            falseNorthing: 4725824.3591);

        /// <summary>BGS2005 geographic (degrees) → CCS2005 X (northing) and Y (easting), metres.</summary>
        /// <param name="latitude">The latitude, degrees.</param>
        /// <param name="longitude">The longitude, degrees.</param>
        /// <returns>X (northing) and Y (easting), metres.</returns>
        public static (double X, double Y) FromGeographic(double latitude, double longitude)
        {
            var (e, n) = Projection.Forward(latitude, longitude);
            return (n, e);
        }

        /// <summary>
        /// Grid azimuth of true north at a point, degrees (clockwise from grid north). Add it to a true heading
        /// (GNSS course or HDT) to get a grid heading. Computed from the projection itself, so the sign is right by construction.
        /// </summary>
        /// <param name="latitude">The latitude, degrees.</param>
        /// <param name="longitude">The longitude, degrees.</param>
        /// <returns>The grid azimuth of true north, degrees.</returns>
        public static double TrueNorthGridAzimuth(double latitude, double longitude)
        {
            const double step = 1e-5; // about 1 m
            var (x1, y1) = FromGeographic(latitude, longitude);
            var (x2, y2) = FromGeographic(latitude + step, longitude);
            return Math.Atan2(y2 - y1, x2 - x1) * 180 / Math.PI;
        }

        /// <summary>CCS2005 X (northing), Y (easting) → BGS2005 geographic (degrees).</summary>
        /// <param name="x">X (northing), metres.</param>
        /// <param name="y">Y (easting), metres.</param>
        /// <returns>The latitude and longitude, degrees.</returns>
        public static (double Latitude, double Longitude) ToGeographic(double x, double y)
        {
            return Projection.Inverse(y, x);
        }
    }
}
