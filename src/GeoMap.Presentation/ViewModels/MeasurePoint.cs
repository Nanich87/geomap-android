namespace GeoMap.Presentation.ViewModels
{
    /// <summary>A vertex of a measurement: a project point, the receiver position or a place tapped on the map.</summary>
    /// <param name="Latitude">The latitude, degrees.</param>
    /// <param name="Longitude">The longitude, degrees.</param>
    /// <param name="GridX">The CCS2005 X.</param>
    /// <param name="GridY">The CCS2005 Y.</param>
    /// <param name="EllipsoidalHeight">The ellipsoidal height, for a project point.</param>
    /// <param name="MslHeight">The height above mean sea level, for a project point.</param>
    /// <param name="Name">The project point's name; null for a map location.</param>
    public sealed record MeasurePoint(
        double Latitude,
        double Longitude,
        double GridX,
        double GridY,
        double? EllipsoidalHeight,
        double? MslHeight,
        string? Name);
}
