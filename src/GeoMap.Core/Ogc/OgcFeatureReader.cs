namespace GeoMap.Core.Ogc
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Text.Json;
    using System.Xml.Linq;
    using GeoMap.Core.Resources;

    /// <summary>Reads GetFeature responses: GeoJSON, GML 2 and GML 3 (2.0 wfs:member, 1.x gml:featureMember(s)).</summary>
    public static class OgcFeatureReader
    {
        private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

        /// <summary>Reads features from GeoJSON or GML, whichever the text is.</summary>
        /// <param name="text">The GetFeature response.</param>
        /// <returns>The features, in the service's coordinates.</returns>
        public static IReadOnlyList<OgcFeature> Read(string text)
        {
            var t = text.TrimStart();
            if (t.StartsWith('{'))
            {
                return ReadGeoJson(t);
            }

            if (t.StartsWith('<'))
            {
                return ReadGml(t);
            }

            throw new OgcException(CoreStrings.UnknownFeatureFormat);
        }

        /// <summary>Reads a GeoJSON FeatureCollection, or a single Feature.</summary>
        /// <param name="json">The GeoJSON text.</param>
        /// <returns>The features.</returns>
        public static IReadOnlyList<OgcFeature> ReadGeoJson(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var list = new List<OgcFeature>();
            if (root.TryGetProperty("features", out var features))
            {
                foreach (var f in features.EnumerateArray())
                {
                    list.Add(GeoJsonFeature(f));
                }
            }
            else if (root.TryGetProperty("type", out var type) && type.GetString() == "Feature")
            {
                list.Add(GeoJsonFeature(root));
            }

            return list;
        }

        /// <summary>Reads a GML 2, 3 or 3.2 feature collection (WFS 1.0, 1.1 and 2.0).</summary>
        /// <param name="xml">The GML text.</param>
        /// <returns>The features.</returns>
        public static IReadOnlyList<OgcFeature> ReadGml(string xml)
        {
            var root = XDocument.Parse(xml).Root!;
            OgcCapabilitiesParser.ThrowIfException(root);
            var list = new List<OgcFeature>();
            foreach (var member in root.Elements())
            {
                switch (member.Name.LocalName)
                {
                    case "featureMember" or "member":
                    {
                        foreach (var f in member.Elements())
                        {
                            list.Add(GmlFeature(f));
                        }

                        break;
                    }

                    case "featureMembers":
                    {
                        foreach (var f in member.Elements())
                        {
                            list.Add(GmlFeature(f));
                        }

                        break;
                    }

                    // WFS 2.0 GetFeature with several types wraps members in an additional FeatureCollection.
                    case "additionalObjects" or "boundedBy":
                    {
                        break;
                    }
                }
            }

            return list;
        }

        /// <summary>
        /// Converts the features to (longitude, latitude). WFS axis order depends on the version and on how the server reads
        /// it, so both orders are tried and the one that puts more vertices inside the requested area wins.
        /// </summary>
        /// <param name="features">The features in the service's coordinates.</param>
        /// <param name="epsg">The EPSG code of those coordinates.</param>
        /// <param name="requested">The area that was requested, in lon/lat.</param>
        /// <returns>The features in lon/lat.</returns>
        public static IReadOnlyList<OgcFeature> ToLonLat(
            IReadOnlyList<OgcFeature> features,
            int epsg,
            (double MinLon, double MinLat, double MaxLon, double MaxLat) requested)
        {
            var sample = features.SelectMany(f => f.Geometries).SelectMany(g => g.Parts).SelectMany(p => p).Take(500).ToList();
            var swapAxes = sample.Count > 0 && CountInside(sample, epsg, true, requested) > CountInside(sample, epsg, false, requested);

            return features.Select(f => f with
            {
                Geometries = f.Geometries.Select(g => g with
                {
                    Parts = g.Parts.Select(part => (IReadOnlyList<(double, double)>)part.Select(p => Convert(epsg, p, swapAxes)).ToList()).ToList(),
                }).ToList(),
            }).ToList();
        }

        /// <summary>How many vertices fall inside the requested area when read in one axis order.</summary>
        /// <param name="sample">The vertices to test, as the server sent them.</param>
        /// <param name="epsg">The EPSG code of the server's coordinates.</param>
        /// <param name="swap">Whether to swap the two axes before converting.</param>
        /// <param name="requested">The area that was requested, in lon/lat.</param>
        /// <returns>The number of vertices inside the area.</returns>
        private static int CountInside(
            List<(double A, double B)> sample,
            int epsg,
            bool swap,
            (double MinLon, double MinLat, double MaxLon, double MaxLat) requested)
        {
            return sample.Count(p =>
            {
                var (lon, lat) = Convert(epsg, p, swap);
                return double.IsFinite(lon) && double.IsFinite(lat) &&
                       lon >= requested.MinLon && lon <= requested.MaxLon && lat >= requested.MinLat && lat <= requested.MaxLat;
            });
        }

        /// <summary>One GeoJSON feature: its geometry, id and properties as text.</summary>
        /// <param name="f">The Feature object.</param>
        /// <returns>The feature.</returns>
        private static OgcFeature GeoJsonFeature(JsonElement f)
        {
            var geometries = new List<OgcGeometry>();
            if (f.TryGetProperty("geometry", out var g) && g.ValueKind == JsonValueKind.Object)
            {
                GeoJsonGeometry(g, geometries);
            }

            var attributes = new Dictionary<string, string>();
            if (f.TryGetProperty("properties", out var props) && props.ValueKind == JsonValueKind.Object)
            {
                foreach (var p in props.EnumerateObject())
                {
                    attributes[p.Name] = p.Value.ValueKind switch
                    {
                        JsonValueKind.String => p.Value.GetString() ?? string.Empty,
                        JsonValueKind.Null => string.Empty,
                        _ => p.Value.GetRawText(),
                    };
                }
            }

            string? id = f.TryGetProperty("id", out var idEl) ? idEl.ToString() : null;
            return new OgcFeature(id, geometries, attributes);
        }

        /// <summary>
        /// Adds the simple geometries of a GeoJSON geometry (Multi* and collections split up) to <paramref
        /// name="into"/>.
        /// </summary>
        /// <param name="g">The geometry object.</param>
        /// <param name="into">Gets the simple geometries.</param>
        private static void GeoJsonGeometry(JsonElement g, List<OgcGeometry> into)
        {
            var type = g.GetProperty("type").GetString();
            if (type == "GeometryCollection")
            {
                foreach (var child in g.GetProperty("geometries").EnumerateArray())
                {
                    GeoJsonGeometry(child, into);
                }

                return;
            }

            var c = g.GetProperty("coordinates");
            switch (type)
            {
                case "Point":
                {
                    into.Add(new OgcGeometry(OgcGeometryType.Point, [[Pair(c)]]));
                    break;
                }

                case "MultiPoint":
                {
                    foreach (var p in c.EnumerateArray())
                    {
                        into.Add(new OgcGeometry(OgcGeometryType.Point, [[Pair(p)]]));
                    }

                    break;
                }

                case "LineString":
                {
                    into.Add(new OgcGeometry(OgcGeometryType.LineString, [Ring(c)]));
                    break;
                }

                case "MultiLineString":
                {
                    foreach (var l in c.EnumerateArray())
                    {
                        into.Add(new OgcGeometry(OgcGeometryType.LineString, [Ring(l)]));
                    }

                    break;
                }

                case "Polygon":
                {
                    into.Add(new OgcGeometry(OgcGeometryType.Polygon, c.EnumerateArray().Select(Ring).ToList()));
                    break;
                }

                case "MultiPolygon":
                {
                    foreach (var poly in c.EnumerateArray())
                    {
                        into.Add(new OgcGeometry(OgcGeometryType.Polygon, poly.EnumerateArray().Select(Ring).ToList()));
                    }

                    break;
                }
            }
        }

        /// <summary>A GeoJSON position as (x, y).</summary>
        /// <param name="p">The position array.</param>
        /// <returns>Its first two values.</returns>
        private static (double, double) Pair(JsonElement p)
        {
            return (p[0].GetDouble(), p[1].GetDouble());
        }

        /// <summary>A GeoJSON ring or line as a list of positions.</summary>
        /// <param name="r">The array of positions.</param>
        /// <returns>The positions.</returns>
        private static IReadOnlyList<(double, double)> Ring(JsonElement r)
        {
            return r.EnumerateArray().Select(Pair).ToList();
        }

        /// <summary>Whether an element is in a GML namespace.</summary>
        /// <param name="e">The element.</param>
        /// <returns>True for GML 2, 3 and 3.2.</returns>
        private static bool IsGml(XElement e)
        {
            return e.Name.NamespaceName.Contains("opengis.net/gml", StringComparison.Ordinal);
        }

        /// <summary>One GML feature: its id, its geometries and its simple elements as attributes.</summary>
        /// <param name="f">The feature element.</param>
        /// <returns>The feature.</returns>
        private static OgcFeature GmlFeature(XElement f)
        {
            var id = f.Attributes().FirstOrDefault(a => a.Name.LocalName is "id" or "fid")?.Value;
            var geometries = new List<OgcGeometry>();
            var attributes = new Dictionary<string, string>();
            foreach (var prop in f.Elements())
            {
                if (IsGml(prop) && prop.Name.LocalName is "boundedBy" or "name" or "description" or "identifier")
                {
                    continue;
                }

                var geometry = prop.Elements().FirstOrDefault(IsGml);
                if (geometry is not null)
                {
                    GmlGeometry(geometry, geometries);
                }
                else if (!prop.HasElements)
                {
                    attributes[prop.Name.LocalName] = prop.Value;
                }
            }

            return new OgcFeature(id, geometries, attributes);
        }

        /// <summary>
        /// Adds the simple geometries of a GML geometry (Multi*, curves and surfaces split up) to <paramref
        /// name="into"/>.
        /// </summary>
        /// <param name="g">The geometry element.</param>
        /// <param name="into">Gets the simple geometries.</param>
        private static void GmlGeometry(XElement g, List<OgcGeometry> into)
        {
            switch (g.Name.LocalName)
            {
                case "Point":
                {
                    var c = Coordinates(g);
                    if (c.Count > 0)
                    {
                        into.Add(new OgcGeometry(OgcGeometryType.Point, [[c[0]]]));
                    }

                    break;
                }

                case "LineString" or "LinearRing":
                {
                    into.Add(new OgcGeometry(OgcGeometryType.LineString, [Coordinates(g)]));
                    break;
                }

                case "Curve":
                {
                    var all = new List<(double, double)>();
                    foreach (var seg in g.Descendants().Where(e => IsGml(e) && e.Name.LocalName is "LineStringSegment" or "Arc" or "GeodesicString"))
                    {
                        var c = Coordinates(seg);
                        all.AddRange(all.Count > 0 && c.Count > 0 && c[0] == all[^1] ? c.Skip(1) : c);
                    }

                    into.Add(new OgcGeometry(OgcGeometryType.LineString, [all]));
                    break;
                }

                case "Polygon" or "PolygonPatch":
                {
                    var rings = new List<IReadOnlyList<(double, double)>>();
                    foreach (var b in g.Elements().Where(e => e.Name.LocalName is "exterior" or "outerBoundaryIs"))
                    {
                        rings.AddRange(b.Elements().Where(IsGml).Select(RingOf));
                    }

                    foreach (var b in g.Elements().Where(e => e.Name.LocalName is "interior" or "innerBoundaryIs"))
                    {
                        rings.AddRange(b.Elements().Where(IsGml).Select(RingOf));
                    }

                    if (rings.Count > 0)
                    {
                        into.Add(new OgcGeometry(OgcGeometryType.Polygon, rings));
                    }

                    break;
                }

                case "Surface":
                {
                    foreach (var patch in g.Descendants().Where(e => IsGml(e) && e.Name.LocalName == "PolygonPatch"))
                    {
                        GmlGeometry(patch, into);
                    }

                    break;
                }

                default:
                {
                    // MultiPoint, MultiLineString, MultiCurve, MultiPolygon, MultiSurface, MultiGeometry, CompositeCurve...:
                    // the parts are gml geometries inside *Member / *Members elements.
                    foreach (var member in g.Elements().Where(e => e.Name.LocalName.EndsWith("Member", StringComparison.Ordinal) ||
                                                                   e.Name.LocalName.EndsWith("Members", StringComparison.Ordinal)))
                    {
                        foreach (var part in member.Elements().Where(IsGml))
                        {
                            GmlGeometry(part, into);
                        }
                    }

                    break;
                }
            }
        }

        /// <summary>A ring element (LinearRing, or a Ring of curves) to its coordinates.</summary>
        /// <param name="ring">The ring element.</param>
        /// <returns>The ring's positions.</returns>
        private static IReadOnlyList<(double, double)> RingOf(XElement ring)
        {
            if (ring.Name.LocalName == "LinearRing")
            {
                return Coordinates(ring);
            }

            var all = new List<(double, double)>();
            foreach (var c in ring.Descendants().Where(e => IsGml(e) && e.Name.LocalName is "posList" or "coordinates" or "pos"))
            {
                all.AddRange(Parse(c));
            }

            return all;
        }

        /// <summary>The direct coordinates of a simple geometry: posList, coordinates, a run of pos, or GML 2 coord.</summary>
        /// <param name="g">The geometry element.</param>
        /// <returns>The positions.</returns>
        private static List<(double, double)> Coordinates(XElement g)
        {
            var list = new List<(double, double)>();
            foreach (var c in g.Elements().Where(IsGml))
            {
                switch (c.Name.LocalName)
                {
                    case "posList" or "coordinates" or "pos":
                    {
                        list.AddRange(Parse(c));
                        break;
                    }

                    case "coord":
                    {
                        var x = c.Elements().FirstOrDefault(e => e.Name.LocalName == "X")?.Value;
                        var y = c.Elements().FirstOrDefault(e => e.Name.LocalName == "Y")?.Value;
                        if (x is not null && y is not null)
                        {
                            list.Add((double.Parse(x, Num), double.Parse(y, Num)));
                        }

                        break;
                    }
                }
            }

            return list;
        }

        /// <summary>
        /// The coordinate pairs of a GML coordinates, pos or posList element, in the order they are written.
        /// </summary>
        /// <param name="c">The coordinates element.</param>
        /// <returns>The pairs.</returns>
        private static IEnumerable<(double, double)> Parse(XElement c)
        {
            if (c.Name.LocalName == "coordinates")
            {
                // GML 2: tuples separated by ts (space), values by cs (comma).
                var cs = ((string?)c.Attribute("cs") ?? ",")[0];
                var ts = ((string?)c.Attribute("ts") ?? " ")[0];
                var dec = ((string?)c.Attribute("decimal") ?? ".")[0];
                foreach (var tuple in c.Value.Split([ts, '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries))
                {
                    var v = tuple.Split(cs);
                    if (v.Length >= 2)
                    {
                        yield return (Number(v[0], dec), Number(v[1], dec));
                    }
                }

                yield break;
            }

            var values = c.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(s => double.Parse(s, Num)).ToArray();
            var dim = Dimension(c);
            if (c.Name.LocalName == "pos")
            {
                if (values.Length >= 2)
                {
                    yield return (values[0], values[1]);
                }

                yield break;
            }

            for (var i = 0; i + 1 < values.Length; i += dim)
            {
                yield return (values[i], values[i + 1]);
            }
        }

        /// <summary>
        /// The number of values per position (srsDimension), from the element or its parents; 2 by default.
        /// </summary>
        /// <param name="c">The coordinates element.</param>
        /// <returns>2 or 3.</returns>
        private static int Dimension(XElement c)
        {
            for (var e = c; e is not null; e = e.Parent)
            {
                if ((string?)e.Attribute("srsDimension") is string d && int.TryParse(d, out var n) && n >= 2)
                {
                    return n;
                }
            }

            return 2;
        }

        /// <summary>A number with <paramref name="dec"/> as decimal separator.</summary>
        /// <param name="s">The text.</param>
        /// <param name="dec">The decimal separator.</param>
        /// <returns>The number.</returns>
        private static double Number(string s, char dec)
        {
            return double.Parse(dec == '.' ? s : s.Replace(dec, '.'), Num);
        }

        /// <summary>A pair to longitude/latitude, with the axes swapped first when <paramref name="swap"/>.</summary>
        /// <param name="epsg">The EPSG code of the pair.</param>
        /// <param name="p">The pair as the service sent it.</param>
        /// <param name="swap">Whether to swap the axes.</param>
        /// <returns>The longitude and latitude.</returns>
        private static (double, double) Convert(int epsg, (double A, double B) p, bool swap)
        {
            return swap ? OgcCrs.ToLonLat(epsg, p.B, p.A) : OgcCrs.ToLonLat(epsg, p.A, p.B);
        }
    }
}
