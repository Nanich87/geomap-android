namespace GeoMap.Core.Ntrip
{
    using System;

    /// <summary>One STR line of a caster's sourcetable: a mountpoint and what it sends.</summary>
    public sealed record SourcetableEntry
    {
        /// <summary>The mountpoint name to connect to.</summary>
        public required string Mountpoint { get; init; }

        /// <summary>The source's description, often the place.</summary>
        public string Identifier { get; init; } = string.Empty;

        /// <summary>The data format, e.g. "RTCM 3.2".</summary>
        public string Format { get; init; } = string.Empty;

        /// <summary>The messages and their rates, e.g. "1005(10),1077(1)".</summary>
        public string FormatDetails { get; init; } = string.Empty;

        /// <summary>The constellations, e.g. "GPS+GLO+GAL+BDS".</summary>
        public string NavSystem { get; init; } = string.Empty;

        /// <summary>The network the station belongs to.</summary>
        public string Network { get; init; } = string.Empty;

        /// <summary>The three-letter country code.</summary>
        public string Country { get; init; } = string.Empty;

        /// <summary>The station's approximate latitude, degrees.</summary>
        public double? Latitude { get; init; }

        /// <summary>The station's approximate longitude, degrees.</summary>
        public double? Longitude { get; init; }

        /// <summary>The caster wants the rover's GGA (network solution).</summary>
        public bool NeedsGga { get; init; }

        /// <summary>
        /// Whether the caster wants the rover's GGA (a network solution such as VRS or the nearest station).
        /// </summary>
        public bool IsNetwork { get; init; }

        /// <summary>Authentication: N none, B basic, D digest.</summary>
        public string Authentication { get; init; } = string.Empty;

        /// <summary>The stream's bit rate, bits per second, when given.</summary>
        public int? Bitrate { get; init; }

        /// <summary>Great-circle distance to a point, kilometres; null without a position.</summary>
        /// <param name="lat">The latitude, degrees.</param>
        /// <param name="lon">The longitude, degrees.</param>
        /// <returns>The distance, or null.</returns>
        public double? DistanceKm(double lat, double lon)
        {
            if (Latitude is not double la || Longitude is not double lo || (la == 0 && lo == 0))
            {
                return null;
            }

            const double r = 6371.0;
            var dLat = Rad(la - lat);
            var dLon = Rad(lo - lon);
            var a = (Math.Sin(dLat / 2) * Math.Sin(dLat / 2)) + (Math.Cos(Rad(lat)) * Math.Cos(Rad(la)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2));
            return 2 * r * Math.Asin(Math.Min(1, Math.Sqrt(a)));
        }

        /// <summary>Degrees to radians.</summary>
        /// <param name="degrees">The angle in degrees.</param>
        /// <returns>The angle in radians.</returns>
        private static double Rad(double degrees)
        {
            return degrees * Math.PI / 180;
        }
    }
}
