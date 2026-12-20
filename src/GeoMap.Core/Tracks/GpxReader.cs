namespace GeoMap.Core.Tracks
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Xml;

    /// <summary>Reads the track points of a GPX file, all tracks and segments as one list.</summary>
    public static class GpxReader
    {
        /// <summary>Reads the points; a file cut short gives the points before the cut.</summary>
        /// <param name="stream">The GPX.</param>
        /// <returns>The track's name, when it has one, and its points.</returns>
        public static (string? Name, List<TrackPoint> Points) Read(Stream stream)
        {
            var points = new List<TrackPoint>();
            string? name = null;
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, IgnoreWhitespace = true });
            try
            {
                // ReadElementContentAsString already moves to the next node, so only other nodes call Read.
                reader.Read();
                while (!reader.EOF)
                {
                    if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "name" && name is null)
                    {
                        name = reader.ReadElementContentAsString();
                        continue;
                    }

                    if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "trkpt" && ReadPoint(reader) is TrackPoint p)
                    {
                        points.Add(p);
                    }

                    reader.Read();
                }
            }
            catch (XmlException)
            {
                // The file ends early (the app was killed while recording): keep what was read.
            }

            return (name, points);
        }

        /// <summary>Reads one trkpt and its children; null when it has no valid coordinates.</summary>
        /// <param name="reader">The reader on the trkpt element.</param>
        /// <returns>The point, or null.</returns>
        private static TrackPoint? ReadPoint(XmlReader reader)
        {
            var hasLat = double.TryParse(reader.GetAttribute("lat"), NumberStyles.Float, CultureInfo.InvariantCulture, out var lat);
            var hasLon = double.TryParse(reader.GetAttribute("lon"), NumberStyles.Float, CultureInfo.InvariantCulture, out var lon);
            DateTimeOffset time = default;
            double? ele = null;
            int? sat = null;
            double? hdop = null;

            if (!reader.IsEmptyElement)
            {
                using var point = reader.ReadSubtree();
                point.Read();
                point.Read();
                while (!point.EOF)
                {
                    if (point.NodeType != XmlNodeType.Element)
                    {
                        point.Read();
                        continue;
                    }

                    switch (point.LocalName)
                    {
                        case "ele":
                        {
                            ele = Number(point.ReadElementContentAsString());
                            break;
                        }

                        case "time":
                        {
                            DateTimeOffset.TryParse(point.ReadElementContentAsString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out time);
                            break;
                        }

                        case "sat":
                        {
                            sat = int.TryParse(point.ReadElementContentAsString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;
                            break;
                        }

                        case "hdop":
                        {
                            hdop = Number(point.ReadElementContentAsString());
                            break;
                        }

                        default:
                        {
                            point.Skip();
                            break;
                        }
                    }
                }
            }

            return hasLat && hasLon ? new TrackPoint(time, lat, lon, ele, null, sat, hdop) : null;
        }

        /// <summary>A number, or null when the text is not one.</summary>
        /// <param name="text">The text.</param>
        /// <returns>The number, or null.</returns>
        private static double? Number(string text)
        {
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
        }
    }
}
