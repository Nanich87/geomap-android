namespace GeoMap.Core.Coordinates
{
    using System;

    /// <summary>
    /// Lambert Conformal Conic with two standard parallels on an ellipsoid
    /// (EPSG method 9802; formulas from IOGP Guidance Note 7-2, section 3.2.1.1).
    /// </summary>
    public sealed class LambertConformalConic2SP
    {
        private readonly double a;
        private readonly double e;
        private readonly double n;
        private readonly double aF;
        private readonly double rF;
        private readonly double lonOrigin;
        private readonly double eastingOrigin;
        private readonly double northingOrigin;

        /// <summary>
        /// Sets up the projection from its ellipsoid and parameters (EPSG method 9802); angles in degrees, distances in
        /// metres.
        /// </summary>
        /// <param name="semiMajorAxis">Ellipsoid semi-major axis a, metres.</param>
        /// <param name="inverseFlattening">Ellipsoid 1/f.</param>
        /// <param name="latitudeOfOrigin">Latitude of false origin, degrees.</param>
        /// <param name="longitudeOfOrigin">Longitude of false origin, degrees.</param>
        /// <param name="standardParallel1">First standard parallel, degrees.</param>
        /// <param name="standardParallel2">Second standard parallel, degrees.</param>
        /// <param name="falseEasting">Easting at the false origin, metres.</param>
        /// <param name="falseNorthing">Northing at the false origin, metres.</param>
        public LambertConformalConic2SP(
            double semiMajorAxis,
            double inverseFlattening,
            double latitudeOfOrigin,
            double longitudeOfOrigin,
            double standardParallel1,
            double standardParallel2,
            double falseEasting,
            double falseNorthing)
        {
            a = semiMajorAxis;
            var f = 1.0 / inverseFlattening;
            e = Math.Sqrt((2 * f) - (f * f));
            lonOrigin = ToRadians(longitudeOfOrigin);
            eastingOrigin = falseEasting;
            northingOrigin = falseNorthing;

            var phi1 = ToRadians(standardParallel1);
            var phi2 = ToRadians(standardParallel2);
            var phiF = ToRadians(latitudeOfOrigin);

            var m1 = M(phi1);
            var m2 = M(phi2);
            var t1 = T(phi1);
            var t2 = T(phi2);

            n = (Math.Log(m1) - Math.Log(m2)) / (Math.Log(t1) - Math.Log(t2));
            var F = m1 / (n * Math.Pow(t1, n));
            aF = a * F;
            rF = aF * Math.Pow(T(phiF), n);
        }

        /// <summary>Geographic (degrees) → projected (metres).</summary>
        /// <param name="latitude">The latitude, degrees.</param>
        /// <param name="longitude">The longitude, degrees.</param>
        /// <returns>The easting and northing, metres.</returns>
        public (double Easting, double Northing) Forward(double latitude, double longitude)
        {
            var phi = ToRadians(latitude);
            var lambda = ToRadians(longitude);

            var r = aF * Math.Pow(T(phi), n);
            var theta = n * (lambda - lonOrigin);

            return (
                eastingOrigin + (r * Math.Sin(theta)),
                northingOrigin + rF - (r * Math.Cos(theta)));
        }

        /// <summary>Projected (metres) → geographic (degrees).</summary>
        /// <param name="easting">The easting, metres.</param>
        /// <param name="northing">The northing, metres.</param>
        /// <returns>The latitude and longitude, degrees.</returns>
        public (double Latitude, double Longitude) Inverse(double easting, double northing)
        {
            var dE = easting - eastingOrigin;
            var dN = rF - (northing - northingOrigin);

            var sign = Math.Sign(n);
            var r = sign * Math.Sqrt((dE * dE) + (dN * dN));
            var t = Math.Pow(r / aF, 1.0 / n);
            var theta = Math.Atan2(sign * dE, sign * dN);

            var phi = (Math.PI / 2) - (2 * Math.Atan(t));
            for (var i = 0; i < 15; i++)
            {
                var esin = e * Math.Sin(phi);
                var next = (Math.PI / 2) - (2 * Math.Atan(t * Math.Pow((1 - esin) / (1 + esin), e / 2)));
                if (Math.Abs(next - phi) < 1e-14)
                {
                    phi = next;
                    break;
                }

                phi = next;
            }

            var lambda = (theta / n) + lonOrigin;
            return (ToDegrees(phi), ToDegrees(lambda));
        }

        /// <summary>Degrees to radians.</summary>
        /// <param name="degrees">The angle in degrees.</param>
        /// <returns>The angle in radians.</returns>
        private static double ToRadians(double degrees)
        {
            return degrees * Math.PI / 180.0;
        }

        /// <summary>Radians to degrees.</summary>
        /// <param name="radians">The angle in radians.</param>
        /// <returns>The angle in degrees.</returns>
        private static double ToDegrees(double radians)
        {
            return radians * 180.0 / Math.PI;
        }

        /// <summary>The function m(φ) of the LCC formulas (EPSG Guidance Note 7-2): cos φ / √(1 − e² sin² φ).</summary>
        /// <param name="phi">The latitude, radians.</param>
        /// <returns>m(φ).</returns>
        private double M(double phi)
        {
            var esin = e * Math.Sin(phi);
            return Math.Cos(phi) / Math.Sqrt(1 - (esin * esin));
        }

        /// <summary>
        /// The function t(φ) of the LCC formulas (EPSG Guidance Note 7-2), the isometric latitude term.
        /// </summary>
        /// <param name="phi">The latitude, radians.</param>
        /// <returns>t(φ).</returns>
        private double T(double phi)
        {
            var esin = e * Math.Sin(phi);
            return Math.Tan((Math.PI / 4) - (phi / 2)) / Math.Pow((1 - esin) / (1 + esin), e / 2);
        }
    }
}
