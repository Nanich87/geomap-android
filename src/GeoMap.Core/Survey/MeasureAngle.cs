namespace GeoMap.Core.Survey
{
    /// <summary>The angle at B from A to C: <see cref="Clockwise"/> is the horizontal angle a total station reads
    /// (backsight A, foresight C); <see cref="Interior"/> is the smaller of the two, 0–180°.</summary>
    /// <param name="Clockwise">The clockwise angle from A to C, degrees, 0–360.</param>
    /// <param name="Interior">The smaller angle between the arms, degrees, 0–180.</param>
    public sealed record MeasureAngle(double Clockwise, double Interior);
}
