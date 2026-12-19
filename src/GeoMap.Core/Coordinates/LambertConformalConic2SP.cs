namespace GeoMap.Core.Coordinates;

/// <summary>
/// Lambert Conformal Conic with two standard parallels on an ellipsoid
/// (EPSG method 9802; formulas from IOGP Guidance Note 7-2, section 3.2.1.1).
/// </summary>
public sealed class LambertConformalConic2SP
{
    private readonly double _a;
    private readonly double _e;
    private readonly double _n;
    private readonly double _aF;
    private readonly double _rF;
    private readonly double _lonOrigin;
    private readonly double _eastingOrigin;
    private readonly double _northingOrigin;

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
        _a = semiMajorAxis;
        var f = 1.0 / inverseFlattening;
        _e = Math.Sqrt(2 * f - f * f);
        _lonOrigin = ToRadians(longitudeOfOrigin);
        _eastingOrigin = falseEasting;
        _northingOrigin = falseNorthing;

        var phi1 = ToRadians(standardParallel1);
        var phi2 = ToRadians(standardParallel2);
        var phiF = ToRadians(latitudeOfOrigin);

        var m1 = M(phi1);
        var m2 = M(phi2);
        var t1 = T(phi1);
        var t2 = T(phi2);

        _n = (Math.Log(m1) - Math.Log(m2)) / (Math.Log(t1) - Math.Log(t2));
        var F = m1 / (_n * Math.Pow(t1, _n));
        _aF = _a * F;
        _rF = _aF * Math.Pow(T(phiF), _n);
    }

    /// <summary>Geographic (degrees) → projected (metres).</summary>
    public (double Easting, double Northing) Forward(double latitude, double longitude)
    {
        var phi = ToRadians(latitude);
        var lambda = ToRadians(longitude);

        var r = _aF * Math.Pow(T(phi), _n);
        var theta = _n * (lambda - _lonOrigin);

        return (
            _eastingOrigin + r * Math.Sin(theta),
            _northingOrigin + _rF - r * Math.Cos(theta));
    }

    /// <summary>Projected (metres) → geographic (degrees).</summary>
    public (double Latitude, double Longitude) Inverse(double easting, double northing)
    {
        var dE = easting - _eastingOrigin;
        var dN = _rF - (northing - _northingOrigin);

        var sign = Math.Sign(_n);
        var r = sign * Math.Sqrt(dE * dE + dN * dN);
        var t = Math.Pow(r / _aF, 1.0 / _n);
        var theta = Math.Atan2(sign * dE, sign * dN);

        var phi = Math.PI / 2 - 2 * Math.Atan(t);
        for (var i = 0; i < 15; i++)
        {
            var esin = _e * Math.Sin(phi);
            var next = Math.PI / 2 - 2 * Math.Atan(t * Math.Pow((1 - esin) / (1 + esin), _e / 2));
            if (Math.Abs(next - phi) < 1e-14)
            {
                phi = next;
                break;
            }
            phi = next;
        }

        var lambda = theta / _n + _lonOrigin;
        return (ToDegrees(phi), ToDegrees(lambda));
    }

    private double M(double phi)
    {
        var esin = _e * Math.Sin(phi);
        return Math.Cos(phi) / Math.Sqrt(1 - esin * esin);
    }

    private double T(double phi)
    {
        var esin = _e * Math.Sin(phi);
        return Math.Tan(Math.PI / 4 - phi / 2) / Math.Pow((1 - esin) / (1 + esin), _e / 2);
    }

    private static double ToRadians(double degrees) => degrees * Math.PI / 180.0;
    private static double ToDegrees(double radians) => radians * 180.0 / Math.PI;
}
