namespace GeoMap.Core.Ntrip
{
    using System;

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
        /// <param name="data">The bytes from the preamble to the end of the payload.</param>
        /// <returns>The 24-bit CRC.</returns>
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
        /// <param name="data">The bytes received.</param>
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
        /// <param name="p">The payload.</param>
        /// <param name="type">1005, or 1006 with the antenna height.</param>
        /// <returns>The station's ID and position.</returns>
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
        /// <param name="data">The payload.</param>
        /// <param name="start">The first bit, from 0.</param>
        /// <param name="count">The number of bits, up to 64.</param>
        /// <returns>The value.</returns>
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
        /// <param name="data">The payload.</param>
        /// <param name="start">The first bit, from 0.</param>
        /// <param name="count">The number of bits, up to 64.</param>
        /// <returns>The value.</returns>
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
