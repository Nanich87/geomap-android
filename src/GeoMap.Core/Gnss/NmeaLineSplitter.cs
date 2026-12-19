namespace GeoMap.Core.Gnss
{
    using System;
    using System.Collections.Generic;
    using System.Text;

    /// <summary>
    /// Splits a raw byte stream from a receiver into NMEA lines.
    /// The stream may also carry binary data (UBX, Unicore binary, echoed RTCM): any line
    /// that contains a non-printable byte is dropped, and so is anything outside a line.
    /// </summary>
    public sealed class NmeaLineSplitter
    {
        /// <summary>Longer than NMEA's 82 characters, because some receivers send longer sentences.</summary>
        public const int MaxLineLength = 512;

        private readonly StringBuilder line = new(128);
        private bool inLine;

        /// <summary>Feeds bytes and adds each complete line to <paramref name="lines"/>.</summary>
        /// <param name="data">The bytes received.</param>
        /// <param name="lines">Gets the complete lines.</param>
        public void Push(ReadOnlySpan<byte> data, List<string> lines)
        {
            foreach (var b in data)
            {
                if (b == (byte)'$' || b == (byte)'!')
                {
                    line.Clear();
                    line.Append((char)b);
                    inLine = true;
                    continue;
                }

                if (!inLine)
                {
                    continue;
                }

                if (b == (byte)'\r' || b == (byte)'\n')
                {
                    if (line.Length > 1)
                    {
                        lines.Add(line.ToString());
                    }

                    Reset();
                }
                else if (b < 0x20 || b > 0x7E || line.Length >= MaxLineLength)
                {
                    Reset();
                }
                else
                {
                    line.Append((char)b);
                }
            }
        }

        /// <summary>Drops a partly received line, e.g. after a reconnect.</summary>
        public void Reset()
        {
            line.Clear();
            inLine = false;
        }
    }
}
