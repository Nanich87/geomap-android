namespace GeoMap.Core.Gnss.Messages
{
    using System;

    /// <summary>GGA: position, fix quality, satellites used, HDOP, height, age of corrections.</summary>
    /// <param name="Talker">The talker ID, e.g. "GN".</param>
    /// <param name="UtcTime">The UTC time of the position.</param>
    /// <param name="Latitude">The latitude, degrees, south negative.</param>
    /// <param name="Longitude">The longitude, degrees, west negative.</param>
    /// <param name="Quality">The fix quality.</param>
    /// <param name="SatellitesUsed">The number of satellites used.</param>
    /// <param name="Hdop">The horizontal dilution of precision.</param>
    /// <param name="AltitudeMsl">The height above mean sea level (the geoid), metres.</param>
    /// <param name="GeoidSeparation">The geoid height above the ellipsoid, metres.</param>
    /// <param name="DifferentialAge">The age of the corrections, seconds.</param>
    /// <param name="ReferenceStationId">The ID of the correction station.</param>
    public sealed record GgaMessage(
        string Talker,
        TimeOnly? UtcTime,
        double? Latitude,
        double? Longitude,
        FixQuality Quality,
        int? SatellitesUsed,
        double? Hdop,
        double? AltitudeMsl,
        double? GeoidSeparation,
        double? DifferentialAge,
        string? ReferenceStationId) : NmeaMessage(Talker);
}
