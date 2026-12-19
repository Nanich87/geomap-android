namespace GeoMap.Core.Gnss.Messages
{
    using System.Collections.Generic;

    /// <summary>GSA: fix type (2D/3D), satellites used, DOP values.</summary>
    /// <param name="Talker">The talker ID, e.g. "GN".</param>
    /// <param name="FixType">1 no fix, 2 for 2D, 3 for 3D.</param>
    /// <param name="SatelliteIds">The IDs of the satellites used.</param>
    /// <param name="Pdop">The position dilution of precision.</param>
    /// <param name="Hdop">The horizontal dilution of precision.</param>
    /// <param name="Vdop">The vertical dilution of precision.</param>
    /// <param name="SystemId">The GNSS system (NMEA 4.10), e.g. 1 for GPS.</param>
    public sealed record GsaMessage(
        string Talker,
        int? FixType,
        IReadOnlyList<int> SatelliteIds,
        double? Pdop,
        double? Hdop,
        double? Vdop,
        int? SystemId) : NmeaMessage(Talker);
}
