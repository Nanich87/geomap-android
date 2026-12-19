using System;
using System.Collections.Generic;
using System.Globalization;

namespace GeoMap.Core.Gnss
{
    /// <summary>
    /// One NMEA 0183 sentence split into its address and data fields.
    /// Example: <c>$GNGGA,123519.00,4807.038,N,...*47</c> gives talker <c>GN</c>, type <c>GGA</c>.
    /// </summary>
    public sealed class NmeaSentence
    {
        /// <summary>Creates a parsed sentence; use <see cref="TryParse"/>.</summary>
        private NmeaSentence(string talker, string type, string[] fields, string raw)
        {
            Talker = talker;
            Type = type;
            Fields = fields;
            Raw = raw;
        }

        /// <summary>Talker id, e.g. GP, GN, GL, GA, GB, BD, GQ. For proprietary sentences it is "P".</summary>
        public string Talker { get; }

        /// <summary>Sentence type, e.g. GGA, RMC, GST. For proprietary sentences it is the rest of the address (e.g. "UBX").</summary>
        public string Type { get; }

        /// <summary>Data fields after the address, without the checksum.</summary>
        public IReadOnlyList<string> Fields { get; }

        /// <summary>The original line, without CR/LF.</summary>
        public string Raw { get; }

        /// <summary>Gets a field, or an empty string if the sentence is shorter.</summary>
        public string this[int index] => index < Fields.Count ? Fields[index] : string.Empty;

        /// <summary>
        /// Parses one line. A line with a checksum is accepted only if the checksum matches.
        /// A line without a checksum is accepted, because some receivers and bridges drop it.
        /// </summary>
        public static bool TryParse(string? line, out NmeaSentence? sentence)
        {
            sentence = null;
            if (string.IsNullOrEmpty(line))
            {
                return false;
            }

            line = line.TrimEnd('\r', '\n');
            if (line.Length < 6 || (line[0] != '$' && line[0] != '!'))
            {
                return false;
            }

            var body = line.AsSpan(1);
            var star = body.LastIndexOf('*');
            if (star >= 0)
            {
                var checksumText = body[(star + 1)..];
                if (checksumText.Length != 2 ||
                    !byte.TryParse(checksumText, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var expected))
                {
                    return false;
                }

                body = body[..star];
                if (ComputeChecksum(body) != expected)
                {
                    return false;
                }
            }

            var parts = body.ToString().Split(',');
            var address = parts[0];
            if (address.Length < 2)
            {
                return false;
            }

            string talker, type;
            if (address[0] == 'P')
            {
                talker = "P";
                type = address[1..];
            }
            else
            {
                if (address.Length < 5)
                {
                    return false;
                }

                talker = address[..2];
                type = address[2..];
            }

            sentence = new NmeaSentence(talker, type, parts[1..], line);
            return true;
        }

        /// <summary>XOR of all characters between '$' and '*'.</summary>
        public static byte ComputeChecksum(ReadOnlySpan<char> body)
        {
            byte sum = 0;
            foreach (var c in body)
            {
                sum ^= (byte)c;
            }

            return sum;
        }

        /// <summary>Builds a full sentence, adding '$' and the checksum. Useful for commands and tests.</summary>
        public static string Build(string body)
        {
            return $"${body}*{ComputeChecksum(body):X2}";
        }
    }
}
