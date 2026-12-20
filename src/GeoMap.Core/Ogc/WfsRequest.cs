namespace GeoMap.Core.Ogc
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using GeoMap.Core.Resources;

    /// <summary>Builds WFS GetFeature requests.</summary>
    public static class WfsRequest
    {
        private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

        /// <summary>A GeoJSON output format if the service offers one; null means GML (the default).</summary>
        /// <param name="formats">The output formats the service lists.</param>
        /// <returns>The format name, or null.</returns>
        public static string? JsonFormat(IReadOnlyList<string> formats)
        {
            return formats.FirstOrDefault(f => f.Equals("application/json", StringComparison.OrdinalIgnoreCase))
            ?? formats.FirstOrDefault(f => f.Contains("json", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// GetFeature requests in order of preference. First WFS 1.0.0 in the feature type's own CRS (axis order is always
        /// east-first there, and the BBOX is read in that CRS); then the service's version with a CRS the app knows and the
        /// BBOX carrying its CRS.
        /// </summary>
        /// <param name="url">The GetFeature URL.</param>
        /// <param name="version">The service's WFS version.</param>
        /// <param name="featureType">The feature type to read.</param>
        /// <param name="outputFormat">A GeoJSON format if offered; null for GML.</param>
        /// <param name="box">The area in lon/lat.</param>
        /// <param name="maxFeatures">The most features to read.</param>
        /// <returns>The requests to try, best first.</returns>
        public static IReadOnlyList<WfsCandidate> Candidates(
            string url,
            string version,
            OgcLayer featureType,
            string? outputFormat,
            (double MinLon, double MinLat, double MaxLon, double MaxLat) box,
            int maxFeatures)
        {
            var list = new List<WfsCandidate>();
            var defaultEpsg = OgcCrs.Parse(featureType.DefaultCrs);
            if (OgcCrs.IsSupported(defaultEpsg))
            {
                var epsg = defaultEpsg!.Value == OgcCrs.Crs84 ? OgcCrs.Wgs84 : defaultEpsg.Value;
                var (x1, y1, x2, y2) = Box(epsg, box, eastFirst: true);
                list.Add(new WfsCandidate(Build(url, "1.0.0", featureType.Name, $"EPSG:{epsg}", outputFormat, $"{F(x1)},{F(y1)},{F(x2)},{F(y2)}", maxFeatures), epsg));
            }

            if (version != "1.0.0")
            {
                int[] preference = [OgcCrs.Etrs89, OgcCrs.Wgs84, OgcCrs.Crs84, OgcCrs.WebMercator, OgcCrs.Ccs2005];
                var chosen = featureType.Crs
                    .Select(c => (Name: c, Epsg: OgcCrs.Parse(c)))
                    .Where(c => OgcCrs.IsSupported(c.Epsg))
                    .OrderBy(c => Array.IndexOf(preference, c.Epsg!.Value))
                    .FirstOrDefault();
                if (chosen.Name is not null)
                {
                    var epsg = chosen.Epsg!.Value;

                    // "urn:..." and "http://www.opengis.net/def/crs/..." follow the authority's axis order (EPSG:4326 lat/lon,
                    // EPSG:7801 north/east); the short "EPSG:xxxx" form is read east-first by most servers.
                    var authority = chosen.Name.StartsWith("urn:", StringComparison.OrdinalIgnoreCase) || chosen.Name.StartsWith("http", StringComparison.OrdinalIgnoreCase);
                    var eastFirst = epsg is OgcCrs.WebMercator or OgcCrs.Crs84 || !authority;
                    var (x1, y1, x2, y2) = Box(epsg == OgcCrs.Crs84 ? OgcCrs.Wgs84 : epsg, box, eastFirst);
                    list.Add(new WfsCandidate(
                        Build(url, version, featureType.Name, chosen.Name, outputFormat, $"{F(x1)},{F(y1)},{F(x2)},{F(y2)},{chosen.Name}", maxFeatures),
                        epsg == OgcCrs.Crs84 ? OgcCrs.Wgs84 : epsg));
                }
            }

            if (list.Count == 0)
            {
                throw new OgcException(string.Format(CultureInfo.CurrentCulture, CoreStrings.WfsNoKnownCrs, featureType.Title) +
                                       string.Format(CultureInfo.CurrentCulture, CoreStrings.WfsKnownCrsList, string.Join(", ", featureType.Crs.DefaultIfEmpty(CoreStrings.None))));
            }

            return list;
        }

        /// <summary>
        /// One GetFeature URL for the version's parameter names (TYPENAMES/COUNT in 2.0, TYPENAME/MAXFEATURES before).
        /// </summary>
        /// <param name="url">The GetFeature URL.</param>
        /// <param name="version">The WFS version.</param>
        /// <param name="typeName">The feature type's name.</param>
        /// <param name="srsName">The CRS to ask for.</param>
        /// <param name="outputFormat">The output format; null for the default.</param>
        /// <param name="bbox">The BBOX parameter's value.</param>
        /// <param name="max">The most features to read.</param>
        /// <returns>The URL.</returns>
        private static string Build(string url, string version, string typeName, string srsName, string? outputFormat, string bbox, int max)
        {
            var two = version.StartsWith('2');
            var p = new List<(string, string)>
            {
                ("SERVICE", "WFS"),
                ("VERSION", version),
                ("REQUEST", "GetFeature"),
                (two ? "TYPENAMES" : "TYPENAME", typeName),
                ("SRSNAME", srsName),
                ("BBOX", bbox),
                (two ? "COUNT" : "MAXFEATURES", max.ToString(Num)),
            };
            if (outputFormat is not null)
            {
                p.Add(("OUTPUTFORMAT", outputFormat));
            }

            return OgcUrl.With(url, p);
        }

        /// <summary>The lon/lat box in a CRS. For a projected CRS the four corners are projected and enclosed.</summary>
        /// <param name="epsg">The EPSG code of the CRS.</param>
        /// <param name="b">The box in lon/lat.</param>
        /// <param name="eastFirst">Whether to write the easting (or longitude) first.</param>
        /// <returns>The box's minimum and maximum in the CRS's axis order.</returns>
        private static (double, double, double, double) Box(int epsg, (double MinLon, double MinLat, double MaxLon, double MaxLat) b, bool eastFirst)
        {
            var corners = new[] { (b.MinLon, b.MinLat), (b.MinLon, b.MaxLat), (b.MaxLon, b.MinLat), (b.MaxLon, b.MaxLat) }
                .Select(c => OgcCrs.FromLonLat(epsg, c.Item1, c.Item2)).ToList();
            double minE = corners.Min(c => c.X), maxE = corners.Max(c => c.X), minN = corners.Min(c => c.Y), maxN = corners.Max(c => c.Y);
            return eastFirst ? (minE, minN, maxE, maxN) : (minN, minE, maxN, maxE);
        }

        /// <summary>A coordinate with up to 7 decimals and a dot.</summary>
        /// <param name="v">The coordinate.</param>
        /// <returns>The coordinate as text.</returns>
        private static string F(double v)
        {
            return v.ToString("0.#######", Num);
        }
    }
}
