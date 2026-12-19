namespace GeoMap.Core.Survey
{
    /// <summary>A measured vertex in a plane where X is north and Y is east. H is known only for surveyed points.</summary>
    /// <param name="X">The X (north), metres.</param>
    /// <param name="Y">The Y (east), metres.</param>
    /// <param name="H">The height, metres, when known.</param>
    public readonly record struct MeasureVertex(double X, double Y, double? H = null);
}
