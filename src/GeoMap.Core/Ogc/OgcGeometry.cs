namespace GeoMap.Core.Ogc
{
    using System.Collections.Generic;

    /// <summary>One simple geometry. A point has one part with one coordinate, a line one part, a polygon its rings
    /// (the first is the exterior). Multi-geometries become several of these. Coordinates are (A, B) as the source wrote them
    /// until <see cref="OgcFeatureReader.ToLonLat"/> converts them to (longitude, latitude).</summary>
    /// <param name="Type">Point, line or polygon.</param>
    /// <param name="Parts">The parts: one for a point or line, the rings for a polygon.</param>
    public sealed record OgcGeometry(OgcGeometryType Type, IReadOnlyList<IReadOnlyList<(double A, double B)>> Parts);
}
