namespace GeoMap.Core.Gnss
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// The receiver's state after one epoch, put together from GGA, RMC, GSA, GSV and GST.
    /// Latitude and longitude are in the receiver's datum: with RTK corrections from a network
    /// in ETRS89 (such as BULiPOS) they are ETRS89, i.e. BGS2005.
    /// </summary>
    public sealed record GnssSnapshot
    {
        public static readonly GnssSnapshot Empty = new();

        /// <summary>When the epoch's GGA arrived on the phone.</summary>
        public DateTimeOffset ReceivedAt { get; init; }

        /// <summary>The receiver's UTC time of the epoch (RMC date + GGA time), when both are known.</summary>
        public DateTime? UtcDateTime { get; init; }

        /// <summary>Fix type from GGA (none, autonomous, DGPS, RTK float, RTK fixed…).</summary>
        public FixQuality Quality { get; init; } = FixQuality.Invalid;

        /// <summary>
        /// Latitude in degrees, in the receiver's datum (ETRS89/BGS2005 with an RTK base in Bulgaria).
        /// </summary>
        public double? Latitude { get; init; }

        /// <summary>Longitude in degrees, east positive.</summary>
        public double? Longitude { get; init; }

        /// <summary>Height above mean sea level as the receiver reports it (its own geoid model), metres.</summary>
        public double? AltitudeMsl { get; init; }

        /// <summary>Geoid separation reported by the receiver, metres.</summary>
        public double? GeoidSeparation { get; init; }

        /// <summary>
        /// The geoid model the app put in <see cref="AltitudeMsl"/> and <see cref="GeoidSeparation"/>;
        /// null when they are the receiver's own.
        /// </summary>
        public string? HeightModel { get; init; }

        /// <summary>Ellipsoidal height (MSL + separation), metres.</summary>
        public double? EllipsoidalHeight => AltitudeMsl + GeoidSeparation;

        /// <summary>Satellites used in the solution (GGA).</summary>
        public int? SatellitesUsed { get; init; }

        /// <summary>Satellites in view over all constellations (GSV).</summary>
        public int? SatellitesInView { get; init; }

        /// <summary>The satellites in view with their direction and signal (GSV), and which are used (GSA).</summary>
        public IReadOnlyList<SkySatellite> Satellites { get; init; } = [];

        /// <summary>Horizontal dilution of precision.</summary>
        public double? Hdop { get; init; }

        /// <summary>Position (3D) dilution of precision (GSA).</summary>
        public double? Pdop { get; init; }

        /// <summary>Vertical dilution of precision (GSA).</summary>
        public double? Vdop { get; init; }

        /// <summary>Horizontal accuracy estimate (1 sigma) from GST, metres.</summary>
        public double? HorizontalAccuracy { get; init; }

        /// <summary>Vertical accuracy estimate (1 sigma) from GST, metres.</summary>
        public double? VerticalAccuracy { get; init; }

        /// <summary>Age of differential corrections, seconds.</summary>
        public double? CorrectionAge { get; init; }

        /// <summary>The differential reference station id from GGA, when corrections are used.</summary>
        public string? ReferenceStationId { get; init; }

        /// <summary>Speed over ground from RMC, metres per second.</summary>
        public double? SpeedMetresPerSecond { get; init; }

        /// <summary>Course over ground from RMC, degrees clockwise from true north.</summary>
        public double? CourseDegrees { get; init; }

        /// <summary>Heading from HDT (dual-antenna receivers), degrees clockwise from true north.</summary>
        public double? HeadingDegrees { get; init; }

        /// <summary>Whether there is a usable position: a fix and both coordinates.</summary>
        public bool HasPosition => Quality.HasPosition() && Latitude is not null && Longitude is not null;
    }
}
