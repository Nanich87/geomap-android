namespace GeoMap.Core.Gnss
{
    using System.Globalization;

    /// <summary>A satellite in the sky view.</summary>
    /// <param name="System">The satellite's system.</param>
    /// <param name="Number">The number within the system, as in RINEX: 1 for the first GLONASS slot, 120 and up for SBAS.</param>
    /// <param name="Elevation">The elevation above the horizon, degrees, if known.</param>
    /// <param name="Azimuth">The azimuth from true north, degrees, if known.</param>
    /// <param name="Snr">The strongest of its signals, dB-Hz; null when not tracked.</param>
    /// <param name="IsUsed">Whether the solution uses it; null when the receiver does not say (no GSA).</param>
    public sealed record SkySatellite(GnssSystem System, int Number, int? Elevation, int? Azimuth, int? Snr, bool? IsUsed)
    {
        /// <summary>The short name, e.g. "G05" for GPS or "E12" for Galileo.</summary>
        public string Label
        {
            get
            {
                var letter = System switch
                {
                    GnssSystem.Gps => "G",
                    GnssSystem.Glonass => "R",
                    GnssSystem.Galileo => "E",
                    GnssSystem.BeiDou => "C",
                    GnssSystem.Qzss => "J",
                    GnssSystem.NavIc => "I",
                    GnssSystem.Sbas => "S",
                    _ => "?",
                };
                return letter + Number.ToString("00", CultureInfo.InvariantCulture);
            }
        }
    }
}
