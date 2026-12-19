namespace GeoMap.Presentation.Services
{
    using System;
    using BruTile;
    using BruTile.Web;
    using GeoMap.Core.Ogc;

    /// <summary>The GetMap URL of a 256 px Web Mercator tile.</summary>
    /// <param name="o">The WMS layer.</param>
    internal sealed class WmsTileUrlBuilder(MapOverlay o) : IUrlBuilder
    {
        /// <inheritdoc />
        public Uri GetUrl(TileInfo info)
        {
            var e = info.Extent;
            return new Uri(WmsRequest.GetMapForMercatorBox(
                o.Url,
                o.Version,
                o.LayerName,
                o.Crs ?? "EPSG:3857",
                o.Format ?? "image/png",
                e.MinX,
                e.MinY,
                e.MaxX,
                e.MaxY,
                256,
                256));
        }
    }
}
