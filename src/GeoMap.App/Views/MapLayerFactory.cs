namespace GeoMap.App.Views
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Net.Http;
    using System.Threading.Tasks;
    using BruTile;
    using BruTile.Predefined;
    using BruTile.Web;
    using GeoMap.App.Services;
    using GeoMap.Core.Ogc;
    using Mapsui;
    using Mapsui.Layers;
    using Mapsui.Nts;
    using Mapsui.Projections;
    using Mapsui.Styles;
    using Mapsui.Tiling.Layers;
    using NetTopologySuite.Geometries;
    using MapsuiColor = Mapsui.Styles.Color;
    using OgcGeometryType = GeoMap.Core.Ogc.OgcGeometryType;

    /// <summary>Creates the Mapsui layers for the base map and for WMS/WFS overlays.</summary>
    public static class MapLayerFactory
    {
        private static readonly MapsuiColor[] Palette =
        [
            new(0, 137, 123),   // teal
            new(173, 20, 87),   // magenta
            new(57, 73, 171),   // indigo
            new(109, 76, 65),   // brown
            new(245, 124, 0),   // orange
        ];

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

        /// <summary>
        /// The base map, keeping every tile it shows in a cache on the device. OSM tiles are refreshed after 7 days as the
        /// OSM tile policy asks; the others after 30. Offline the cached tiles are shown whatever their age.
        /// </summary>
        /// <param name="basemap">The base map.</param>
        /// <param name="cache">The tile caches.</param>
        /// <returns>The layer, or null for no base map.</returns>
        public static ILayer? CreateBasemap(Basemap basemap, TileCacheService cache)
        {
            return basemap switch
            {
                Basemap.Osm => new TileLayer(new HttpTileSource(
                    new GlobalSphericalMercator(0, 19, "OpenStreetMap"),
                    "https://tile.openstreetmap.org/{z}/{x}/{y}.png",
                    name: "OpenStreetMap",
                    persistentCache: cache.PersistentCache("osm", "OpenStreetMap", TimeSpan.FromDays(7)),
                    attribution: new Attribution("© OpenStreetMap contributors", "https://www.openstreetmap.org/copyright"),
                    configureHttpRequestMessage: UserAgent))
                { Name = "Подложка" },

                // The latest orthophoto of the Ministry of Agriculture and Food (Bulgaria only), served by the OSM
                // Foundation for OSM mappers: the OSM tile rules apply (a real User-Agent, caching, no bulk downloads).
                Basemap.Imagery => new TileLayer(new HttpTileSource(
                    new GlobalSphericalMercator(0, 20, "МЗХ ортофото"),
                    "https://bg-imagery.openstreetmap.org/layer/maf-orthophoto-latest/{z}/{x}/{y}.png",
                    name: "Ортофото (МЗХ)",
                    persistentCache: cache.PersistentCache("maf", "МЗХ ортофото", TimeSpan.FromDays(30)),
                    attribution: new Attribution("© Министерство на земеделието и храните", "https://www.mzh.government.bg/"),
                    configureHttpRequestMessage: UserAgent))
                { Name = "Подложка" },
                Basemap.Topo => new TileLayer(new HttpTileSource(
                    new GlobalSphericalMercator(0, 17, "OpenTopoMap"),
                    "https://{s}.tile.opentopomap.org/{z}/{x}/{y}.png",
                    ["a", "b", "c"],
                    name: "OpenTopoMap",
                    persistentCache: cache.PersistentCache("topo", "OpenTopoMap", TimeSpan.FromDays(30)),
                    attribution: new Attribution("© OpenStreetMap, SRTM | © OpenTopoMap (CC-BY-SA)", "https://opentopomap.org"),
                    configureHttpRequestMessage: UserAgent))
                { Name = "Подложка" },
                _ => null,
            };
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
                configureHttpRequestMessage: UserAgent);
        }

        /// <summary>A WMS layer for the map, with its opacity.</summary>
        /// <param name="o">The WMS layer.</param>
        /// <param name="cache">The tile caches.</param>
        /// <returns>The map layer.</returns>
        public static ILayer CreateWms(MapOverlay o, TileCacheService cache)
        {
            return new TileLayer(WmsSource(o, cache))
            {
                Name = o.Title,
                Opacity = o.Opacity,
                Tag = o.Id,
            };
        }

        /// <summary>An imported MBTiles file; beyond its deepest zoom the map enlarges its tiles.</summary>
        /// <param name="o">The MBTiles layer.</param>
        /// <param name="cache">The tile caches, which hold the imported files.</param>
        /// <returns>The map layer.</returns>
        public static ILayer CreateMbTiles(MapOverlay o, TileCacheService cache)
        {
            var m = cache.Imported(o.MbTilesPath!);
            return new TileLayer(new MbTilesTileSource(m))
            {
                Name = o.Title,
                Opacity = o.Opacity,
                Tag = o.Id,
            };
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

        /// <summary>The colour for the WFS layer at <paramref name="index"/>, repeating the palette.</summary>
        /// <param name="index">The WFS layer's position among the WFS layers.</param>
        /// <returns>The colour.</returns>
        public static MapsuiColor ColourFor(int index)
        {
            return Palette[index % Palette.Length];
        }

        /// <summary>WFS features (lon/lat) as Mapsui features in Web Mercator; each keeps its OGC feature under "ogc".</summary>
        /// <param name="features">The features.</param>
        /// <param name="colour">The layer's colour.</param>
        /// <returns>The map features.</returns>
        public static List<IFeature> WfsFeatures(IReadOnlyList<OgcFeature> features, MapsuiColor colour)
        {
            var line = new VectorStyle { Line = new Mapsui.Styles.Pen(colour, 2.5) };
            var polygon = new VectorStyle
            {
                Fill = new Mapsui.Styles.Brush(new MapsuiColor(colour.R, colour.G, colour.B, 40)),
                Outline = new Mapsui.Styles.Pen(colour, 2),
            };
            var point = new SymbolStyle
            {
                SymbolType = SymbolType.Ellipse,
                SymbolScale = 0.35,
                Fill = new Mapsui.Styles.Brush(colour),
                Outline = new Mapsui.Styles.Pen(MapsuiColor.White, 1.5),
            };

            var list = new List<IFeature>();
            foreach (var f in features)
            {
                foreach (var g in f.Geometries)
                {
                    Geometry? geometry = g.Type switch
                    {
                        OgcGeometryType.Point when g.Parts is [[var p, ..], ..] => new NetTopologySuite.Geometries.Point(Mercator(p)),
                        OgcGeometryType.LineString when g.Parts is [{ Count: >= 2 } part, ..] => new LineString(part.Select(Mercator).ToArray()),
                        OgcGeometryType.Polygon when g.Parts is [{ Count: >= 3 }, ..] => Polygon(g.Parts),
                        _ => null,
                    };
                    if (geometry is null)
                    {
                        continue;
                    }

                    var feature = new GeometryFeature(geometry);
                    feature["ogc"] = f;
                    feature.Styles.Add(g.Type switch
                    {
                        OgcGeometryType.Point => point,
                        OgcGeometryType.LineString => line,
                        _ => polygon,
                    });
                    list.Add(feature);
                }
            }

            return list;
        }

        /// <summary>Adds GeoMap's User-Agent to a tile request, as the OSM tile policy asks.</summary>
        /// <param name="m">The request.</param>
        private static void UserAgent(HttpRequestMessage m)
        {
            m.Headers.TryAddWithoutValidation("User-Agent", MapLayersService.UserAgent);
        }

        /// <summary>
        /// A Web Mercator polygon from lon/lat rings: the first is the outline, the others are holes.
        /// </summary>
        /// <param name="rings">The rings as lon/lat.</param>
        /// <returns>The polygon.</returns>
        private static NetTopologySuite.Geometries.Polygon Polygon(IReadOnlyList<IReadOnlyList<(double A, double B)>> rings)
        {
            return new NetTopologySuite.Geometries.Polygon(
                MercatorRing(rings[0]),
                rings.Skip(1).Where(r => r.Count >= 3).Select(MercatorRing).ToArray());
        }

        /// <summary>A closed Web Mercator ring from a lon/lat ring; the first vertex is repeated at the end if needed.</summary>
        /// <param name="ring">The ring's vertices as lon/lat.</param>
        /// <returns>The closed ring in Web Mercator.</returns>
        private static LinearRing MercatorRing(IReadOnlyList<(double A, double B)> ring)
        {
            var c = ring.Select(Mercator).ToList();
            if (!c[0].Equals2D(c[^1]))
            {
                c.Add(c[0]);
            }

            return new LinearRing(c.ToArray());
        }

        /// <summary>A lon/lat position in Web Mercator.</summary>
        /// <param name="p">The position.</param>
        /// <returns>The coordinate in Web Mercator metres.</returns>
        private static Coordinate Mercator((double Lon, double Lat) p)
        {
            var (x, y) = SphericalMercator.FromLonLat(p.Lon, p.Lat);
            return new Coordinate(x, y);
        }

        /// <summary>The tiles of an imported MBTiles file for Mapsui.</summary>
        /// <param name="m">The open file.</param>
        private sealed class MbTilesTileSource(GeoMap.Data.MbTiles m) : ILocalTileSource
        {
            /// <inheritdoc />
            public ITileSchema Schema { get; } = new GlobalSphericalMercator(m.MinZoom ?? 0, m.MaxZoom ?? 19, m.Name);

            /// <inheritdoc />
            public string Name => m.Name;

            /// <inheritdoc />
            public Attribution Attribution { get; } = new(m.Attribution ?? string.Empty, string.Empty);

            /// <summary>The tile from the file; null when missing or when the file was just closed.</summary>
            /// <param name="tileInfo">The tile's position.</param>
            /// <returns>The bytes, or null.</returns>
            public Task<byte[]?> GetTileAsync(TileInfo tileInfo)
            {
                try
                {
                    return Task.FromResult(m.Get(tileInfo.Index.Level, tileInfo.Index.Col, tileInfo.Index.Row));
                }
                catch (Exception)
                {
                    return Task.FromResult<byte[]?>(null); // file closed while the layer was being removed
                }
            }
        }

        /// <summary>The GetMap URL of a 256 px Web Mercator tile.</summary>
        /// <param name="o">The WMS layer.</param>
        private sealed class WmsTileUrlBuilder(MapOverlay o) : IUrlBuilder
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
}
