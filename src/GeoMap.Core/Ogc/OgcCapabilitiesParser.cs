namespace GeoMap.Core.Ogc
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Xml.Linq;
    using GeoMap.Core.Resources;

    /// <summary>Reads WMS 1.1.1/1.3.0 and WFS 1.0.0/1.1.0/2.0.0 GetCapabilities documents, ignoring namespaces.</summary>
    public static class OgcCapabilitiesParser
    {
        /// <summary>
        /// Reads a GetCapabilities document; throws <see cref="OgcException"/> for a service exception or unknown XML.
        /// </summary>
        /// <param name="xml">The capabilities document.</param>
        /// <returns>What the service offers.</returns>
        public static OgcCapabilities Parse(string xml)
        {
            XDocument doc;
            try
            {
                doc = XDocument.Parse(xml);
            }
            catch (System.Xml.XmlException)
            {
                throw new OgcException(CoreStrings.NotXml);
            }

            var root = doc.Root!;
            ThrowIfException(root);
            return root.Name.LocalName switch
            {
                "WMS_Capabilities" or "WMT_MS_Capabilities" => ParseWms(root),
                "WFS_Capabilities" => ParseWfs(root),
                _ => throw new OgcException(string.Format(CultureInfo.CurrentCulture, CoreStrings.NotWmsOrWfs, root.Name.LocalName)),
            };
        }

        /// <summary>A ServiceExceptionReport (WMS, WFS 1.0) or ows:ExceptionReport (WFS 1.1/2.0) becomes an exception.</summary>
        /// <param name="root">The document's root element.</param>
        internal static void ThrowIfException(XElement root)
        {
            if (root.Name.LocalName is "ServiceExceptionReport" or "ExceptionReport")
            {
                var text = string.Join(
                    " ",
                    root.Descendants()
                        .Where(e => e.Name.LocalName is "ServiceException" or "ExceptionText")
                        .Select(e => e.Value.Trim())
                        .Where(t => t.Length > 0));
                throw new OgcException(CoreStrings.ServiceErrorPrefix + (text.Length > 0 ? text : CoreStrings.NoDescription));
            }
        }

        /// <summary>Reads a WMS capabilities document: version, title, GetMap URL, formats and layers.</summary>
        /// <param name="root">The document's root element.</param>
        /// <returns>What the service offers.</returns>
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
        /// <param name="layer">The Layer element.</param>
        /// <param name="inherited">The CRS codes of the parent layers, which the children inherit.</param>
        /// <param name="into">Gets the named layers.</param>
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
        /// <param name="root">The document's root element.</param>
        /// <returns>What the service offers.</returns>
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
        /// <param name="e">The parent element.</param>
        /// <param name="name">The local name.</param>
        /// <returns>The child, or null.</returns>
        private static XElement? Child(XElement e, string name)
        {
            return e.Elements().FirstOrDefault(c => c.Name.LocalName == name);
        }

        /// <summary>The trimmed text of a child element; null when missing or empty.</summary>
        /// <param name="e">The parent element.</param>
        /// <param name="name">The child's local name.</param>
        /// <returns>The text, or null.</returns>
        private static string? Text(XElement e, string name)
        {
            return Child(e, name)?.Value.Trim() is { Length: > 0 } t ? t : null;
        }

        /// <summary>The HTTP GET URL of an operation (DCPType/HTTP/Get/OnlineResource).</summary>
        /// <param name="op">The operation element, e.g. GetMap.</param>
        /// <returns>The URL, or null.</returns>
        private static string? OnlineResource(XElement op)
        {
            return op.Descendants().FirstOrDefault(e => e.Name.LocalName == "Get")?.Descendants()
                .FirstOrDefault(e => e.Name.LocalName == "OnlineResource")?.Attributes()
                .FirstOrDefault(a => a.Name.LocalName == "href")?.Value;
        }

        /// <summary>Applies <paramref name="f"/> to a value, to chain optional lookups.</summary>
        /// <typeparam name="TIn">The type of the value.</typeparam>
        /// <typeparam name="TOut">The type of the result.</typeparam>
        /// <param name="value">The value, or null.</param>
        /// <param name="f">The function to apply.</param>
        /// <returns>The result, or null when the value is null.</returns>
        private static TOut? Let<TIn, TOut>(this TIn value, Func<TIn, TOut?> f)
        {
            return f(value);
        }
    }
}
