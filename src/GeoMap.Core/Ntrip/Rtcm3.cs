using System;

namespace GeoMap.Core.Ntrip
{
    /// <summary>One RTCM 3 frame: preamble 0xD3, 10-bit length, payload, CRC-24Q.</summary>
    public readonly record struct Rtcm3Frame(int MessageType, int Length);

    /// <summary>RTCM 3 framing (preamble, length, CRC-24Q) and the station messages 1005/1006.</summary>
    public static class Rtcm3
    {
        private const double A = 6378137.0;
        private const double F = 1 / 298.257222101; // GRS80
        private const double E2 = F * (2 - F);

        /// <summary>ECEF (m) → latitude, longitude (degrees) and ellipsoidal height (m), GRS80. Bowring, iterated.</summary>
        public static (double Latitude, double Longitude, double Height) EcefToGeodetic(double x, double y, double z)
        {
            var lon = Math.Atan2(y, x);
            var p = Math.Sqrt(x * x + y * y);
            var lat = Math.Atan2(z, p * (1 - E2));
            double h = 0;
            for (var i = 0; i < 8; i++)
            {
                var s = Math.Sin(lat);
                var n = A / Math.Sqrt(1 - E2 * s * s);
                h = p / Math.Cos(lat) - n;
                lat = Math.Atan2(z, p * (1 - E2 * n / (n + h)));
            }

            return (lat * 180 / Math.PI, lon * 180 / Math.PI, h);
        }

        /// <summary>GRS80 latitude, longitude (degrees) and ellipsoidal height (m) to ECEF X, Y, Z (m).</summary>
        public static (double X, double Y, double Z) GeodeticToEcef(double latitude, double longitude, double height)
        {
            var la = latitude * Math.PI / 180;
            var lo = longitude * Math.PI / 180;
            var n = A / Math.Sqrt(1 - E2 * Math.Sin(la) * Math.Sin(la));
            return ((n + height) * Math.Cos(la) * Math.Cos(lo), (n + height) * Math.Cos(la) * Math.Sin(lo), (n * (1 - E2) + height) * Math.Sin(la));
        }

        /// <summary>Human name of the common RTCM 3 messages.</summary>
        public static string Describe(int type)
        {
            return type switch
            {
                1005 or 1006 => "база",
                1007 or 1008 or 1033 => "антена",
                1019 => "GPS еф.",
                1020 => "ГЛОНАСС еф.",
                1042 => "BeiDou еф.",
                1045 or 1046 => "Galileo еф.",
                1230 => "ГЛОНАСС отм.",
                >= 1071 and <= 1077 => "GPS",
                >= 1081 and <= 1087 => "ГЛОНАСС",
                >= 1091 and <= 1097 => "Galileo",
                >= 1111 and <= 1117 => "QZSS",
                >= 1121 and <= 1127 => "BeiDou",
                >= 1001 and <= 1004 => "GPS (стар)",
                >= 1009 and <= 1012 => "ГЛОНАСС (стар)",
                _ => "",
            };
        }
    }

    /// <summary>Reference station position from message 1005 or 1006 (antenna reference point, ECEF).</summary>
    public sealed record RtcmStation(int StationId, double X, double Y, double Z, double? AntennaHeight)
    {
        /// <summary>The station position as latitude, longitude (degrees) and ellipsoidal height (m).</summary>
        public (double Latitude, double Longitude, double Height) Geodetic => Rtcm3.EcefToGeodetic(X, Y, Z);
    }

    /// <summary>
    /// Splits an RTCM 3 byte stream into frames and checks them, for statistics only: the bytes go to the receiver
    /// unchanged whatever this finds. Resynchronises on the next 0xD3 after a bad CRC.
    /// </summary>
    public sealed class Rtcm3Parser
    {
        private const int MaxFrame = 3 + 1023 + 3;
        private readonly byte[] buffer = new byte[MaxFrame * 2];
        private int count;

        /// <summary>Raised for every frame with a valid CRC.</summary>
        public event Action<Rtcm3Frame>? FrameReceived;

        /// <summary>Raised for every station message (1005/1006).</summary>
        public event Action<RtcmStation>? StationReceived;

        /// <summary>Frames with a valid CRC so far.</summary>
        public long ValidFrames { get; private set; }

        /// <summary>Frames dropped for a wrong CRC so far.</summary>
        public long CrcErrors { get; private set; }

