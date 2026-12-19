namespace GeoMap.Data
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.Linq;

    /// <summary>
    /// GeoPackage geometry blobs (OGC 12-128, section 2.1.3): a "GP" header followed by ISO WKB.
    /// Points, line strings and single-ring polygons, with or without Z.
    /// </summary>
    internal static class GeoPackageGeometry
    {
        private const uint WkbPoint = 1;
        private const uint WkbPointZ = 1001;
        private const uint WkbLineString = 2;
        private const uint WkbLineStringZ = 1002;
        private const uint WkbPolygon = 3;
        private const uint WkbPolygonZ = 1003;

        /// <summary>Header (8 bytes, little endian, no envelope) + WKB Point or Point Z.</summary>
        /// <param name="srsId">The SRS of the coordinates.</param>
        /// <param name="x">The first coordinate (easting).</param>
        /// <param name="y">The second coordinate (northing).</param>
        /// <param name="z">The height, if known.</param>
        /// <returns>The geometry blob.</returns>
        public static byte[] Point(int srsId, double x, double y, double? z)
        {
            var size = 8 + 1 + 4 + (8 * (z is null ? 2 : 3));
            var b = new byte[size];

            b[0] = (byte)'G';
            b[1] = (byte)'P';
            b[2] = 0;    // version 1
            b[3] = 0x01; // flags: little endian, no envelope, not empty, standard
            BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), srsId);

            b[8] = 1; // WKB little endian
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(9), z is null ? WkbPoint : WkbPointZ);
            BinaryPrimitives.WriteDoubleLittleEndian(b.AsSpan(13), x);
            BinaryPrimitives.WriteDoubleLittleEndian(b.AsSpan(21), y);
            if (z is double zv)
            {
                BinaryPrimitives.WriteDoubleLittleEndian(b.AsSpan(29), zv);
            }

            return b;
        }

        /// <summary>Reads a point written by <see cref="Point"/> (or any little/big endian GP point without envelope rules violated).</summary>
        /// <param name="blob">The geometry blob.</param>
        /// <returns>The coordinates.</returns>
        public static (double X, double Y, double? Z) ReadPoint(ReadOnlySpan<byte> blob)
        {
            if (blob.Length < 8 || blob[0] != 'G' || blob[1] != 'P')
            {
                throw new FormatException("Not a GeoPackage geometry.");
            }

            var flags = blob[3];
            var envelope = (flags >> 1) & 0x07;
            var envelopeBytes = envelope switch { 0 => 0, 1 => 32, 2 or 3 => 48, 4 => 64, _ => throw new FormatException("Bad envelope.") };
            var wkb = blob[(8 + envelopeBytes)..];

            var little = wkb[0] == 1;
            uint type = little ? BinaryPrimitives.ReadUInt32LittleEndian(wkb[1..]) : BinaryPrimitives.ReadUInt32BigEndian(wkb[1..]);
            return type switch
            {
                WkbPoint => (Read(wkb, 5, little), Read(wkb, 13, little), null),
                WkbPointZ => (Read(wkb, 5, little), Read(wkb, 13, little), Read(wkb, 21, little)),
                _ => throw new FormatException($"Unsupported geometry type {type}."),
            };
        }

        /// <summary>LineString (Z when every vertex has a height), with an XY envelope in the header.</summary>
        /// <param name="srsId">The SRS of the coordinates.</param>
        /// <param name="v">The vertices.</param>
        /// <returns>The geometry blob.</returns>
        public static byte[] LineString(int srsId, IReadOnlyList<(double X, double Y, double? Z)> v)
        {
            return Build(srsId, v, polygon: false);
        }

        /// <summary>Polygon with one ring. The ring is closed here: pass the vertices without repeating the first.</summary>
        /// <param name="srsId">The SRS of the coordinates.</param>
        /// <param name="v">The ring's vertices.</param>
        /// <returns>The geometry blob.</returns>
        public static byte[] Polygon(int srsId, IReadOnlyList<(double X, double Y, double? Z)> v)
        {
            return Build(srsId, [.. v, v[0]], polygon: true);
        }

        /// <summary>Vertices of a line string or of a polygon's outer ring (the closing vertex included).</summary>
        /// <param name="blob">The geometry blob.</param>
        /// <returns>The vertices.</returns>
        public static IReadOnlyList<(double X, double Y, double? Z)> ReadVertices(ReadOnlySpan<byte> blob)
        {
            if (blob.Length < 8 || blob[0] != 'G' || blob[1] != 'P')
            {
                throw new FormatException("Not a GeoPackage geometry.");
            }

            var envelope = (blob[3] >> 1) & 0x07;
            var envelopeBytes = envelope switch { 0 => 0, 1 => 32, 2 or 3 => 48, 4 => 64, _ => throw new FormatException("Bad envelope.") };
            var wkb = blob[(8 + envelopeBytes)..];
            var little = wkb[0] == 1;
            var type = ReadU32(wkb, 1, little);
            var (polygon, hasZ) = type switch
            {
                WkbLineString => (false, false),
                WkbLineStringZ => (false, true),
                WkbPolygon => (true, false),
                WkbPolygonZ => (true, true),
                _ => throw new FormatException($"Unsupported geometry type {type}."),
            };
            var at = 5 + (polygon ? 4 : 0);
            var n = (int)ReadU32(wkb, at, little);
            at += 4;
            var list = new List<(double, double, double?)>(n);
            for (var i = 0; i < n; i++)
            {
                var x = Read(wkb, at, little);
                var y = Read(wkb, at + 8, little);
                at += 16;
                double? z = null;
                if (hasZ)
                {
                    z = Read(wkb, at, little);
                    at += 8;
                }

                list.Add((x, y, z));
            }

            return list;
        }

        /// <summary>A GeoPackage blob with a 2D or 3D LineString or Polygon (WKB) and its envelope.</summary>
        /// <param name="srsId">The SRS of the coordinates.</param>
        /// <param name="v">The vertices.</param>
        /// <param name="polygon">Whether to write a polygon (closing the ring) rather than a line.</param>
        /// <returns>The geometry blob.</returns>
        private static byte[] Build(int srsId, IReadOnlyList<(double X, double Y, double? Z)> v, bool polygon)
        {
            if (v.Count == 0)
            {
                throw new ArgumentException("No vertices.", nameof(v));
            }

            var hasZ = v.All(p => p.Z is not null);
            var dims = hasZ ? 3 : 2;
            var wkbSize = 1 + 4 + (polygon ? 4 : 0) + 4 + (v.Count * dims * 8);
            var b = new byte[8 + 32 + wkbSize];

            b[0] = (byte)'G';
            b[1] = (byte)'P';
            b[2] = 0;
            b[3] = 0x01 | (1 << 1); // little endian, envelope [minx, maxx, miny, maxy]
            BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), srsId);
            BinaryPrimitives.WriteDoubleLittleEndian(b.AsSpan(8), v.Min(p => p.X));
            BinaryPrimitives.WriteDoubleLittleEndian(b.AsSpan(16), v.Max(p => p.X));
            BinaryPrimitives.WriteDoubleLittleEndian(b.AsSpan(24), v.Min(p => p.Y));
            BinaryPrimitives.WriteDoubleLittleEndian(b.AsSpan(32), v.Max(p => p.Y));

            var o = 40;
            b[o++] = 1;
            var type = polygon ? (hasZ ? WkbPolygonZ : WkbPolygon) : (hasZ ? WkbLineStringZ : WkbLineString);
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(o), type);
            o += 4;
            if (polygon)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(o), 1); // one ring
                o += 4;
            }

            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(o), (uint)v.Count);
            o += 4;
            foreach (var (x, y, z) in v)
            {
                BinaryPrimitives.WriteDoubleLittleEndian(b.AsSpan(o), x);
                BinaryPrimitives.WriteDoubleLittleEndian(b.AsSpan(o + 8), y);
                o += 16;
                if (hasZ)
                {
                    BinaryPrimitives.WriteDoubleLittleEndian(b.AsSpan(o), z!.Value);
                    o += 8;
                }
            }

            return b;
        }

        /// <summary>A 32-bit unsigned integer in the given byte order.</summary>
        /// <param name="wkb">The bytes.</param>
        /// <param name="offset">Where the number starts.</param>
        /// <param name="little">Whether the bytes are little endian.</param>
        /// <returns>The number.</returns>
        private static uint ReadU32(ReadOnlySpan<byte> wkb, int offset, bool little)
        {
            return little
            ? BinaryPrimitives.ReadUInt32LittleEndian(wkb[offset..])
            : BinaryPrimitives.ReadUInt32BigEndian(wkb[offset..]);
        }

        /// <summary>A double in the given byte order.</summary>
        /// <param name="wkb">The bytes.</param>
        /// <param name="offset">Where the number starts.</param>
        /// <param name="little">Whether the bytes are little endian.</param>
        /// <returns>The number.</returns>
        private static double Read(ReadOnlySpan<byte> wkb, int offset, bool little)
        {
            return little
            ? BinaryPrimitives.ReadDoubleLittleEndian(wkb[offset..])
            : BinaryPrimitives.ReadDoubleBigEndian(wkb[offset..]);
        }
    }
}
