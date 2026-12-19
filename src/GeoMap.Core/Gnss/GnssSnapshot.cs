namespace GeoMap.Core.Gnss;

/// <summary>
/// The receiver's state after one epoch, put together from GGA, RMC, GSA, GSV and GST.
/// Latitude and longitude are in the receiver's datum: with RTK corrections from a network
/// in ETRS89 (such as BULiPOS) they are ETRS89, i.e. BGS2005.
/// </summary>
public sealed record GnssSnapshot
{
    public static readonly GnssSnapshot Empty = new();

    public DateTimeOffset ReceivedAt { get; init; }
    public DateTime? UtcDateTime { get; init; }

    public FixQuality Quality { get; init; } = FixQuality.Invalid;
    public double? Latitude { get; init; }
    public double? Longitude { get; init; }

    /// <summary>Height above mean sea level as the receiver reports it (its own geoid model), metres.</summary>
    public double? AltitudeMsl { get; init; }

    /// <summary>Geoid separation reported by the receiver, metres.</summary>
    public double? GeoidSeparation { get; init; }

    /// <summary>Ellipsoidal height (MSL + separation), metres.</summary>
    public double? EllipsoidalHeight => AltitudeMsl + GeoidSeparation;

    public int? SatellitesUsed { get; init; }
    public int? SatellitesInView { get; init; }
    public double? Hdop { get; init; }
    public double? Pdop { get; init; }
    public double? Vdop { get; init; }

    /// <summary>Horizontal accuracy estimate (1 sigma) from GST, metres.</summary>
    public double? HorizontalAccuracy { get; init; }

    /// <summary>Vertical accuracy estimate (1 sigma) from GST, metres.</summary>
    public double? VerticalAccuracy { get; init; }

    /// <summary>Age of differential corrections, seconds.</summary>
    public double? CorrectionAge { get; init; }
    public string? ReferenceStationId { get; init; }

    public double? SpeedMetresPerSecond { get; init; }
    public double? CourseDegrees { get; init; }
    public double? HeadingDegrees { get; init; }

    public bool HasPosition => Quality.HasPosition() && Latitude is not null && Longitude is not null;
}
