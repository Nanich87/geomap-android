using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;

namespace GeoMap.Core.Ogc
{
    /// <summary>The OGC service types GeoMap uses.</summary>
    public enum OgcServiceKind
    {
        Wms,
        Wfs,
    }

    /// <summary>Reads WMS 1.1.1/1.3.0 and WFS 1.0.0/1.1.0/2.0.0 GetCapabilities documents, ignoring namespaces.</summary>
    public static class OgcCapabilitiesParser
    {
        /// <summary>
        /// Reads a GetCapabilities document; throws <see cref="OgcException"/> for a service exception or unknown XML.
        /// </summary>
        public static OgcCapabilities Parse(string xml)
        {
            XDocument doc;
            try
            {
                doc = XDocument.Parse(xml);
            }
            catch (System.Xml.XmlException)
            {
                throw new OgcException("Отговорът не е XML. Проверете адреса на услугата.");
            }

            var root = doc.Root!;
            ThrowIfException(root);
            return root.Name.LocalName switch
            {
                "WMS_Capabilities" or "WMT_MS_Capabilities" => ParseWms(root),
                "WFS_Capabilities" => ParseWfs(root),
                _ => throw new OgcException($"Това не е WMS или WFS услуга (получено „{root.Name.LocalName}“)."),
            };
        }

        /// <summary>A ServiceExceptionReport (WMS, WFS 1.0) or ows:ExceptionReport (WFS 1.1/2.0) becomes an exception.</summary>
        internal static void ThrowIfException(XElement root)
        {
            if (root.Name.LocalName is "ServiceExceptionReport" or "ExceptionReport")
            {
                var text = string.Join(" ", root.Descendants()
                    .Where(e => e.Name.LocalName is "ServiceException" or "ExceptionText")
                    .Select(e => e.Value.Trim())
                    .Where(t => t.Length > 0));
                throw new OgcException("Услугата върна грешка: " + (text.Length > 0 ? text : "без описание"));
            }
        }

        /// <summary>Reads a WMS capabilities document: version, title, GetMap URL, formats and layers.</summary>
        private static OgcCapabilities ParseWms(XElement root)
        {
            var version = (string?)root.Attribute("version") ?? "1.3.0";
            var title = Child(root, "Service")?.Let(s => Text(s, "Title")) ?? "WMS";
            var capability = Child(root, "Capability");
            var getMap = capability?.Let(c => Child(c, "Request"))?.Let(r => Child(r, "GetMap"));
            var formats = getMap?.Elements().Where(e => e.Name.LocalName == "Format").Select(e => e.Value.Trim()).ToList() ?? [];
            var url = getMap?.Let(OnlineResource);

            var layers = new List<OgcLayer>();
            if (capability is not null)
            {
                foreach (var layer in capability.Elements().Where(e => e.Name.LocalName == "Layer"))
                {
                    CollectWmsLayers(layer, [], layers);
                }
            }

            return new OgcCapabilities(OgcServiceKind.Wms, version, title, url, layers, formats);
        }

        /// <summary>
        /// Adds a WMS layer and its children to <paramref name="into"/>; only named layers can be requested.
        /// </summary>
        private static void CollectWmsLayers(XElement layer, IReadOnlyList<string> inherited, List<OgcLayer> into)
        {
            // CRS (1.3.0) or SRS (1.1.1, sometimes space-separated), inherited by child layers.
            var crs = inherited.Concat(layer.Elements()
                    .Where(e => e.Name.LocalName is "CRS" or "SRS")
                    .SelectMany(e => e.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var name = Text(layer, "Name");
            if (!string.IsNullOrWhiteSpace(name))
            {
                into.Add(new OgcLayer(name, Text(layer, "Title") ?? name, crs, null));
            }

            foreach (var child in layer.Elements().Where(e => e.Name.LocalName == "Layer"))
            {
                CollectWmsLayers(child, crs, into);
            }
        }

        /// <summary>
        /// Reads a WFS capabilities document: version, title, GetFeature URL, output formats and feature types.
        /// </summary>
        private static OgcCapabilities ParseWfs(XElement root)
        {
            var version = (string?)root.Attribute("version") ?? "1.1.0";
            var title = (Child(root, "ServiceIdentification") ?? Child(root, "Service"))?.Let(s => Text(s, "Title")) ?? "WFS";

            string? url = null;
            var formats = new List<string>();
            // 1.1.0 / 2.0.0: ows:OperationsMetadata
            var getFeature = Child(root, "OperationsMetadata")?.Elements()
                .FirstOrDefault(e => e.Name.LocalName == "Operation" && (string?)e.Attribute("name") == "GetFeature");
            if (getFeature is not null)
            {
                url = getFeature.Descendants().FirstOrDefault(e => e.Name.LocalName == "Get")?.Attributes()
                    .FirstOrDefault(a => a.Name.LocalName == "href")?.Value;
                var p = getFeature.Elements().FirstOrDefault(e => e.Name.LocalName == "Parameter" && (string?)e.Attribute("name") == "outputFormat");
                if (p is not null)
                {
                    formats.AddRange(p.Descendants().Where(e => e.Name.LocalName == "Value").Select(e => e.Value.Trim()));
                }
            }
            // 1.0.0: Capability/Request/GetFeature
            var getFeature10 = Child(root, "Capability")?.Let(c => Child(c, "Request"))?.Let(r => Child(r, "GetFeature"));
            if (getFeature10 is not null)
            {
                url ??= getFeature10.Descendants().FirstOrDefault(e => e.Name.LocalName == "Get")?.Attribute("onlineResource")?.Value;
                var rf = Child(getFeature10, "ResultFormat");
                if (rf is not null)
                {
                    formats.AddRange(rf.Elements().Select(e => e.Name.LocalName));
                }
            }

            var layers = new List<OgcLayer>();
            var list = Child(root, "FeatureTypeList");
            if (list is not null)
            {
                foreach (var ft in list.Elements().Where(e => e.Name.LocalName == "FeatureType"))
                {
                    var name = Text(ft, "Name");
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        continue;
                    }

                    var defaultCrs = Text(ft, "DefaultCRS") ?? Text(ft, "DefaultSRS") ?? Text(ft, "SRS");
                    var crs = new List<string>();
                    if (defaultCrs is not null)
                    {
                        crs.Add(defaultCrs);
                    }

                    crs.AddRange(ft.Elements().Where(e => e.Name.LocalName is "OtherCRS" or "OtherSRS").Select(e => e.Value.Trim()));
                    formats.AddRange(Child(ft, "OutputFormats")?.Elements().Select(e => e.Value.Trim()) ?? []);
                    layers.Add(new OgcLayer(name, Text(ft, "Title") ?? name, crs, defaultCrs));
                }
            }

            return new OgcCapabilities(OgcServiceKind.Wfs, version, title, url, layers, formats.Distinct().ToList());
        }

        /// <summary>The first child element with this local name, whatever its namespace.</summary>
        private static XElement? Child(XElement e, string name)
        {
            return e.Elements().FirstOrDefault(c => c.Name.LocalName == name);
        }

        /// <summary>The trimmed text of a child element; null when missing or empty.</summary>
        private static string? Text(XElement e, string name)
        {
            return Child(e, name)?.Value.Trim() is { Length: > 0 } t ? t : null;
        }

        /// <summary>The HTTP GET URL of an operation (DCPType/HTTP/Get/OnlineResource).</summary>
        private static string? OnlineResource(XElement op)
        {
            return op.Descendants().FirstOrDefault(e => e.Name.LocalName == "Get")?.Descendants()
                .FirstOrDefault(e => e.Name.LocalName == "OnlineResource")?.Attributes()
                .FirstOrDefault(a => a.Name.LocalName == "href")?.Value;
        }

        /// <summary>Applies <paramref name="f"/> to a value, to chain optional lookups.</summary>
        private static TOut? Let<TIn, TOut>(this TIn value, Func<TIn, TOut?> f)
        {
            return f(value);
        }
    }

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
        public static bool IsSupported(int? epsg)
        {
            return epsg is WebMercator or Wgs84 or Etrs89 or Crs84 or Ccs2005;
        }

