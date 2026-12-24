namespace GeoMap.Core.Geoid
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Text;
    using GeoMap.Core.Resources;

    /// <summary>
    /// Reads geoid models: ISG 1.0/2.0 text grids (the International Service for the Geoid's format, used by EGG2015
    /// and most national models), NOAA/PROJ GTX binary grids and ESRI ASCII grids. Only geographic grids are read.
    /// </summary>
    public static class GeoidGridReader
    {
        /// <summary>The most nodes a grid may have, so a phone does not run out of memory (64 MB of values).</summary>
        public const int MaxNodes = 16_000_000;

        /// <summary>Reads a grid; the format is recognised from the content and, for GTX, from the extension.</summary>
        /// <param name="stream">The file's content.</param>
        /// <param name="fileName">The file's name, for the format and the model's default name.</param>
        /// <returns>The grid.</returns>
        /// <exception cref="GeoidGridException">The file is not a grid this reader knows, or is damaged.</exception>
        public static GeoidGrid Read(Stream stream, string fileName)
        {
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            var data = buffer.ToArray();
            var name = Path.GetFileNameWithoutExtension(fileName);
            var extension = Path.GetExtension(fileName).ToLowerInvariant();

            if (extension == ".gtx")
            {
                return ReadGtx(data, name);
            }

            var head = Encoding.UTF8.GetString(data, 0, Math.Min(data.Length, 64 * 1024));
            if (head.Contains("end_of_head", StringComparison.OrdinalIgnoreCase))
            {
                return ReadIsg(Encoding.UTF8.GetString(data), name);
            }

            if (head.TrimStart().StartsWith("ncols", StringComparison.OrdinalIgnoreCase)
                || head.TrimStart().StartsWith("nrows", StringComparison.OrdinalIgnoreCase))
            {
                return ReadAsc(Encoding.UTF8.GetString(data), name);
            }

            if (LooksLikeGtx(data))
            {
                return ReadGtx(data, name);
            }

            throw new GeoidGridException(CoreStrings.GeoidUnknownFormat);
        }

        /// <summary>Reads an ISG grid: a "key : value" header up to end_of_head, then the rows.</summary>
        /// <param name="text">The file's text.</param>
        /// <param name="name">The model's name when the header has none.</param>
        /// <returns>The grid.</returns>
        internal static GeoidGrid ReadIsg(string text, string name)
        {
            var end = text.IndexOf("end_of_head", StringComparison.OrdinalIgnoreCase);
            var header = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var raw in text[..end].Split('\n'))
            {
                var line = raw.Trim();
                var sep = line.IndexOfAny([':', '=']);
                if (sep <= 0)
                {
                    continue;
                }

                var key = string.Join(' ', line[..sep].Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));
                header[key] = line[(sep + 1)..].Trim();
            }

            if (header.TryGetValue("coord type", out var type) && !type.StartsWith("geodetic", StringComparison.OrdinalIgnoreCase))
            {
                throw new GeoidGridException(CoreStrings.GeoidNotGeographic);
            }

            if (header.TryGetValue("data format", out var format) && !format.StartsWith("grid", StringComparison.OrdinalIgnoreCase))
            {
                throw new GeoidGridException(string.Format(CultureInfo.CurrentCulture, CoreStrings.GeoidUnsupported, "data format: " + format));
            }

            var ordering = header.TryGetValue("data ordering", out var o) ? o.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant() : "N-TO-S,W-TO-E";
            if (ordering != "N-TO-S,W-TO-E" && ordering != "S-TO-N,W-TO-E")
            {
                throw new GeoidGridException(string.Format(CultureInfo.CurrentCulture, CoreStrings.GeoidUnsupported, "data ordering: " + o));
            }

            var dms = header.TryGetValue("coord units", out var units) && units.Trim().Equals("dms", StringComparison.OrdinalIgnoreCase);
            var south = Angle(header, "lat min", dms);
            var north = Angle(header, "lat max", dms);
            var west = Angle(header, "lon min", dms);
            var east = Angle(header, "lon max", dms);
            var dlat = Angle(header, "delta lat", dms);
            var dlon = Angle(header, "delta lon", dms);
            var rows = (int)ParseNumber(Required(header, "nrows"), "nrows");
            var columns = (int)ParseNumber(Required(header, "ncols"), "ncols");
            var nodata = header.TryGetValue("nodata", out var nd) ? ParseNumber(nd, "nodata") : double.NaN;
            var modelName = header.TryGetValue("model name", out var mn) && mn.Length > 0 ? mn : name;

            CheckSize(rows, columns);

            // The extremes are the outer nodes, or for a cell-registered grid the outer cell edges.
            if (Math.Abs(((north - south) / dlat) + 1 - rows) > 1e-3 || Math.Abs(((east - west) / dlon) + 1 - columns) > 1e-3)
            {
                if (Math.Abs(((north - south) / dlat) - rows) < 1e-3 && Math.Abs(((east - west) / dlon) - columns) < 1e-3)
                {
                    south += dlat / 2;
                    west += dlon / 2;
                }
                else
                {
                    throw new GeoidGridException(CoreStrings.GeoidHeaderMismatch);
                }
            }

            // The rest of the end_of_head line is decoration, such as "=====".
            var data = text.IndexOf('\n', end);
            var values = ReadValues(data < 0 ? [] : text.AsSpan(data + 1), rows, columns, nodata, northFirst: ordering.StartsWith('N'));
            return new GeoidGrid(modelName, south, NormaliseLongitude(west), dlat, dlon, rows, columns, values);
        }

        /// <summary>Reads an ESRI ASCII grid: ncols, nrows, xll/yll corner or centre, cellsize, NODATA_value, then the rows from the north.</summary>
        /// <param name="text">The file's text.</param>
        /// <param name="name">The model's name.</param>
        /// <returns>The grid.</returns>
        internal static GeoidGrid ReadAsc(string text, string name)
        {
            var header = new Dictionary<string, string>(StringComparer.Ordinal);
            var pos = 0;
            while (pos < text.Length)
            {
                var next = text.IndexOf('\n', pos);
                var line = (next < 0 ? text[pos..] : text[pos..next]).Trim();
                if (line.Length > 0 && !char.IsLetter(line[0]))
                {
                    break;
                }

                var parts = line.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 2)
                {
                    header[parts[0].ToLowerInvariant()] = parts[1].Trim();
                }

                pos = next < 0 ? text.Length : next + 1;
            }

            var columns = (int)ParseNumber(Required(header, "ncols"), "ncols");
            var rows = (int)ParseNumber(Required(header, "nrows"), "nrows");
            CheckSize(rows, columns);

            var dx = header.TryGetValue("cellsize", out var cs) ? ParseNumber(cs, "cellsize") : ParseNumber(Required(header, "dx"), "dx");
            var dy = header.TryGetValue("cellsize", out cs) ? dx : ParseNumber(Required(header, "dy"), "dy");
            var west = header.TryGetValue("xllcenter", out var xc) ? ParseNumber(xc, "xllcenter") : ParseNumber(Required(header, "xllcorner"), "xllcorner") + (dx / 2);
            var south = header.TryGetValue("yllcenter", out var yc) ? ParseNumber(yc, "yllcenter") : ParseNumber(Required(header, "yllcorner"), "yllcorner") + (dy / 2);
            var nodata = header.TryGetValue("nodata_value", out var nd) ? ParseNumber(nd, "NODATA_value") : double.NaN;
            if (Math.Abs(south) > 90 || Math.Abs(west) > 360 || dx > 10 || dy > 10)
            {
                throw new GeoidGridException(CoreStrings.GeoidNotGeographic);
            }

            var values = ReadValues(text.AsSpan(pos), rows, columns, nodata, northFirst: true);
            return new GeoidGrid(name, south, NormaliseLongitude(west), dy, dx, rows, columns, values);
        }

        /// <summary>Reads a GTX grid: a big-endian header (south, west, spacing, rows, columns) and float rows from the south.</summary>
        /// <param name="data">The file's bytes.</param>
        /// <param name="name">The model's name.</param>
        /// <returns>The grid.</returns>
        internal static GeoidGrid ReadGtx(byte[] data, string name)
        {
            if (!LooksLikeGtx(data))
            {
                throw new GeoidGridException(CoreStrings.GeoidDamaged);
            }

            var span = data.AsSpan();
            var south = BinaryPrimitives.ReadDoubleBigEndian(span);
            var west = BinaryPrimitives.ReadDoubleBigEndian(span[8..]);
            var dlat = BinaryPrimitives.ReadDoubleBigEndian(span[16..]);
            var dlon = BinaryPrimitives.ReadDoubleBigEndian(span[24..]);
            var rows = BinaryPrimitives.ReadInt32BigEndian(span[32..]);
            var columns = BinaryPrimitives.ReadInt32BigEndian(span[36..]);
            CheckSize(rows, columns);

            var values = new float[rows * columns];
            for (var k = 0; k < values.Length; k++)
            {
                var v = BinaryPrimitives.ReadSingleBigEndian(span[(40 + (k * 4))..]);

                // GTX marks missing values with -88.8888.
                values[k] = Math.Abs(v + 88.8888f) < 1e-3f ? float.NaN : v;
            }

            return new GeoidGrid(name, south, NormaliseLongitude(west), dlat, dlon, rows, columns, values);
        }

        /// <summary>Whether the bytes have a plausible GTX header whose size matches the file.</summary>
        /// <param name="data">The file's bytes.</param>
        /// <returns>True for a GTX grid.</returns>
        private static bool LooksLikeGtx(byte[] data)
        {
            if (data.Length < 40)
            {
                return false;
            }

            var span = data.AsSpan();
            var south = BinaryPrimitives.ReadDoubleBigEndian(span);
            var dlat = BinaryPrimitives.ReadDoubleBigEndian(span[16..]);
            var dlon = BinaryPrimitives.ReadDoubleBigEndian(span[24..]);
            var rows = BinaryPrimitives.ReadInt32BigEndian(span[32..]);
            var columns = BinaryPrimitives.ReadInt32BigEndian(span[36..]);
            return Math.Abs(south) <= 90 && dlat > 0 && dlat <= 10 && dlon > 0 && dlon <= 10
                && rows > 1 && columns > 1 && 40 + ((long)rows * columns * 4) == data.Length;
        }

        /// <summary>Reads the rows of values after a text header into south-first order.</summary>
        /// <param name="text">The text after the header.</param>
        /// <param name="rows">Number of rows.</param>
        /// <param name="columns">Number of columns.</param>
        /// <param name="nodata">The value that marks a missing node, or NaN.</param>
        /// <param name="northFirst">Whether the file starts with the northern row.</param>
        /// <returns>The values, NaN where missing.</returns>
        private static float[] ReadValues(ReadOnlySpan<char> text, int rows, int columns, double nodata, bool northFirst)
        {
            var values = new float[rows * columns];
            var k = 0;
            var i = 0;
            while (i < text.Length)
            {
                while (i < text.Length && char.IsWhiteSpace(text[i]))
                {
                    i++;
                }

                var start = i;
                while (i < text.Length && !char.IsWhiteSpace(text[i]))
                {
                    i++;
                }

                if (i == start)
                {
                    break;
                }

                if (k == values.Length)
                {
                    throw new GeoidGridException(CoreStrings.GeoidHeaderMismatch);
                }

                if (!double.TryParse(text[start..i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                {
                    throw new GeoidGridException(string.Format(CultureInfo.CurrentCulture, CoreStrings.GeoidBadValue, text[start..i].ToString()));
                }

                var row = k / columns;
                var target = ((northFirst ? rows - 1 - row : row) * columns) + (k % columns);
                values[target] = !double.IsNaN(nodata) && Math.Abs(v - nodata) < 1e-6 ? float.NaN : (float)v;
                k++;
            }

            if (k != values.Length)
            {
                throw new GeoidGridException(CoreStrings.GeoidHeaderMismatch);
            }

            return values;
        }

        /// <summary>Refuses grids too big for the phone.</summary>
        /// <param name="rows">Number of rows.</param>
        /// <param name="columns">Number of columns.</param>
        private static void CheckSize(int rows, int columns)
        {
            if (rows < 2 || columns < 2)
            {
                throw new GeoidGridException(CoreStrings.GeoidDamaged);
            }

            if ((long)rows * columns > MaxNodes)
            {
                throw new GeoidGridException(string.Format(CultureInfo.CurrentCulture, CoreStrings.GeoidTooLarge, rows, columns));
            }
        }

        /// <summary>A header value that must be there.</summary>
        /// <param name="header">The header.</param>
        /// <param name="key">The key.</param>
        /// <returns>The value.</returns>
        private static string Required(Dictionary<string, string> header, string key)
        {
            return header.TryGetValue(key, out var v) && v.Length > 0
                ? v
                : throw new GeoidGridException(string.Format(CultureInfo.CurrentCulture, CoreStrings.GeoidMissingHeader, key));
        }

        /// <summary>An angle in the ISG header, in degrees or in degrees, minutes and seconds.</summary>
        /// <param name="header">The header.</param>
        /// <param name="key">The key.</param>
        /// <param name="dms">Whether the header gives angles as degrees, minutes and seconds.</param>
        /// <returns>The angle in degrees.</returns>
        private static double Angle(Dictionary<string, string> header, string key, bool dms)
        {
            var v = Required(header, key);
            return dms ? ParseDms(v) : ParseNumber(v, key);
        }

        /// <summary>A number in the header.</summary>
        /// <param name="text">The text.</param>
        /// <param name="key">The key, for the message.</param>
        /// <returns>The number.</returns>
        private static double ParseNumber(string text, string key)
        {
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
                ? v
                : throw new GeoidGridException(string.Format(CultureInfo.CurrentCulture, CoreStrings.GeoidBadValue, key + " " + text));
        }

        /// <summary>An angle in degrees, minutes and seconds, such as 41°30'00" or 41 30 00, as degrees.</summary>
        /// <param name="text">The text.</param>
        /// <returns>The angle in degrees.</returns>
        private static double ParseDms(string text)
        {
            var negative = text.TrimStart().StartsWith('-');
            var parts = new string(text.Select(c => char.IsDigit(c) || c == '.' ? c : ' ').ToArray())
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(p => ParseNumber(p, text))
                .ToArray();
            if (parts.Length == 0)
            {
                throw new GeoidGridException(string.Format(CultureInfo.CurrentCulture, CoreStrings.GeoidBadValue, text));
            }

            var degrees = parts[0] + (parts.Length > 1 ? parts[1] / 60 : 0) + (parts.Length > 2 ? parts[2] / 3600 : 0);
            return negative ? -degrees : degrees;
        }

        /// <summary>A western longitude of 180° or more (grids from 0° to 360°) as negative.</summary>
        /// <param name="west">The longitude, degrees.</param>
        /// <returns>The longitude from −180° to 180°.</returns>
        private static double NormaliseLongitude(double west)
        {
            return west >= 180 ? west - 360 : west;
        }
    }
}
