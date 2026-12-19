namespace GeoMap.Core.Ogc
{
    using System;
    using System.Globalization;
    using System.Linq;

    /// <summary>Coordinate reference systems this app can use with OGC services.</summary>
    public static class OgcCrs
    {
        public const int WebMercator = 3857;
        public const int Wgs84 = 4326;
        public const int Crs84 = -84; // OGC:CRS84, lon/lat order

        /// <summary>ETRS89 geographic. BGS2005 is a realization of it, so for this app it is the same as the receiver's datum.</summary>
        public const int Etrs89 = 4258;

        public const int Ccs2005 = Coordinates.Ccs2005.Epsg;

        private const double R = 6378137.0;

        private static readonly int[] WebMercatorAliases = [3857, 900913, 3785, 102100, 102113];

        /// <summary>EPSG code from "EPSG:7801", "urn:ogc:def:crs:EPSG::7801", "http://www.opengis.net/def/crs/EPSG/0/7801",
        /// "http://www.opengis.net/gml/srs/epsg.xml#7801"; <see cref="Crs84"/> for CRS84; null otherwise.</summary>
        /// <param name="crs">The CRS as the service wrote it.</param>
        /// <returns>The EPSG code, or null.</returns>
        public static int? Parse(string? crs)
        {
            if (string.IsNullOrWhiteSpace(crs))
            {
                return null;
            }

            var c = crs.Trim();
            if (c.EndsWith("CRS84", StringComparison.OrdinalIgnoreCase) || c.Equals("CRS:84", StringComparison.OrdinalIgnoreCase))
            {
                return Crs84;
            }

            var i = c.LastIndexOfAny([':', '/', '#']);
            if (i < 0 || !int.TryParse(c[(i + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var code))
            {
                return null;
            }

            if (!c.Contains("EPSG", StringComparison.OrdinalIgnoreCase) && !c.Contains("ESRI", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return WebMercatorAliases.Contains(code) ? WebMercator : code;
        }

        /// <summary>Whether GeoMap can convert coordinates of this EPSG code.</summary>
        /// <param name="epsg">The EPSG code, if known.</param>
        /// <returns>True for the systems GeoMap knows.</returns>
        public static bool IsSupported(int? epsg)
        {
            return epsg is WebMercator or Wgs84 or Etrs89 or Crs84 or Ccs2005;
        }

        /// <summary>Longitude/latitude systems. WGS84 and ETRS89 differ by under 1 m in Bulgaria; both are drawn as is.</summary>
        /// <param name="epsg">The EPSG code, if known.</param>
        /// <returns>True for CRS84, WGS84 and ETRS89.</returns>
        public static bool IsGeographic(int? epsg)
        {
            return epsg is Wgs84 or Etrs89 or Crs84;
        }

        /// <summary>
        /// The CRS to request a WMS layer in: Web Mercator if offered (the map's own), otherwise a geographic one. A geographic
        /// image of one map tile differs from Mercator by under 0.2 px from zoom 10 on. EPSG:7801 is not used: it is rotated
        /// against the map by the meridian convergence (about 1.5° in Sofia).
        /// </summary>
        /// <param name="layer">The WMS layer.</param>
        /// <returns>The CRS name as the service lists it, or null when none fits.</returns>
        public static string? WmsCrsName(OgcLayer layer)
        {
            return WebMercatorName(layer)
            ?? layer.Crs.FirstOrDefault(c => Parse(c) == Crs84)
            ?? layer.Crs.FirstOrDefault(c => Parse(c) == Etrs89)
            ?? layer.Crs.FirstOrDefault(c => Parse(c) == Wgs84);
        }

        /// <summary>The CRS string to send for a WMS layer in Web Mercator, as the service lists it; null if it has none.</summary>
        /// <param name="layer">The WMS layer.</param>
        /// <returns>The CRS name, or null.</returns>
        public static string? WebMercatorName(OgcLayer layer)
        {
            return layer.Crs.FirstOrDefault(c => Parse(c) == WebMercator && c.Contains("3857"))
            ?? layer.Crs.FirstOrDefault(c => Parse(c) == WebMercator);
        }

        /// <summary>Converts a coordinate pair given east-first (x = easting or longitude) to longitude and latitude.</summary>
        /// <param name="epsg">The EPSG code of the pair.</param>
        /// <param name="x">The easting or longitude.</param>
        /// <param name="y">The northing or latitude.</param>
        /// <returns>The longitude and latitude, degrees.</returns>
        public static (double Lon, double Lat) ToLonLat(int epsg, double x, double y)
        {
            return epsg switch
            {
                WebMercator => (x / R * 180 / Math.PI, ((2 * Math.Atan(Math.Exp(y / R))) - (Math.PI / 2)) * 180 / Math.PI),
                Ccs2005 => Swap(Coordinates.Ccs2005.ToGeographic(y, x)),
                _ => (x, y),
            };
        }

        /// <summary>Longitude and latitude to the east-first pair of a CRS.</summary>
        /// <param name="epsg">The EPSG code to convert to.</param>
        /// <param name="lon">The longitude, degrees.</param>
        /// <param name="lat">The latitude, degrees.</param>
        /// <returns>The easting (or longitude) and northing (or latitude).</returns>
        public static (double X, double Y) FromLonLat(int epsg, double lon, double lat)
        {
            switch (epsg)
            {
                case WebMercator:
                {
                    return (lon * Math.PI / 180 * R, Math.Log(Math.Tan((Math.PI / 4) + (lat * Math.PI / 360))) * R);
                }

                case Ccs2005:
                {
                    var (n, e) = Coordinates.Ccs2005.FromGeographic(lat, lon);
                    return (e, n);
                }

                default:
                {
                    return (lon, lat);
                }
            }
        }

        /// <summary>The pair with its two values exchanged.</summary>
        /// <param name="p">The pair.</param>
        /// <returns>The pair as (B, A).</returns>
        private static (double, double) Swap((double A, double B) p)
        {
            return (p.B, p.A);
        }
    }
}