        /// <summary>Longitude/latitude systems. WGS84 and ETRS89 differ by under 1 m in Bulgaria; both are drawn as is.</summary>
        public static bool IsGeographic(int? epsg)
        {
            return epsg is Wgs84 or Etrs89 or Crs84;
        }

        /// <summary>
        /// The CRS to request a WMS layer in: Web Mercator if offered (the map's own), otherwise a geographic one. A geographic
        /// image of one map tile differs from Mercator by under 0.2 px from zoom 10 on. EPSG:7801 is not used: it is rotated
        /// against the map by the meridian convergence (about 1.5° in Sofia).
        /// </summary>
        public static string? WmsCrsName(OgcLayer layer)
        {
            return WebMercatorName(layer)
            ?? layer.Crs.FirstOrDefault(c => Parse(c) == Crs84)
            ?? layer.Crs.FirstOrDefault(c => Parse(c) == Etrs89)
            ?? layer.Crs.FirstOrDefault(c => Parse(c) == Wgs84);
        }

        /// <summary>The CRS string to send for a WMS layer in Web Mercator, as the service lists it; null if it has none.</summary>
        public static string? WebMercatorName(OgcLayer layer)
        {
            return layer.Crs.FirstOrDefault(c => Parse(c) == WebMercator && c.Contains("3857"))
            ?? layer.Crs.FirstOrDefault(c => Parse(c) == WebMercator);
        }

        /// <summary>Converts a coordinate pair given east-first (x = easting or longitude) to longitude and latitude.</summary>
        public static (double Lon, double Lat) ToLonLat(int epsg, double x, double y)
        {
            return epsg switch
            {
                WebMercator => (x / R * 180 / Math.PI, (2 * Math.Atan(Math.Exp(y / R)) - Math.PI / 2) * 180 / Math.PI),
                Ccs2005 => Swap(Coordinates.Ccs2005.ToGeographic(y, x)),
                _ => (x, y),
            };
        }

        /// <summary>Longitude and latitude to the east-first pair of a CRS.</summary>
        public static (double X, double Y) FromLonLat(int epsg, double lon, double lat)
        {
            switch (epsg)
            {
                case WebMercator:
                    return (lon * Math.PI / 180 * R, Math.Log(Math.Tan(Math.PI / 4 + lat * Math.PI / 360)) * R);
                case Ccs2005:
                    var (n, e) = Coordinates.Ccs2005.FromGeographic(lat, lon);
                    return (e, n);
                default:
                    return (lon, lat);
            }
        }

        /// <summary>The pair with its two values exchanged.</summary>
        private static (double, double) Swap((double A, double B) p)
        {
            return (p.B, p.A);
        }
    }

    /// <summary>A WMS layer or WFS feature type. CRS codes are as the service wrote them.</summary>
    public sealed record OgcLayer(string Name, string Title, IReadOnlyList<string> Crs, string? DefaultCrs);

    /// <summary>What a service offers: kind, version, title, request URL, layers and formats.</summary>
    public sealed record OgcCapabilities(
        OgcServiceKind Kind,
        string Version,
        string Title,
        string? OperationUrl,
        IReadOnlyList<OgcLayer> Layers,
        IReadOnlyList<string> Formats);

    /// <summary>A service error or a response GeoMap cannot read; the message is for the user.</summary>
    public sealed class OgcException(string message) : Exception(message);
}
