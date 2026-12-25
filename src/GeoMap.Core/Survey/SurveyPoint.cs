namespace GeoMap.Core.Survey
{
    using System;
    using GeoMap.Core.Gnss;

    /// <summary>
    /// A measured point as stored in a project.
    /// <see cref="X"/>/<see cref="Y"/> are CCS2005 northing/easting; <see cref="H"/> is the receiver's MSL height
    /// minus the antenna height, i.e. the height of the ground mark.
    /// The raw BGS2005 geographic coordinates are kept too, so a later calibration or geoid model can be applied.
    /// </summary>
    public sealed record SurveyPoint
    {
        /// <summary>The point's id in the project.</summary>
        public long Id { get; init; }

        /// <summary>The point's name, unique in the project.</summary>
        public required string Name { get; init; }

        /// <summary>Optional code (layer in DXF).</summary>
        public string? Code { get; init; }

        /// <summary>Optional free text.</summary>
        public string? Description { get; init; }

        /// <summary>CCS2005 X (north), metres.</summary>
        public double X { get; init; }

        /// <summary>CCS2005 Y (east), metres.</summary>
        public double Y { get; init; }

        /// <summary>Height of the ground point above mean sea level as the receiver reports it, metres.</summary>
        public double? H { get; init; }

        /// <summary>Latitude of the ground point, degrees (ETRS89/BGS2005).</summary>
        public double Latitude { get; init; }

        /// <summary>Longitude of the ground point, degrees.</summary>
        public double Longitude { get; init; }

        /// <summary>Ellipsoidal height of the ground point, metres.</summary>
        public double? EllipsoidalHeight { get; init; }

        /// <summary>Antenna height above the ground point, already subtracted from the heights, metres.</summary>
        public double AntennaHeight { get; init; }

        /// <summary>The worst fix among the averaged epochs.</summary>
        public FixQuality Quality { get; init; }

        /// <summary>Satellites used, at the worst epoch.</summary>
        public int? Satellites { get; init; }

        /// <summary>Mean HDOP over the epochs.</summary>
        public double? Hdop { get; init; }

        /// <summary>Mean PDOP over the epochs.</summary>
        public double? Pdop { get; init; }

        /// <summary>Receiver accuracy estimate (GST, 1 sigma), mean over the epochs, metres.</summary>
        public double? HorizontalAccuracy { get; init; }

        /// <summary>Receiver vertical accuracy estimate (GST, 1 sigma), mean over the epochs, metres.</summary>
        public double? VerticalAccuracy { get; init; }

        /// <summary>Standard deviation of the averaged epochs, metres. Null for a single epoch.</summary>
        public double? StdDevX { get; init; }

        /// <summary>Standard deviation of Y over the averaged epochs, metres.</summary>
        public double? StdDevY { get; init; }

        /// <summary>Standard deviation of the height over the averaged epochs, metres.</summary>
        public double? StdDevH { get; init; }

        /// <summary>Number of averaged epochs.</summary>
        public int Epochs { get; init; }

        /// <summary>When the first epoch was received.</summary>
        public DateTimeOffset StartedAt { get; init; }

        /// <summary>When the last epoch was received.</summary>
        public DateTimeOffset EndedAt { get; init; }

        /// <summary>The receiver's name.</summary>
        public string? Receiver { get; init; }

        /// <summary>The corrections used; null without any, or for points measured before they were kept.</summary>
        public CorrectionInfo? Corrections { get; init; }
    }
}
