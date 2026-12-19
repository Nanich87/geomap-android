using GeoMap.Core.Gnss;

namespace GeoMap.Core.Survey;

/// <summary>
/// A measured point as stored in a project.
/// <see cref="X"/>/<see cref="Y"/> are CCS2005 northing/easting; <see cref="H"/> is the receiver's MSL height
/// minus the antenna height, i.e. the height of the ground mark.
/// The raw BGS2005 geographic coordinates are kept too, so a later calibration or geoid model can be applied.
/// </summary>
public sealed record SurveyPoint
{
    public long Id { get; init; }
    public required string Name { get; init; }
    public string? Code { get; init; }
    public string? Description { get; init; }

    public double X { get; init; }
    public double Y { get; init; }
    public double? H { get; init; }

    public double Latitude { get; init; }
    public double Longitude { get; init; }
    public double? EllipsoidalHeight { get; init; }
    public double AntennaHeight { get; init; }

    /// <summary>The worst fix among the averaged epochs.</summary>
    public FixQuality Quality { get; init; }
    public int? Satellites { get; init; }
    public double? Hdop { get; init; }
    public double? Pdop { get; init; }

    /// <summary>Receiver accuracy estimate (GST, 1 sigma), mean over the epochs, metres.</summary>
    public double? HorizontalAccuracy { get; init; }
    public double? VerticalAccuracy { get; init; }

    /// <summary>Standard deviation of the averaged epochs, metres. Null for a single epoch.</summary>
    public double? StdDevX { get; init; }
    public double? StdDevY { get; init; }
    public double? StdDevH { get; init; }

    public int Epochs { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset EndedAt { get; init; }
    public string? Receiver { get; init; }
}
