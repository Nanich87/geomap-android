namespace GeoMap.Core.Gnss.Messages
{
    using System.Collections.Generic;

    /// <summary>GSV: satellites in view. A full set is split over several sentences.</summary>
    /// <param name="Talker">The talker ID, which names the system, e.g. "GP" or "GL".</param>
    /// <param name="TotalMessages">How many GSV sentences make up the list.</param>
    /// <param name="MessageNumber">This sentence's number, from 1.</param>
    /// <param name="SatellitesInView">The satellites in view of this system.</param>
    /// <param name="Satellites">The satellites in this sentence (at most four).</param>
    /// <param name="SignalId">The signal (NMEA 4.10), e.g. "1" for L1 C/A; null in older receivers.</param>
    public sealed record GsvMessage(
        string Talker,
        int TotalMessages,
        int MessageNumber,
        int SatellitesInView,
        IReadOnlyList<SatelliteInfo> Satellites,
        string? SignalId) : NmeaMessage(Talker);
}
