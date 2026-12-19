namespace GeoMap.Presentation.Services
{
    using System;
    using System.Collections.Generic;
    using System.Text.Json.Serialization;
    using GeoMap.Core.Ogc;

    /// <summary>A layer from an external WMS or WFS service, as saved in preferences.</summary>
    public sealed record MapOverlay
    {
        /// <summary>A unique id, also the key of the layer's tile cache.</summary>
        public string Id { get; init; } = Guid.NewGuid().ToString("N");

        /// <summary>WMS or WFS.</summary>
        public OgcServiceKind Kind { get; init; }

        /// <summary>The GetMap or GetFeature address from the capabilities (or the address the user gave).</summary>
        public string Url { get; init; } = string.Empty;

        /// <summary>The service version from the capabilities, e.g. "1.3.0".</summary>
        public string Version { get; init; } = string.Empty;

        /// <summary>The service's title, shown under the layer name.</summary>
        public string ServiceTitle { get; init; } = string.Empty;

        /// <summary>The layer or feature type name to request.</summary>
        public string LayerName { get; init; } = string.Empty;

        /// <summary>The layer's title for the user.</summary>
        public string Title { get; init; } = string.Empty;

        /// <summary>WMS: the Web Mercator CRS name the service uses. WFS: unused.</summary>
        public string? Crs { get; init; }

        /// <summary>WMS image format, or WFS output format (null = GML).</summary>
        public string? Format { get; init; }

        /// <summary>WFS: the default CRS of the feature type.</summary>
        public string? DefaultCrs { get; init; }

        /// <summary>The CRS codes the layer offers, as the service wrote them.</summary>
        public IReadOnlyList<string> CrsList { get; init; } = [];

        /// <summary>An imported MBTiles file (in AppData/mbtiles) instead of a service.</summary>
        public string? MbTilesPath { get; init; }

        /// <summary>Whether the layer is shown on the map.</summary>
        public bool Visible { get; init; } = true;

        /// <summary>The layer's opacity, 0.1–1.</summary>
        public double Opacity { get; init; } = 1.0;

        /// <summary>Whether the layer is an imported MBTiles file.</summary>
        [JsonIgnore] public bool IsMbTiles => MbTilesPath is not null;

        /// <summary>Whether the layer is a WMS service.</summary>
        [JsonIgnore] public bool IsWms => !IsMbTiles && Kind == OgcServiceKind.Wms;

        /// <summary>Whether the layer is a WFS service.</summary>
        [JsonIgnore] public bool IsWfs => !IsMbTiles && Kind == OgcServiceKind.Wfs;

        /// <summary>The layer as the OGC classes describe it, for requests.</summary>
        /// <returns>The layer's name, title and CRS codes.</returns>
        public OgcLayer AsOgcLayer()
        {
            return new(LayerName, Title, CrsList, DefaultCrs);
        }
    }
}
