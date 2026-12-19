namespace GeoMap.Presentation.Services
{
    using System;
    using System.Net.Http;
    using BruTile;
    using BruTile.Predefined;
    using BruTile.Web;

    /// <summary>Tile sources and cache keys shared by the map and the offline download.</summary>
    public static class TileSources
    {
        /// <summary>The cache key of a base map; null for none.</summary>
        /// <param name="basemap">The base map.</param>
        /// <returns>The key, e.g. "osm", or null.</returns>
        public static string? CacheKey(Basemap basemap)
        {
            return basemap switch
            {
                Basemap.Osm => "osm",
                Basemap.Imagery => "maf",
                Basemap.Topo => "topo",
                _ => null,
            };
        }

        /// <summary>The cache key of a WMS layer.</summary>
        /// <param name="o">The WMS layer.</param>
        /// <returns>The key, "wms-" and the layer's ID.</returns>
        public static string CacheKey(MapOverlay o)
        {
            return "wms-" + o.Id;
        }

        /// <summary>A WMS layer as 256 px Web Mercator tiles in its own cache (which also holds downloaded areas).</summary>
        /// <param name="o">The WMS layer.</param>
        /// <param name="cache">The tile caches.</param>
        /// <returns>The tile source.</returns>
        public static HttpTileSource WmsSource(MapOverlay o, TileCacheService cache)
        {
            return new(
                new GlobalSphericalMercator(0, 21, o.Title),
                new WmsTileUrlBuilder(o),
                name: o.Title,
                persistentCache: cache.PersistentCache(CacheKey(o), o.Title, TimeSpan.FromDays(30)),
                configureHttpRequestMessage: AddUserAgent);
        }

        /// <summary>A tile's box in Web Mercator metres.</summary>
        /// <param name="z">The zoom level.</param>
        /// <param name="x">The column.</param>
        /// <param name="y">The row.</param>
        /// <returns>The box.</returns>
        public static Extent TileExtent(int z, int x, int y)
        {
            const double origin = 20037508.342789244;
            var size = 2 * origin / (1 << z);
            return new Extent(-origin + (x * size), origin - ((y + 1) * size), -origin + ((x + 1) * size), origin - (y * size));
        }

        /// <summary>Adds GeoMap's User-Agent to a tile request, as the OSM tile policy asks.</summary>
        /// <param name="m">The request.</param>
        public static void AddUserAgent(HttpRequestMessage m)
        {
            m.Headers.TryAddWithoutValidation("User-Agent", MapLayersService.UserAgent);
        }
    }
}
