namespace GeoMap.Core.Ntrip
{
    using System;
    using GeoMap.Core.Resources;

    /// <summary>RTCM 3 framing (preamble, length, CRC-24Q) and the station messages 1005/1006.</summary>
    public static class Rtcm3
    {
        private const double A = 6378137.0;
        private const double F = 1 / 298.257222101; // GRS80
        private const double E2 = F * (2 - F);

        /// <summary>ECEF (m) → latitude, longitude (degrees) and ellipsoidal height (m), GRS80. Bowring, iterated.</summary>
        /// <param name="x">The ECEF X, metres.</param>
        /// <param name="y">The ECEF Y, metres.</param>
        /// <param name="z">The ECEF Z, metres.</param>
        /// <returns>The latitude and longitude (degrees) and the ellipsoidal height (metres).</returns>
        public static (double Latitude, double Longitude, double Height) EcefToGeodetic(double x, double y, double z)
        {
            var lon = Math.Atan2(y, x);
            var p = Math.Sqrt((x * x) + (y * y));
            var lat = Math.Atan2(z, p * (1 - E2));
            double h = 0;
            for (var i = 0; i < 8; i++)
            {
                var s = Math.Sin(lat);
                var n = A / Math.Sqrt(1 - (E2 * s * s));
                h = (p / Math.Cos(lat)) - n;
                lat = Math.Atan2(z, p * (1 - (E2 * n / (n + h))));
            }

            return (lat * 180 / Math.PI, lon * 180 / Math.PI, h);
        }

        /// <summary>GRS80 latitude, longitude (degrees) and ellipsoidal height (m) to ECEF X, Y, Z (m).</summary>
        /// <param name="latitude">The latitude, degrees.</param>
        /// <param name="longitude">The longitude, degrees.</param>
        /// <param name="height">The ellipsoidal height, metres.</param>
        /// <returns>The ECEF X, Y and Z, metres.</returns>
        public static (double X, double Y, double Z) GeodeticToEcef(double latitude, double longitude, double height)
        {
            var la = latitude * Math.PI / 180;
            var lo = longitude * Math.PI / 180;
            var n = A / Math.Sqrt(1 - (E2 * Math.Sin(la) * Math.Sin(la)));
            return ((n + height) * Math.Cos(la) * Math.Cos(lo), (n + height) * Math.Cos(la) * Math.Sin(lo), ((n * (1 - E2)) + height) * Math.Sin(la));
        }

        /// <summary>Human name of the common RTCM 3 messages.</summary>
        /// <param name="type">The message type, e.g. 1077.</param>
        /// <returns>The name in Bulgarian, e.g. "ГЛОНАСС (стар)"; empty for an unknown type.</returns>
        public static string Describe(int type)
        {
            return type switch
            {
                1005 or 1006 => CoreStrings.RtcmBase,
                1007 or 1008 or 1033 => CoreStrings.RtcmAntenna,
                1019 => CoreStrings.RtcmGpsEphemeris,
                1020 => CoreStrings.RtcmGlonassEphemeris,
                1042 => CoreStrings.RtcmBeidouEphemeris,
                1045 or 1046 => CoreStrings.RtcmGalileoEphemeris,
                1230 => CoreStrings.RtcmGlonassBiases,
                >= 1071 and <= 1077 => "GPS",
                >= 1081 and <= 1087 => CoreStrings.Glonass,
                >= 1091 and <= 1097 => "Galileo",
                >= 1111 and <= 1117 => "QZSS",
                >= 1121 and <= 1127 => "BeiDou",
                >= 1001 and <= 1004 => CoreStrings.RtcmGpsLegacy,
                >= 1009 and <= 1012 => CoreStrings.RtcmGlonassLegacy,
                _ => string.Empty,
            };
        }
    }
}
