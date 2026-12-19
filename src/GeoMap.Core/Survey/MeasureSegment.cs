namespace GeoMap.Core.Survey
{
    /// <summary>
    /// One measured segment: horizontal distance (m), azimuth (degrees), height difference, slope distance and grade
    /// (%).
    /// </summary>
    /// <param name="Distance">The horizontal distance, metres.</param>
    /// <param name="AzimuthDegrees">The grid bearing, degrees.</param>
    /// <param name="DeltaH">The height difference, metres, when both heights are known.</param>
    /// <param name="SlopeDistance">The slope distance, metres, when both heights are known.</param>
    /// <param name="GradePercent">The grade, percent, when both heights are known.</param>
    public sealed record MeasureSegment(double Distance, double AzimuthDegrees, double? DeltaH, double? SlopeDistance, double? GradePercent);
}
