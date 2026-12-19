namespace GeoMap.Core.Gnss
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using GeoMap.Core.Gnss.Messages;

    /// <summary>Decodes the NMEA sentences the app needs. Unknown sentence types return null.</summary>
    public static class NmeaMessageParser
    {
        /// <summary>
        /// The typed message for a sentence GeoMap reads (GGA, RMC, GSA, GSV, GST, HDT); null for any other.
        /// </summary>
        /// <param name="s">The sentence.</param>
        /// <returns>The message, or null.</returns>
        public static NmeaMessage? Parse(NmeaSentence s)
        {
            return s.Type switch
            {
                "GGA" => ParseGga(s),
                "RMC" => ParseRmc(s),
                "GSA" => ParseGsa(s),
                "GSV" => ParseGsv(s),
                "GST" => ParseGst(s),
                "HDT" => new HdtMessage(s.Talker, ParseDouble(s[0])),
                _ => null,
            };
        }

        /// <summary>Null for an empty or blank field.</summary>
        /// <param name="value">The field.</param>
        /// <returns>The field, or null.</returns>
        internal static string? NullIfEmpty(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }

        /// <summary>A number with a dot as decimal separator; null when empty or invalid.</summary>
        /// <param name="value">The field.</param>
        /// <returns>The number, or null.</returns>
        internal static double? ParseDouble(string value)
        {
            return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
        }

        /// <summary>An integer; null when empty or invalid.</summary>
        /// <param name="value">The field.</param>
        /// <returns>The number, or null.</returns>
        internal static int? ParseInt(string value)
        {
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : null;
        }

        /// <summary>ddmm.mmmm + N/S → decimal degrees.</summary>
        /// <param name="value">The latitude field.</param>
        /// <param name="hemisphere">"N" or "S".</param>
        /// <returns>The latitude, south negative, or null.</returns>
        internal static double? ParseLatitude(string value, string hemisphere)
        {
            return ParseDegreesMinutes(value, 2) is double deg ? (hemisphere == "S" ? -deg : deg) : null;
        }

        /// <summary>dddmm.mmmm + E/W → decimal degrees.</summary>
        /// <param name="value">The longitude field.</param>
        /// <param name="hemisphere">"E" or "W".</param>
        /// <returns>The longitude, west negative, or null.</returns>
        internal static double? ParseLongitude(string value, string hemisphere)
        {
            return ParseDegreesMinutes(value, 3) is double deg ? (hemisphere == "W" ? -deg : deg) : null;
        }

        /// <summary>hhmmss(.sss) → time of day.</summary>
        /// <param name="value">The time field.</param>
        /// <returns>The time, or null.</returns>
        internal static TimeOnly? ParseTime(string value)
        {
            if (value.Length < 6)
            {
                return null;
            }

            if (!int.TryParse(value.AsSpan(0, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var h) ||
                !int.TryParse(value.AsSpan(2, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var m) ||
                !double.TryParse(value.AsSpan(4), NumberStyles.Float, CultureInfo.InvariantCulture, out var sec))
            {
                return null;
            }

            if (h > 23 || m > 59 || sec >= 61)
            {
                return null;
            }

            var ticks = TimeSpan.FromHours(h) + TimeSpan.FromMinutes(m) + TimeSpan.FromTicks((long)Math.Round(sec * TimeSpan.TicksPerSecond));
            return ticks < TimeSpan.FromDays(1) ? TimeOnly.FromTimeSpan(ticks) : null;
        }

        /// <summary>ddmmyy → date (years 2000–2099).</summary>
        /// <param name="value">The date field.</param>
        /// <returns>The date, or null.</returns>
        internal static DateOnly? ParseDate(string value)
        {
            if (value.Length != 6 ||
                !int.TryParse(value.AsSpan(0, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var d) ||
                !int.TryParse(value.AsSpan(2, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var mo) ||
                !int.TryParse(value.AsSpan(4, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var y))
            {
                return null;
            }

            try
            {
                return new DateOnly(2000 + y, mo, d);
            }
            catch (ArgumentOutOfRangeException)
            {
                return null;
            }
        }

        /// <summary>
        /// GGA: time, position, fix type, satellites, HDOP, altitude, geoid separation and correction age.
        /// </summary>
        /// <param name="s">A GGA sentence.</param>
        /// <returns>The message.</returns>
        private static GgaMessage ParseGga(NmeaSentence s)
        {
            var qualityValue = ParseInt(s[5]) ?? 0;
            var quality = Enum.IsDefined(typeof(FixQuality), qualityValue) ? (FixQuality)qualityValue : FixQuality.Invalid;

            return new GgaMessage(
                s.Talker,
                ParseTime(s[0]),
                ParseLatitude(s[1], s[2]),
                ParseLongitude(s[3], s[4]),
                quality,
                ParseInt(s[6]),
                ParseDouble(s[7]),
                ParseDouble(s[8]),
                ParseDouble(s[10]),
                ParseDouble(s[12]),
                NullIfEmpty(s[13]));
        }

        /// <summary>RMC: time, date, position, speed and course.</summary>
        /// <param name="s">An RMC sentence.</param>
        /// <returns>The message.</returns>
        private static RmcMessage ParseRmc(NmeaSentence s)
        {
            return new(
            s.Talker,
            ParseTime(s[0]),
            ParseDate(s[8]),
            s[1] == "A",
            ParseLatitude(s[2], s[3]),
            ParseLongitude(s[4], s[5]),
            ParseDouble(s[6]),
            ParseDouble(s[7]),
            NullIfEmpty(s[11]));
        }

        /// <summary>GSA: fix mode, the satellites used and the DOPs.</summary>
        /// <param name="s">A GSA sentence.</param>
        /// <returns>The message.</returns>
        private static GsaMessage ParseGsa(NmeaSentence s)
        {
            var ids = new List<int>(12);
            for (var i = 2; i <= 13; i++)
            {
                if (ParseInt(s[i]) is int id)
                {
                    ids.Add(id);
                }
            }

            return new GsaMessage(
                s.Talker,
                ParseInt(s[1]),
                ids,
                ParseDouble(s[14]),
                ParseDouble(s[15]),
                ParseDouble(s[16]),
                ParseInt(s[17]));
        }

        /// <summary>GSV: one page of satellites in view, with an optional NMEA 4.10 signal id.</summary>
        /// <param name="s">A GSV sentence.</param>
        /// <returns>The message.</returns>
        private static GsvMessage ParseGsv(NmeaSentence s)
        {
            // Fields 0..2 are header; then groups of 4 (id, elevation, azimuth, SNR).
            // NMEA 4.10+ adds a signal id as the last field, which makes the remainder 1.
            var remaining = s.Fields.Count - 3;
            string? signalId = null;
            if (remaining > 0 && remaining % 4 == 1)
            {
                signalId = NullIfEmpty(s.Fields[^1]);
                remaining--;
            }

            var satellites = new List<SatelliteInfo>(4);
            for (var i = 0; i + 4 <= remaining; i += 4)
            {
                var baseIndex = 3 + i;
                if (ParseInt(s[baseIndex]) is int id)
                {
                    satellites.Add(new SatelliteInfo(
                        id,
                        ParseInt(s[baseIndex + 1]),
                        ParseInt(s[baseIndex + 2]),
                        ParseInt(s[baseIndex + 3])));
                }
            }

            return new GsvMessage(
                s.Talker,
                ParseInt(s[0]) ?? 1,
                ParseInt(s[1]) ?? 1,
                ParseInt(s[2]) ?? 0,
                satellites,
                signalId);
        }

        /// <summary>GST: the position error estimates (1 sigma, metres) that give the accuracy.</summary>
        /// <param name="s">A GST sentence.</param>
        /// <returns>The message.</returns>
        private static GstMessage ParseGst(NmeaSentence s)
        {
            return new(
            s.Talker,
            ParseTime(s[0]),
            ParseDouble(s[1]),
            ParseDouble(s[2]),
            ParseDouble(s[3]),
            ParseDouble(s[4]),
            ParseDouble(s[5]),
            ParseDouble(s[6]),
            ParseDouble(s[7]));
        }

        /// <summary>
        /// (d)ddmm.mmmm to decimal degrees; <paramref name="degreeDigits"/> is 2 for latitude and 3 for longitude.
        /// </summary>
        /// <param name="value">The field.</param>
        /// <param name="degreeDigits">The number of digits of the degrees.</param>
        /// <returns>The angle in degrees, or null.</returns>
        private static double? ParseDegreesMinutes(string value, int degreeDigits)
        {
            if (value.Length < degreeDigits + 2)
            {
                return null;
            }

            // Split on the text, not with arithmetic, to keep every digit of the minutes.
            var dot = value.IndexOf('.');
            var minutesStart = (dot < 0 ? value.Length : dot) - 2;
            if (minutesStart < 1)
            {
                return null;
            }

            if (!int.TryParse(value.AsSpan(0, minutesStart), NumberStyles.None, CultureInfo.InvariantCulture, out var degrees))
            {
                return null;
            }

            if (!double.TryParse(value.AsSpan(minutesStart), NumberStyles.Float, CultureInfo.InvariantCulture, out var minutes))
            {
                return null;
            }

            if (minutes is < 0 or >= 60)
            {
                return null;
            }

            return degrees + (minutes / 60.0);
        }
    }
}
