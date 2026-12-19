namespace GeoMap.Core.Ogc
{
    using System.Collections.Generic;

    /// <summary>One feature from a WFS: its id, geometries and attributes as text.</summary>
    /// <param name="Id">The feature's ID, if the service gives one.</param>
    /// <param name="Geometries">The simple geometries.</param>
    /// <param name="Attributes">The attributes by name, as text.</param>
    public sealed record OgcFeature(string? Id, IReadOnlyList<OgcGeometry> Geometries, IReadOnlyDictionary<string, string> Attributes);
}
