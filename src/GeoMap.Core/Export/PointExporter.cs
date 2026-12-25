namespace GeoMap.Core.Export
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Xml;
    using GeoMap.Core.Resources;
    using GeoMap.Core.Survey;

    /// <summary>Writes project points and features to CSV, PXYHC, DXF, GeoJSON and KML.</summary>
    public static class PointExporter
    {
        /// <summary>The line end of DXF files: every group code and value is on its own CR LF line.</summary>
        private const string CrLf = "\r\n";

        private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

        /// <summary>The file extension of a format, with the dot.</summary>
        /// <param name="f">The format.</param>
        /// <returns>The extension, e.g. ".dxf".</returns>
        public static string FileExtension(ExportFormat f)
        {
            return f switch
            {
                ExportFormat.Csv => ".csv",
                ExportFormat.Pxyhc => ".txt",
                ExportFormat.Dxf => ".dxf",
                ExportFormat.GeoJson => ".geojson",
                ExportFormat.Kml => ".kml",
                _ => ".txt",
            };
        }

        /// <summary>The MIME type of a format, for sharing.</summary>
        /// <param name="f">The format.</param>
        /// <returns>The MIME type, e.g. "text/csv".</returns>
        public static string MimeType(ExportFormat f)
        {
            return f switch
            {
                ExportFormat.Csv => "text/csv",
                ExportFormat.Dxf => "application/dxf",
                ExportFormat.GeoJson => "application/geo+json",
                ExportFormat.Kml => "application/vnd.google-earth.kml+xml",
                _ => "text/plain",
            };
        }

        /// <summary>Whether the format carries lines and polygons (CSV and TXT are point lists).</summary>
        /// <param name="f">The format.</param>
        /// <returns>True for DXF, GeoJSON and KML.</returns>
        public static bool SupportsFeatures(ExportFormat f)
        {
            return f is ExportFormat.Dxf or ExportFormat.GeoJson or ExportFormat.Kml;
        }

        /// <summary>Writes the points (and, where the format allows, lines and polygons); returns the file bytes.</summary>
        /// <param name="points">The points to write.</param>
        /// <param name="format">The file format.</param>
        /// <param name="options">The coordinate system and other choices; the defaults when null.</param>
        /// <param name="features">The lines and polygons, for the formats that carry them.</param>
        /// <returns>The file's bytes.</returns>
        public static byte[] Export(
            IReadOnlyList<SurveyPoint> points,
            ExportFormat format,
            ExportOptions? options = null,
            IReadOnlyList<ExportFeature>? features = null)
        {
            options ??= new ExportOptions();
            features ??= [];
            return format switch
            {
                ExportFormat.Csv => WithBom(Csv(points, options)),
                ExportFormat.Pxyhc => Encoding.UTF8.GetBytes(Pxyhc(points, options)),
                ExportFormat.Dxf => Encoding.ASCII.GetBytes(Dxf(points, options, features)),
                ExportFormat.GeoJson => Encoding.UTF8.GetBytes(GeoJson(points, options, features)),
                ExportFormat.Kml => Encoding.UTF8.GetBytes(Kml(points, options, features)),
                _ => throw new ArgumentOutOfRangeException(nameof(format)),
            };
        }

        /// <summary>CSV with every attribute; local or CCS2005 coordinates per <paramref name="o"/>.</summary>
        /// <param name="points">The points to write.</param>
        /// <param name="o">The export options.</param>
        /// <returns>The CSV text.</returns>
        internal static string Csv(IReadOnlyList<SurveyPoint> points, ExportOptions o)
        {
            var local = o.Coordinates is not null;
            var sb = new StringBuilder();
            sb.Append("name,code,description,x,y,h");
            if (local)
            {
                sb.Append(",x_ccs2005,y_ccs2005,h_receiver");
            }

            sb.AppendLine(",lat,lon,ell_h,antenna_height,fix,satellites,hdop,h_acc,v_acc,sd_x,sd_y,sd_h,epochs,time_utc,receiver,corr_age,ref_station,mountpoint,baseline");

            foreach (var p in points)
            {
                var c = Coords(p, o);
                sb.Append(CsvField(p.Name)).Append(',')
                  .Append(CsvField(p.Code)).Append(',')
                  .Append(CsvField(p.Description)).Append(',')
                  .Append(F(c.X, 3)).Append(',').Append(F(c.Y, 3)).Append(',').Append(F(c.H, 3));
                if (local)
                {
                    sb.Append(',').Append(F(p.X, 3)).Append(',').Append(F(p.Y, 3)).Append(',').Append(F(p.H, 3));
                }

                sb.Append(',').Append(F(p.Latitude, 9)).Append(',').Append(F(p.Longitude, 9))
                  .Append(',').Append(F(p.EllipsoidalHeight, 3)).Append(',').Append(F(p.AntennaHeight, 3))
                  .Append(',').Append(p.Quality)
                  .Append(',').Append(p.Satellites?.ToString(Num))
                  .Append(',').Append(F(p.Hdop, 2)).Append(',').Append(F(p.HorizontalAccuracy, 4)).Append(',').Append(F(p.VerticalAccuracy, 4))
                  .Append(',').Append(F(p.StdDevX, 4)).Append(',').Append(F(p.StdDevY, 4)).Append(',').Append(F(p.StdDevH, 4))
                  .Append(',').Append(p.Epochs.ToString(Num))
                  .Append(',').Append(p.StartedAt.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", Num))
                  .Append(',').Append(CsvField(p.Receiver))
                  .Append(',').Append(F(p.Corrections?.Age, 1)).Append(',').Append(CsvField(p.Corrections?.StationId))
                  .Append(',').Append(CsvField(p.Corrections?.Mountpoint)).Append(',').Append(F(p.Corrections?.Baseline, 0))
                  .AppendLine();
            }

            return sb.ToString();
        }

        /// <summary>
        /// PXYHC text: name, X, Y, H and code separated by spaces, as total stations and many programs read it.
        /// </summary>
        /// <param name="points">The points to write.</param>
        /// <param name="o">The export options.</param>
        /// <returns>The text, one point per line.</returns>
        internal static string Pxyhc(IReadOnlyList<SurveyPoint> points, ExportOptions o)
        {
            var sb = new StringBuilder();
            foreach (var p in points)
            {
                var c = Coords(p, o);
                sb.Append(NoSpaces(p.Name)).Append(' ')
                  .Append(F(c.X, 3)).Append(' ').Append(F(c.Y, 3)).Append(' ').Append(c.H is null ? "0.000" : F(c.H, 3));
                if (!string.IsNullOrWhiteSpace(p.Code))
                {
                    sb.Append(' ').Append(NoSpaces(p.Code));
                }

                sb.Append(CrLf);
            }

            return sb.ToString();
        }

        /// <summary>
        /// DXF R12 in ASCII, readable by every CAD program. CAD x is easting (geodetic Y), CAD y is northing (geodetic X).
        /// Non-ASCII text (Cyrillic names and codes) is written as \U+XXXX escapes, which AutoCAD and most readers decode.
        /// Layers: one per code (transliterated), "GEOMAP_POINTS" for points without a code, plus "GEOMAP_LABELS".
        /// </summary>
        /// <param name="points">The points to write.</param>
        /// <param name="o">The export options.</param>
        /// <param name="features">The lines and polygons, if any.</param>
        /// <returns>The DXF text.</returns>
        internal static string Dxf(IReadOnlyList<SurveyPoint> points, ExportOptions o, IReadOnlyList<ExportFeature>? features = null)
        {
            features ??= [];
            var layers = points.Select(p => LayerName(p.Code))
                .Concat(features.Select(f => FeatureLayerName(f.Feature)))
                .Append("GEOMAP_LABELS").Distinct().ToList();
            var sb = new StringBuilder();

            Group(sb, 0, "SECTION");
            Group(sb, 2, "HEADER");
            Group(sb, 9, "$ACADVER");
            Group(sb, 1, "AC1009");
            Group(sb, 9, "$INSUNITS");
            Group(sb, 70, "6"); // metres
            Group(sb, 0, "ENDSEC");

            Group(sb, 0, "SECTION");
            Group(sb, 2, "TABLES");
            Group(sb, 0, "TABLE");
            Group(sb, 2, "LAYER");
            Group(sb, 70, layers.Count.ToString(Num));
            var colour = 1;
            foreach (var layer in layers)
            {
                Group(sb, 0, "LAYER");
                Group(sb, 2, layer);
                Group(sb, 70, "0");
                Group(sb, 62, (layer == "GEOMAP_LABELS" ? 7 : (colour++ % 6) + 1).ToString(Num));
                Group(sb, 6, "CONTINUOUS");
            }

            Group(sb, 0, "ENDTAB");
            Group(sb, 0, "ENDSEC");

            Group(sb, 0, "SECTION");
            Group(sb, 2, "ENTITIES");
            var t = o.DxfTextHeight;
            foreach (var p in points)
            {
                var c = Coords(p, o);
                var e = F(c.Y, 4);
                var n = F(c.X, 4);
                var z = F(c.H ?? 0, 4);
                var layer = LayerName(p.Code);

                Group(sb, 0, "POINT");
                Group(sb, 8, layer);
                Group(sb, 10, e);
                Group(sb, 20, n);
                Group(sb, 30, z);

                Group(sb, 0, "TEXT");
                Group(sb, 8, "GEOMAP_LABELS");
                Group(sb, 10, F(c.Y + (t * 0.6), 4));
                Group(sb, 20, F(c.X + (t * 0.6), 4));
                Group(sb, 30, z);
                Group(sb, 40, F(t, 3));
                Group(sb, 1, DxfText(p.Name));

                if (c.H is double h)
                {
                    Group(sb, 0, "TEXT");
                    Group(sb, 8, "GEOMAP_LABELS");
                    Group(sb, 10, F(c.Y + (t * 0.6), 4));
                    Group(sb, 20, F(c.X - (t * 0.9), 4));
                    Group(sb, 30, z);
                    Group(sb, 40, F(t * 0.7, 3));
                    Group(sb, 1, F(h, 2));
                }
            }

            // Lines and polygons: R12 POLYLINE, 3D when every vertex has a height (flag 8), closed for polygons (flag 1).
            foreach (var f in features)
            {
                var cs = f.Vertices.Select(v => Coords(v, o)).ToList();
                var is3d = cs.All(c => c.H is not null);
                var closed = f.Feature.Kind == FeatureKind.Polygon;
                var layer = FeatureLayerName(f.Feature);
                Group(sb, 0, "POLYLINE");
                Group(sb, 8, layer);
                Group(sb, 66, "1");
                Group(sb, 10, "0.0");
                Group(sb, 20, "0.0");
                Group(sb, 30, "0.0");
                Group(sb, 70, ((closed ? 1 : 0) | (is3d ? 8 : 0)).ToString(Num));
                foreach (var c in cs)
                {
                    Group(sb, 0, "VERTEX");
                    Group(sb, 8, layer);
                    Group(sb, 10, F(c.Y, 4));
                    Group(sb, 20, F(c.X, 4));
                    Group(sb, 30, F(is3d ? c.H : 0, 4));
                    Group(sb, 70, is3d ? "32" : "0");
                }

                Group(sb, 0, "SEQEND");
                Group(sb, 8, layer);

                // Name at the first vertex (lines) or at the centroid of the vertices (polygons).
                var lx = closed ? cs.Average(c => c.X) : cs[0].X;
                var ly = closed ? cs.Average(c => c.Y) : cs[0].Y;
                Group(sb, 0, "TEXT");
                Group(sb, 8, "GEOMAP_LABELS");
                Group(sb, 10, F(ly + (t * 0.6), 4));
                Group(sb, 20, F(lx + (t * 0.6), 4));
                Group(sb, 30, "0.0");
                Group(sb, 40, F(t, 3));
                Group(sb, 1, DxfText(f.Feature.Name));
            }

            Group(sb, 0, "ENDSEC");
            Group(sb, 0, "EOF");
            return sb.ToString();
        }

        /// <summary>Layer for a line or polygon: its code, or GEOMAP_LINES / GEOMAP_POLYGONS.</summary>
        /// <param name="f">The line or polygon.</param>
        /// <returns>The DXF layer name.</returns>
        internal static string FeatureLayerName(SurveyFeature f)
        {
            return string.IsNullOrWhiteSpace(f.Code)
                ? f.Kind == FeatureKind.Polygon ? "GEOMAP_POLYGONS" : "GEOMAP_LINES"
                : LayerName(f.Code);
        }

        /// <summary>
        /// A DXF layer name from a point code: transliterated to Latin capitals, other characters replaced by '_'.
        /// </summary>
        /// <param name="code">The point code, if any.</param>
        /// <returns>The DXF layer name; GEOMAP_POINTS without a code.</returns>
        internal static string LayerName(string? code)
        {
            if (string.IsNullOrWhiteSpace(code))
            {
                return "GEOMAP_POINTS";
            }

            var sb = new StringBuilder();
            foreach (var ch in Transliterate(code.Trim().ToUpperInvariant()))
            {
                sb.Append(char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '$' ? ch : '_');
            }

            var name = sb.ToString().Trim('_');
            return name.Length == 0 ? "GEOMAP_POINTS" : "PT_" + (name.Length > 28 ? name[..28] : name);
        }

        /// <summary>Bulgarian Cyrillic → Latin (official streamlined system), for layer names.</summary>
        /// <param name="s">The text, possibly in Cyrillic.</param>
        /// <returns>The text in Latin letters.</returns>
        internal static string Transliterate(string s)
        {
            var map = new Dictionary<char, string>
            {
                ['А'] = "A",
                ['Б'] = "B",
                ['В'] = "V",
                ['Г'] = "G",
                ['Д'] = "D",
                ['Е'] = "E",
                ['Ж'] = "ZH",
                ['З'] = "Z",
                ['И'] = "I",
                ['Й'] = "Y",
                ['К'] = "K",
                ['Л'] = "L",
                ['М'] = "M",
                ['Н'] = "N",
                ['О'] = "O",
                ['П'] = "P",
                ['Р'] = "R",
                ['С'] = "S",
                ['Т'] = "T",
                ['У'] = "U",
                ['Ф'] = "F",
                ['Х'] = "H",
                ['Ц'] = "TS",
                ['Ч'] = "CH",
                ['Ш'] = "SH",
                ['Щ'] = "SHT",
                ['Ъ'] = "A",
                ['Ь'] = "Y",
                ['Ю'] = "YU",
                ['Я'] = "YA",
            };
            var sb = new StringBuilder();
            foreach (var ch in s)
            {
                sb.Append(map.TryGetValue(char.ToUpperInvariant(ch), out var l) ? l : ch.ToString());
            }

            return sb.ToString();
        }

        /// <summary>
        /// GeoJSON in WGS84 longitude/latitude (RFC 7946), with all attributes and the local coordinates as properties.
        /// </summary>
        /// <param name="points">The points to write.</param>
        /// <param name="o">The export options.</param>
        /// <param name="features">The lines and polygons, if any.</param>
        /// <returns>The GeoJSON text.</returns>
        internal static string GeoJson(IReadOnlyList<SurveyPoint> points, ExportOptions o, IReadOnlyList<ExportFeature>? features = null)
        {
            features ??= [];
            using var ms = new MemoryStream();
            using (var w = new System.Text.Json.Utf8JsonWriter(ms, new System.Text.Json.JsonWriterOptions { Indented = true }))
            {
                w.WriteStartObject();
                w.WriteString("type", "FeatureCollection");
                w.WriteString("name", o.ProjectName);
                w.WriteStartArray("features");
                foreach (var p in points)
                {
                    var c = Coords(p, o);
                    w.WriteStartObject();
                    w.WriteString("type", "Feature");
                    w.WriteStartObject("geometry");
                    w.WriteString("type", "Point");
                    w.WriteStartArray("coordinates");
                    w.WriteNumberValue(Math.Round(p.Longitude, 9));
                    w.WriteNumberValue(Math.Round(p.Latitude, 9));
                    if (p.EllipsoidalHeight is double eh)
                    {
                        w.WriteNumberValue(Math.Round(eh, 3));
                    }

                    w.WriteEndArray();
                    w.WriteEndObject();
                    w.WriteStartObject("properties");
                    w.WriteString("name", p.Name);
                    w.WriteString("code", p.Code);
                    w.WriteString("description", p.Description);
                    w.WriteNumber("x", Math.Round(c.X, 3));
                    w.WriteNumber("y", Math.Round(c.Y, 3));
                    if (c.H is double h)
                    {
                        w.WriteNumber("h", Math.Round(h, 3));
                    }
                    else
                    {
                        w.WriteNull("h");
                    }

                    w.WriteString("crs_xy", o.SystemName);
                    w.WriteString("fix", p.Quality.ToString());
                    if (p.HorizontalAccuracy is double ha)
                    {
                        w.WriteNumber("h_acc", Math.Round(ha, 4));
                    }

                    w.WriteNumber("epochs", p.Epochs);
                    w.WriteString("time_utc", p.StartedAt.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", Num));
                    if (p.Corrections is CorrectionInfo i)
                    {
                        w.WriteString("mountpoint", i.Mountpoint);
                        w.WriteString("ref_station", i.StationId);
                        if (i.Age is double age)
                        {
                            w.WriteNumber("corr_age", Math.Round(age, 1));
                        }

                        if (i.Baseline is double baseline)
                        {
                            w.WriteNumber("baseline", Math.Round(baseline));
                        }
                    }

                    w.WriteEndObject();
                    w.WriteEndObject();
                }

                foreach (var f in features)
                {
                    var polygon = f.Feature.Kind == FeatureKind.Polygon;
                    var (length, area) = Measure(f, o);
                    w.WriteStartObject();
                    w.WriteString("type", "Feature");
                    w.WriteStartObject("geometry");
                    w.WriteString("type", polygon ? "Polygon" : "LineString");
                    w.WriteStartArray("coordinates");
                    if (polygon)
                    {
                        w.WriteStartArray();
                    }

                    // RFC 7946: a polygon ring repeats its first position at the end.
                    var ring = polygon ? f.Vertices.Append(f.Vertices[0]) : f.Vertices;
                    foreach (var v in ring)
                    {
                        w.WriteStartArray();
                        w.WriteNumberValue(Math.Round(v.Longitude, 9));
                        w.WriteNumberValue(Math.Round(v.Latitude, 9));
                        if (v.EllipsoidalHeight is double eh)
                        {
                            w.WriteNumberValue(Math.Round(eh, 3));
                        }

                        w.WriteEndArray();
                    }

                    if (polygon)
                    {
                        w.WriteEndArray();
                    }

                    w.WriteEndArray();
                    w.WriteEndObject();
                    w.WriteStartObject("properties");
                    w.WriteString("name", f.Feature.Name);
                    w.WriteString("code", f.Feature.Code);
                    w.WriteString("description", f.Feature.Description);
                    w.WriteString("kind", polygon ? "polygon" : "line");
                    w.WriteString("vertices", string.Join(",", f.Vertices.Select(v => v.Name)));
                    w.WriteNumber(polygon ? "perimeter" : "length", Math.Round(length, 3));
                    if (area is double a)
                    {
                        w.WriteNumber("area", Math.Round(a, 2));
                    }

                    w.WriteString("crs_xy", o.SystemName);
                    w.WriteEndObject();
                    w.WriteEndObject();
                }

                w.WriteEndArray();
                w.WriteEndObject();
            }

            return Encoding.UTF8.GetString(ms.ToArray());
        }

        /// <summary>KML in WGS84 for Google Earth: points as placemarks, lines and polygons with their names.</summary>
        /// <param name="points">The points to write.</param>
        /// <param name="o">The export options.</param>
        /// <param name="features">The lines and polygons, if any.</param>
        /// <returns>The KML text.</returns>
        internal static string Kml(IReadOnlyList<SurveyPoint> points, ExportOptions o, IReadOnlyList<ExportFeature>? features = null)
        {
            features ??= [];
            var sb = new StringBuilder();
            using (var w = XmlWriter.Create(sb, new XmlWriterSettings { Indent = true, Encoding = Encoding.UTF8 }))
            {
                w.WriteStartDocument();
                w.WriteStartElement("kml", "http://www.opengis.net/kml/2.2");
                w.WriteStartElement("Document");
                w.WriteElementString("name", o.ProjectName);
                foreach (var p in points)
                {
                    var c = Coords(p, o);
                    w.WriteStartElement("Placemark");
                    w.WriteElementString("name", p.Name);
                    w.WriteElementString(
                        "description",
                        $"{p.Code} {p.Description}".Trim() + $"{Environment.NewLine}X {F(c.X, 3)}  Y {F(c.Y, 3)}  H {F(c.H, 3)}{Environment.NewLine}{o.SystemName}{Environment.NewLine}{p.Quality}");
                    w.WriteStartElement("Point");
                    w.WriteElementString("coordinates", $"{F(p.Longitude, 9)},{F(p.Latitude, 9)},0");
                    w.WriteEndElement();
                    w.WriteEndElement();
                }

                foreach (var f in features)
                {
                    var polygon = f.Feature.Kind == FeatureKind.Polygon;
                    var (length, area) = Measure(f, o);
                    var ring = polygon ? f.Vertices.Append(f.Vertices[0]) : f.Vertices;
                    var coordinates = string.Join(" ", ring.Select(v => $"{F(v.Longitude, 9)},{F(v.Latitude, 9)},0"));
                    w.WriteStartElement("Placemark");
                    w.WriteElementString("name", f.Feature.Name);
                    var size = polygon ? string.Format(CultureInfo.CurrentCulture, CoreStrings.AreaAndPerimeter, F(area, 2), F(length, 3)) : string.Format(CultureInfo.CurrentCulture, CoreStrings.LengthMetres, F(length, 3));
                    var description = $"{f.Feature.Code} {f.Feature.Description}".Trim() +
                                      $"{Environment.NewLine}{size}{Environment.NewLine}{o.SystemName}";
                    w.WriteElementString("description", description);
                    if (polygon)
                    {
                        w.WriteStartElement("Polygon");
                        w.WriteStartElement("outerBoundaryIs");
                        w.WriteStartElement("LinearRing");
                        w.WriteElementString("coordinates", coordinates);
                        w.WriteEndElement();
                        w.WriteEndElement();
                        w.WriteEndElement();
                    }
                    else
                    {
                        w.WriteStartElement("LineString");
                        w.WriteElementString("tessellate", "1");
                        w.WriteElementString("coordinates", coordinates);
                        w.WriteEndElement();
                    }

                    w.WriteEndElement();
                }

                w.WriteEndElement();
                w.WriteEndElement();
                w.WriteEndDocument();
            }

            // XmlWriter over a StringBuilder declares utf-16; the file is written as UTF-8.
            return sb.ToString().Replace("encoding=\"utf-16\"", "encoding=\"utf-8\"");
        }

        /// <summary>A CSV field, quoted when it contains a comma, quote or line break.</summary>
        /// <param name="s">The value, if any.</param>
        /// <returns>The field as written in the CSV.</returns>
        internal static string CsvField(string? s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return string.Empty;
            }

            return s.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        }

        /// <summary>A number with a fixed number of decimals and a dot; empty for null.</summary>
        /// <param name="v">The number, if any.</param>
        /// <param name="decimals">The number of decimals.</param>
        /// <returns>The number as text.</returns>
        internal static string F(double? v, int decimals)
        {
            return v is double d ? d.ToString("F" + decimals.ToString(Num), Num) : string.Empty;
        }

        /// <summary>UTF-8 bytes with a BOM, so Excel opens Cyrillic correctly.</summary>
        /// <param name="s">The text.</param>
        /// <returns>The bytes.</returns>
        internal static byte[] WithBom(string s)
        {
            return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(s)];
        }

        /// <summary>Writes one DXF group: the code on one line, the value on the next.</summary>
        /// <param name="sb">The DXF being written.</param>
        /// <param name="code">The group code.</param>
        /// <param name="value">The value.</param>
        private static void Group(StringBuilder sb, int code, string value)
        {
            sb.Append(code.ToString(Num)).Append(CrLf).Append(value).Append(CrLf);
        }

        /// <summary>The plane coordinates a point is written with.</summary>
        /// <param name="p">The point.</param>
        /// <param name="o">The export options, which choose CCS2005 or the local system.</param>
        /// <returns>The point's X, Y and H in the chosen system.</returns>
        private static ExportCoordinates Coords(SurveyPoint p, ExportOptions o)
        {
            return o.Coordinates?.Invoke(p) ?? new ExportCoordinates(p.X, p.Y, p.H);
        }

        /// <summary>Plane length and (for polygons) area in the export coordinates.</summary>
        /// <param name="f">The line or polygon.</param>
        /// <param name="o">The export options, which choose CCS2005 or the local system.</param>
        /// <returns>The length in metres and, for a polygon, the area in square metres.</returns>
        private static (double Length, double? Area) Measure(ExportFeature f, ExportOptions o)
        {
            var plane = f.Vertices.Select(v =>
            {
                var c = Coords(v, o);
                return (c.X, c.Y);
            }).ToList();
            var polygon = f.Feature.Kind == FeatureKind.Polygon;
            return (FeatureGeometry.Length(plane, polygon), polygon ? FeatureGeometry.Area(plane) : null);
        }

        /// <summary>A text without spaces, for space-separated formats.</summary>
        /// <param name="s">The text.</param>
        /// <returns>The trimmed text with spaces replaced by '_'.</returns>
        private static string NoSpaces(string s)
        {
            return s.Trim().Replace(' ', '_');
        }

        /// <summary>DXF text: non-ASCII characters written as \U+XXXX so Cyrillic survives any DXF reader.</summary>
        /// <param name="s">The text.</param>
        /// <returns>The text as written in the DXF.</returns>
        private static string DxfText(string s)
        {
            var sb = new StringBuilder();
            foreach (var ch in s)
            {
                sb.Append(ch is >= ' ' and <= '~' ? ch.ToString() : $"\\U+{(int)ch:X4}");
            }

            return sb.ToString();
        }
    }
}