        /// <summary>The CRC-24Q of RTCM 3 frames.</summary>
        public static int Crc24Q(ReadOnlySpan<byte> data)
        {
            var crc = 0;
            foreach (var b in data)
            {
                crc ^= b << 16;
                for (var i = 0; i < 8; i++)
                {
                    crc <<= 1;
                    if ((crc & 0x1000000) != 0)
                    {
                        crc ^= 0x1864CFB;
                    }
                }
            }

            return crc & 0xFFFFFF;
        }

        /// <summary>Adds received bytes and raises the events for every complete frame.</summary>
        public void Push(ReadOnlySpan<byte> data)
        {
            while (!data.IsEmpty)
            {
                var n = Math.Min(data.Length, buffer.Length - count);
                data[..n].CopyTo(buffer.AsSpan(count));
                count += n;
                data = data[n..];
                Drain();
            }
        }

        /// <summary>Decodes the payload of message 1005 or 1006.</summary>
        internal static RtcmStation DecodeStation(ReadOnlySpan<byte> p, int type)
        {
            // DF002 type 12, DF003 station 12, DF021 ITRF year 6, DF022-DF025 4 bits, DF025 X 38 signed,
            // DF142 1, DF001 1, DF026 Y 38 signed, DF364 2, DF027 Z 38 signed, [1006: DF028 antenna height 16].
            var station = (int)GetBits(p, 12, 12);
            var x = GetSigned(p, 34, 38) * 0.0001;
            var y = GetSigned(p, 74, 38) * 0.0001;
            var z = GetSigned(p, 114, 38) * 0.0001;
            double? h = type == 1006 ? GetBits(p, 152, 16) * 0.0001 : null;
            return new RtcmStation(station, x, y, z, h);
        }

        /// <summary>
        /// <paramref name="count"/> bits from bit <paramref name="start"/>, most significant first, as unsigned.
        /// </summary>
        internal static ulong GetBits(ReadOnlySpan<byte> data, int start, int count)
        {
            ulong v = 0;
            for (var i = start; i < start + count; i++)
            {
                v = (v << 1) | (uint)((data[i >> 3] >> (7 - (i & 7))) & 1);
            }

            return v;
        }

        /// <summary>
        /// <paramref name="count"/> bits from bit <paramref name="start"/> as a two's-complement signed number.
        /// </summary>
        internal static long GetSigned(ReadOnlySpan<byte> data, int start, int count)
        {
            var v = (long)GetBits(data, start, count);
            return (v & (1L << (count - 1))) != 0 ? v - (1L << count) : v;
        }

        /// <summary>
        /// Takes every complete frame out of the buffer, skipping bytes until a preamble with a valid CRC.
        /// </summary>
        private void Drain()
        {
            var pos = 0;
            while (true)
            {
                // Find the preamble.
                while (pos < count && buffer[pos] != 0xD3)
                {
                    pos++;
                }

                if (count - pos < 3)
                {
                    break;
                }

                // Six reserved bits must be zero.
                if ((buffer[pos + 1] & 0xFC) != 0)
                {
                    pos++;
                    continue;
                }

                var length = ((buffer[pos + 1] & 0x03) << 8) | buffer[pos + 2];
                var total = 3 + length + 3;
                if (count - pos < total)
                {
                    break;
                }

                var frame = buffer.AsSpan(pos, total);
                var crc = (frame[^3] << 16) | (frame[^2] << 8) | frame[^1];
                if (Crc24Q(frame[..^3]) != crc)
                {
                    CrcErrors++;
                    pos++;
                    continue;
                }

                ValidFrames++;
                var payload = frame.Slice(3, length);
                var type = length >= 2 ? (int)GetBits(payload, 0, 12) : 0;
                FrameReceived?.Invoke(new Rtcm3Frame(type, length));
                if ((type == 1005 && length >= 19) || (type == 1006 && length >= 21))
                {
                    StationReceived?.Invoke(DecodeStation(payload, type));
                }

                pos += total;
            }

            // Keep the unprocessed tail.
            if (pos > 0)
            {
                Buffer.BlockCopy(buffer, pos, buffer, 0, count - pos);
                count -= pos;
            }

            if (count == buffer.Length)
            {
                count = 0; // cannot happen with valid frames; never wedge
            }
        }
    }
}
