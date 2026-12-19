using System;
using System.Collections.Generic;

namespace GeoMap.Core.Gnss.Messages
{
    /// <summary>A decoded NMEA message.</summary>
    public abstract record NmeaMessage(string Talker);

    /// <summary>GGA: position, fix quality, satellites used, HDOP, height, age of corrections.</summary>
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

    /// <summary>RMC: date, speed and course over ground.</summary>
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

    /// <summary>GSA: fix type (2D/3D), satellites used, DOP values.</summary>
    public sealed record GsaMessage(
        string Talker,
        int? FixType,
        IReadOnlyList<int> SatelliteIds,
        double? Pdop,
        double? Hdop,
        double? Vdop,
        int? SystemId) : NmeaMessage(Talker);

    /// <summary>One satellite reported in a GSV sentence.</summary>
    public sealed record SatelliteInfo(int Id, int? ElevationDegrees, int? AzimuthDegrees, int? Snr);

    /// <summary>GSV: satellites in view. A full set is split over several sentences.</summary>
    public sealed record GsvMessage(
        string Talker,
        int TotalMessages,
        int MessageNumber,
        int SatellitesInView,
        IReadOnlyList<SatelliteInfo> Satellites,
        string? SignalId) : NmeaMessage(Talker);

    /// <summary>GST: pseudorange error statistics, i.e. the receiver's accuracy estimate (1 sigma, metres).</summary>
    public sealed record GstMessage(
        string Talker,
        TimeOnly? UtcTime,
        double? RmsResidual,
        double? SemiMajorSigma,
        double? SemiMinorSigma,
        double? SemiMajorOrientation,
        double? LatitudeSigma,
        double? LongitudeSigma,
        double? AltitudeSigma) : NmeaMessage(Talker);

    /// <summary>HDT: true heading, e.g. from a dual-antenna Unicore UM982.</summary>
    public sealed record HdtMessage(string Talker, double? HeadingDegrees) : NmeaMessage(Talker);
}
