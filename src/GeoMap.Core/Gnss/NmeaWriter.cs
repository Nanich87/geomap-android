namespace GeoMap.Core.Gnss
{
    using System;
    using System.Globalization;

    /// <summary>
    /// Builds GGA and GST sentences from a position given as numbers, for a phone that reports its position and accuracy
    /// but not those sentences.
    /// </summary>
    public static class NmeaWriter
    {
        /// <summary>A GGA with an autonomous fix (quality 1).</summary>
        /// <param name="utc">The time of the position.</param>
        /// <param name="latitude">The latitude, degrees.</param>
        /// <param name="longitude">The longitude, degrees.</param>
        /// <param name="altitude">The height above the geoid, metres; with no geoid model, the ellipsoidal height.</param>
        /// <param name="geoidSeparation">The geoid above the ellipsoid, metres; 0 when the altitude is ellipsoidal.</param>
        /// <param name="satellites">The satellites used, when known.</param>
        /// <returns>The sentence with its checksum.</returns>
        public static string Gga(DateTimeOffset utc, double latitude, double longitude, double? altitude, double? geoidSeparation, int? satellites)
        {
            var body = string.Join(
                ',',
                "GNGGA",
                Time(utc),
                Angle(Math.Abs(latitude), 2),
                latitude < 0 ? "S" : "N",
                Angle(Math.Abs(longitude), 3),
                longitude < 0 ? "W" : "E",
                "1",
                satellites?.ToString("00", CultureInfo.InvariantCulture) ?? string.Empty,
                string.Empty,
                Number(altitude, "0.000"),
                altitude is null ? string.Empty : "M",
                Number(altitude is null ? null : geoidSeparation ?? 0, "0.000"),
                altitude is null ? string.Empty : "M",
                string.Empty,
                string.Empty);
            return NmeaSentence.Build(body);
        }

        /// <summary>
        /// A GST with only the position errors. The horizontal error is split equally between latitude and longitude, so
        /// that their root sum of squares gives it back.
        /// </summary>
        /// <param name="utc">The time of the position.</param>
        /// <param name="horizontal">The horizontal error, metres.</param>
        /// <param name="vertical">The vertical error, metres, when known.</param>
        /// <returns>The sentence with its checksum.</returns>
        public static string Gst(DateTimeOffset utc, double horizontal, double? vertical)
        {
            var sigma = horizontal / Math.Sqrt(2);
            var body = string.Join(
                ',',
                "GNGST",
                Time(utc),
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                Number(sigma, "0.000"),
                Number(sigma, "0.000"),
                Number(vertical, "0.000"));
            return NmeaSentence.Build(body);
        }

        /// <summary>The time as hhmmss.ss.</summary>
        /// <param name="utc">The time.</param>
        /// <returns>The NMEA time field.</returns>
        private static string Time(DateTimeOffset utc)
        {
            return utc.UtcDateTime.ToString("HHmmss.ff", CultureInfo.InvariantCulture);
        }

        /// <summary>An angle as degrees and decimal minutes, e.g. ddmm.mmmmmmm.</summary>
        /// <param name="degrees">The angle, not negative.</param>
        /// <param name="degreeDigits">2 for latitude, 3 for longitude.</param>
        /// <returns>The NMEA angle field.</returns>
        private static string Angle(double degrees, int degreeDigits)
        {
            var whole = Math.Floor(degrees);
            var minutes = (degrees - whole) * 60;
            return whole.ToString(new string('0', degreeDigits), CultureInfo.InvariantCulture) + minutes.ToString("00.0000000", CultureInfo.InvariantCulture);
        }

        /// <summary>A number with the given format, or an empty field.</summary>
        /// <param name="value">The number.</param>
        /// <param name="format">The format.</param>
        /// <returns>The field.</returns>
        private static string Number(double? value, string format)
        {
            return value?.ToString(format, CultureInfo.InvariantCulture) ?? string.Empty;
        }
    }
}
