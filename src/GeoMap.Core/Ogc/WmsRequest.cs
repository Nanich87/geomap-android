namespace GeoMap.Core.Ogc
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;

    /// <summary>Builds WMS GetMap requests.</summary>
    public static class WmsRequest
    {
        private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

        /// <summary>Preferred image format: PNG (transparent overlays), then JPEG.</summary>
        /// <param name="formats">The formats the service lists.</param>
        /// <returns>The format to request.</returns>
        public static string ChooseFormat(IReadOnlyList<string> formats)
        {
            return formats.FirstOrDefault(f => f.Equals("image/png", StringComparison.OrdinalIgnoreCase))
            ?? formats.FirstOrDefault(f => f.StartsWith("image/png", StringComparison.OrdinalIgnoreCase))
            ?? formats.FirstOrDefault(f => f.Contains("jpeg", StringComparison.OrdinalIgnoreCase))
            ?? "image/png";
        }

        /// <summary>
        /// GetMap for a box in Web Mercator (a map tile), in the layer's CRS: the box itself for EPSG:3857, otherwise its
        /// longitude/latitude extent. WMS 1.3.0 uses the authority axis order, so EPSG:4326 and 4258 take lat,lon there;
        /// CRS:84 and every 1.1.x request take lon,lat.
        /// </summary>
        /// <param name="url">The GetMap URL.</param>
        /// <param name="version">The WMS version.</param>
        /// <param name="layer">The layer's name.</param>
        /// <param name="crs">The CRS to request.</param>
        /// <param name="format">The image format.</param>
        /// <param name="minX">The box's west edge, Web Mercator metres.</param>
        /// <param name="minY">The box's south edge, Web Mercator metres.</param>
        /// <param name="maxX">The box's east edge, Web Mercator metres.</param>
        /// <param name="maxY">The box's north edge, Web Mercator metres.</param>
        /// <param name="width">The image width, pixels.</param>
        /// <param name="height">The image height, pixels.</param>
        /// <returns>The URL.</returns>
        public static string GetMapForMercatorBox(
            string url,
            string version,
            string layer,
            string crs,
            string format,
            double minX,
            double minY,
            double maxX,
            double maxY,
            int width,
            int height)
        {
            var epsg = OgcCrs.Parse(crs);
            if (epsg == OgcCrs.WebMercator || epsg is null)
            {
                return GetMap(url, version, layer, crs, format, minX, minY, maxX, maxY, width, height);
            }

            var (minLon, minLat) = OgcCrs.ToLonLat(OgcCrs.WebMercator, minX, minY);
            var (maxLon, maxLat) = OgcCrs.ToLonLat(OgcCrs.WebMercator, maxX, maxY);
            var latFirst = version.StartsWith("1.3", StringComparison.Ordinal) && epsg is OgcCrs.Wgs84 or OgcCrs.Etrs89;
            return latFirst
                ? GetMap(url, version, layer, crs, format, minLat, minLon, maxLat, maxLon, width, height)
                : GetMap(url, version, layer, crs, format, minLon, minLat, maxLon, maxLat, width, height);
        }

        /// <summary>GetMap with the BBOX values in the order given.</summary>
        /// <param name="url">The GetMap URL.</param>
        /// <param name="version">The WMS version.</param>
        /// <param name="layer">The layer's name.</param>
        /// <param name="crs">The CRS to request.</param>
        /// <param name="format">The image format.</param>
        /// <param name="minX">The first BBOX value.</param>
        /// <param name="minY">The second BBOX value.</param>
        /// <param name="maxX">The third BBOX value.</param>
        /// <param name="maxY">The fourth BBOX value.</param>
        /// <param name="width">The image width, pixels.</param>
        /// <param name="height">The image height, pixels.</param>
        /// <returns>The URL.</returns>
        public static string GetMap(
            string url,
            string version,
            string layer,
            string crs,
            string format,
            double minX,
            double minY,
            double maxX,
            double maxY,
            int width,
            int height)
        {
            return OgcUrl.With(
                url,
            [
                ("SERVICE", "WMS"),
                ("VERSION", version),
                ("REQUEST", "GetMap"),
                ("LAYERS", layer),
                ("STYLES", string.Empty),
                (version.StartsWith("1.3", StringComparison.Ordinal) ? "CRS" : "SRS", crs),
                ("BBOX", string.Join(",", new[] { minX, minY, maxX, maxY }.Select(v => v.ToString("0.##########", Num)))),
                ("WIDTH", width.ToString(Num)),
                ("HEIGHT", height.ToString(Num)),
                ("FORMAT", format),
                ("TRANSPARENT", "TRUE"),
            ]);
        }
    }
}
