namespace GeoMap.Core.Export
{
    /// <summary>Coordinates a point is written with: CCS2005 or the calibrated local system.</summary>
    /// <param name="X">The X (northing), metres.</param>
    /// <param name="Y">The Y (easting), metres.</param>
    /// <param name="H">The height, metres, when known.</param>
    public sealed record ExportCoordinates(double X, double Y, double? H);
}
