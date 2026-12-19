namespace GeoMap.Core.Ogc
{
    using System.Collections.Generic;

    /// <summary>A WMS layer or WFS feature type. CRS codes are as the service wrote them.</summary>
    /// <param name="Name">The name to request it by.</param>
    /// <param name="Title">The title to show.</param>
    /// <param name="Crs">The CRS codes it is offered in.</param>
    /// <param name="DefaultCrs">The default CRS of a WFS feature type, if given.</param>
    public sealed record OgcLayer(string Name, string Title, IReadOnlyList<string> Crs, string? DefaultCrs);
}
