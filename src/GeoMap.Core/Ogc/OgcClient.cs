using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace GeoMap.Core.Ogc
{
    /// <summary>Builds OGC request URLs: keeps the service's own query parameters (map=..., key=...) and replaces ours.</summary>
    public static class OgcUrl
    {
        private static readonly string[] Reserved = ["SERVICE", "REQUEST", "VERSION", "ACCEPTVERSIONS"];

        /// <summary>Accepts a pasted address with or without scheme and with or without GetCapabilities parameters.</summary>
        public static string Normalize(string url)
        {
            var u = url.Trim();
            if (!u.Contains("://", StringComparison.Ordinal))
            {
                u = "https://" + u;
            }

            if (!Uri.TryCreate(u, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                throw new OgcException("Невалиден адрес на услугата.");
            }

            return With(u, []);
        }

        /// <summary>
        /// The URL with these query parameters set (replacing ones of the same name, any case) and the others kept.
        /// </summary>
        public static string With(string url, IEnumerable<(string Key, string Value)> parameters)
        {
            var p = parameters.ToList();
            var q = url.IndexOf('?');
            var path = q < 0 ? url : url[..q];
            var keep = q < 0
                ? []
                : url[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries)
                    .Where(kv =>
                    {
                        var key = Uri.UnescapeDataString(kv.Split('=')[0]);
                        return !Reserved.Contains(key, StringComparer.OrdinalIgnoreCase) &&
                               !p.Any(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase));
                    })
                    .ToList();
            var all = keep.Concat(p.Select(x => $"{x.Key}={Uri.EscapeDataString(x.Value)}")).ToList();
            return all.Count == 0 ? path : $"{path}?{string.Join("&", all)}";
        }

        /// <summary>The GetCapabilities URL of a service.</summary>
        public static string Capabilities(string url, OgcServiceKind kind)
        {
            return With(url, [("SERVICE", kind == OgcServiceKind.Wms ? "WMS" : "WFS"), ("REQUEST", "GetCapabilities")]);
        }
    }

    /// <summary>Builds WMS GetMap requests.</summary>
    public static class WmsRequest
    {
        private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

        /// <summary>Preferred image format: PNG (transparent overlays), then JPEG.</summary>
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
        public static string GetMapForMercatorBox(string url, string version, string layer, string crs, string format,
            double minX, double minY, double maxX, double maxY, int width, int height)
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
        public static string GetMap(string url, string version, string layer, string crs, string format,
            double minX, double minY, double maxX, double maxY, int width, int height)
        {
            return OgcUrl.With(url,
            [
                ("SERVICE", "WMS"),
                ("VERSION", version),
                ("REQUEST", "GetMap"),
                ("LAYERS", layer),
                ("STYLES", ""),
                (version.StartsWith("1.3", StringComparison.Ordinal) ? "CRS" : "SRS", crs),
                ("BBOX", string.Join(",", new[] { minX, minY, maxX, maxY }.Select(v => v.ToString("0.##########", Num)))),
                ("WIDTH", width.ToString(Num)),
                ("HEIGHT", height.ToString(Num)),
                ("FORMAT", format),
                ("TRANSPARENT", "TRUE"),
            ]);
        }
    }

    /// <summary>Builds WFS GetFeature requests.</summary>
    public static class WfsRequest
    {
        private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

        /// <summary>A GeoJSON output format if the service offers one; null means GML (the default).</summary>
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
        public static IReadOnlyList<WfsCandidate> Candidates(string url, string version, OgcLayer featureType, string? outputFormat,
            (double MinLon, double MinLat, double MaxLon, double MaxLat) box, int maxFeatures)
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
                throw new OgcException($"Слоят „{featureType.Title}“ не предлага координатна система, която приложението разбира " +
                                       $"(EPSG:4258, 4326, 3857 или 7801). Предлага: {string.Join(", ", featureType.Crs.DefaultIfEmpty("няма"))}.");
            }

            return list;
        }

        /// <summary>
        /// One GetFeature URL for the version's parameter names (TYPENAMES/COUNT in 2.0, TYPENAME/MAXFEATURES before).
        /// </summary>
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
        private static (double, double, double, double) Box(int epsg, (double MinLon, double MinLat, double MaxLon, double MaxLat) b, bool eastFirst)
        {
            var corners = new[] { (b.MinLon, b.MinLat), (b.MinLon, b.MaxLat), (b.MaxLon, b.MinLat), (b.MaxLon, b.MaxLat) }
                .Select(c => OgcCrs.FromLonLat(epsg, c.Item1, c.Item2)).ToList();
            double minE = corners.Min(c => c.X), maxE = corners.Max(c => c.X), minN = corners.Min(c => c.Y), maxN = corners.Max(c => c.Y);
            return eastFirst ? (minE, minN, maxE, maxN) : (minN, minE, maxN, maxE);
        }

        /// <summary>A coordinate with up to 7 decimals and a dot.</summary>
        private static string F(double v)
        {
            return v.ToString("0.#######", Num);
        }
    }

    /// <summary>A GetFeature request to try, and the CRS its coordinates come back in.</summary>
    public sealed record WfsCandidate(string Url, int Epsg);

    /// <summary>Talks to WMS and WFS services over HTTP.</summary>
    public sealed class OgcClient(HttpClient http)
    {
        /// <summary>Reads a service's capabilities; without a scheme it tries https first, then http.</summary>
        public async Task<OgcCapabilities> GetCapabilitiesAsync(string url, OgcServiceKind kind, CancellationToken ct = default)
        {
            var normalized = OgcUrl.Normalize(url);
            string xml;
            try
            {
                xml = await GetStringAsync(OgcUrl.Capabilities(normalized, kind), ct);
            }
            catch (HttpRequestException ex) when (ex.StatusCode is null && !url.Contains("://", StringComparison.Ordinal))
            {
                // No scheme was typed and https did not connect: many services are plain http.
                normalized = "http://" + normalized["https://".Length..];
                xml = await GetCapabilitiesXmlAsync(normalized, kind, ct);
            }
            catch (HttpRequestException ex)
            {
                throw Describe(ex);
            }

            var caps = OgcCapabilitiesParser.Parse(xml);
            if (caps.Kind != kind)
            {
                throw new OgcException(kind == OgcServiceKind.Wms ? "Адресът е на WFS услуга, не на WMS." : "Адресът е на WMS услуга, не на WFS.");
            }

            if (caps.Layers.Count == 0)
            {
                throw new OgcException("Услугата няма слоеве.");
            }

            return caps;
        }

        /// <summary>Features of a WFS feature type inside a lon/lat box, converted to lon/lat.</summary>
        public async Task<IReadOnlyList<OgcFeature>> GetFeaturesAsync(string url, string version, OgcLayer featureType, string? outputFormat,
            (double MinLon, double MinLat, double MaxLon, double MaxLat) box, int maxFeatures, CancellationToken ct = default)
        {
            var errors = new List<string>();
            foreach (var candidate in WfsRequest.Candidates(url, version, featureType, outputFormat, box, maxFeatures))
            {
                try
                {
                    var text = await GetStringAsync(candidate.Url, ct);
                    var features = OgcFeatureReader.Read(text);
                    return OgcFeatureReader.ToLonLat(features, candidate.Epsg, box);
                }
                catch (Exception ex) when (ex is OgcException or HttpRequestException or System.Xml.XmlException or System.Text.Json.JsonException or FormatException)
                {
                    errors.Add(ex.Message);
                }
            }

            throw new OgcException(string.Join(" / ", errors.Distinct()));
        }

        /// <summary>A user message in Bulgarian for an HTTP failure.</summary>
        private static OgcException Describe(HttpRequestException ex)
        {
            return new(ex.StatusCode is { } code
            ? $"Услугата отговори с {(int)code} {code}."
            : "Няма връзка с услугата: " + ex.Message);
        }

        /// <summary>The capabilities XML, with network errors turned into <see cref="OgcException"/>.</summary>
        private async Task<string> GetCapabilitiesXmlAsync(string url, OgcServiceKind kind, CancellationToken ct)
        {
            try
            {
                return await GetStringAsync(OgcUrl.Capabilities(url, kind), ct);
            }
            catch (HttpRequestException ex)
            {
                throw Describe(ex);
            }
        }

        /// <summary>The body of a GET request; throws for any status but 200.</summary>
        private async Task<string> GetStringAsync(string url, CancellationToken ct)
        {
            using var response = await http.GetAsync(url, ct);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                throw new HttpRequestException($"HTTP {(int)response.StatusCode}", null, response.StatusCode);
            }

            return await response.Content.ReadAsStringAsync(ct);
        }
    }
}
