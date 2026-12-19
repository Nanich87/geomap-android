namespace GeoMap.Core.Gnss
{
    using System;
    using System.Collections.Generic;

    /// <summary>Finds UBX-ACK-ACK / ACK-NAK frames in the raw receiver stream (between NMEA and RTCM bytes).</summary>
    public sealed class UbxAckParser
    {
        private readonly List<byte> buf = [];

        /// <summary>Acknowledged (class, id, true) or refused (class, id, false) messages in this chunk.</summary>
        /// <param name="data">The bytes received.</param>
        /// <returns>The acknowledgements found.</returns>
        public List<(byte Class, byte Id, bool Ack)> Push(ReadOnlySpan<byte> data)
        {
            buf.AddRange(data.ToArray());
            var found = new List<(byte, byte, bool)>();
            var i = 0;
            while (i + 10 <= buf.Count)
            {
                if (buf[i] == 0xB5 && buf[i + 1] == 0x62 && buf[i + 2] == 0x05 && buf[i + 3] <= 0x01 &&
                    buf[i + 4] == 0x02 && buf[i + 5] == 0x00)
                {
                    byte a = 0, b = 0;
                    for (var k = i + 2; k < i + 8; k++)
                    {
                        a += buf[k];
                        b += a;
                    }

                    if (buf[i + 8] == a && buf[i + 9] == b)
                    {
                        found.Add((buf[i + 6], buf[i + 7], buf[i + 3] == 0x01));
                        i += 10;
                        continue;
                    }
                }

                i++;
            }

            // Keep a possible partial frame at the end.
            buf.RemoveRange(0, Math.Min(i, buf.Count));
            if (buf.Count > 64)
            {
                buf.RemoveRange(0, buf.Count - 9);
            }

            return found;
        }
    }
}
