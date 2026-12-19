namespace GeoMap.Core.Gnss.Messages
{
    using System;

    /// <summary>RMC: date, speed and course over ground.</summary>
    /// <param name="Talker">The talker ID, e.g. "GN".</param>
    /// <param name="UtcTime">The UTC time.</param>
    /// <param name="UtcDate">The UTC date.</param>
    /// <param name="IsValid">Whether the receiver marks the data valid (status A).</param>
    /// <param name="Latitude">The latitude, degrees, south negative.</param>
    /// <param name="Longitude">The longitude, degrees, west negative.</param>
    /// <param name="SpeedKnots">The speed over ground, knots.</param>
    /// <param name="CourseDegrees">The course over ground, degrees from true north.</param>
    /// <param name="Mode">The mode indicator, e.g. "R" for RTK fixed.</param>
    public sealed record RmcMessage(
        string Talker,
        TimeOnly? UtcTime,
        DateOnly? UtcDate,
        bool IsValid,
        double? Latitude,
        double? Longitude,
        double? SpeedKnots,
        double? CourseDegrees,
        string? Mode) : NmeaMessage(Talker);
}
