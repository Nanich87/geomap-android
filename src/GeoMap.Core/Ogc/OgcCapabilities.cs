namespace GeoMap.Core.Ogc
{
    using System.Collections.Generic;

    /// <summary>What a service offers: kind, version, title, request URL, layers and formats.</summary>
    /// <param name="Kind">WMS or WFS.</param>
    /// <param name="Version">The version the service answered with, e.g. "1.3.0".</param>
    /// <param name="Title">The service's title.</param>
    /// <param name="OperationUrl">The URL for GetMap or GetFeature, if the service gives one.</param>
    /// <param name="Layers">The named layers or feature types.</param>
    /// <param name="Formats">The image formats (WMS) or output formats (WFS).</param>
    public sealed record OgcCapabilities(
        OgcServiceKind Kind,
        string Version,
        string Title,
        string? OperationUrl,
        IReadOnlyList<OgcLayer> Layers,
        IReadOnlyList<string> Formats);
}
