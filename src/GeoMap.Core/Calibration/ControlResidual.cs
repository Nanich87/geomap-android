namespace GeoMap.Core.Calibration
{
    using System;

    /// <summary>
    /// How well one control point fits: local minus transformed, metres, and whether it is above the limits.
    /// </summary>
    /// <param name="Id">The control point's ID.</param>
    /// <param name="Name">The control point's name.</param>
    /// <param name="Dx">The residual in X, metres; null when the point has no local X.</param>
    /// <param name="Dy">The residual in Y, metres; null when the point has no local Y.</param>
    /// <param name="Dh">The residual in height, metres; null when the point has no local height.</param>
    /// <param name="HorizontalUsed">Whether the point took part in the horizontal fit.</param>
    /// <param name="VerticalUsed">Whether the point took part in the vertical fit.</param>
    /// <param name="HorizontalExceeded">Whether the horizontal residual is above the tolerance.</param>
    /// <param name="VerticalExceeded">Whether the vertical residual is above the tolerance.</param>
    public sealed record ControlResidual(
        long Id,
        string Name,
        double? Dx,
        double? Dy,
        double? Dh,
        bool HorizontalUsed,
        bool VerticalUsed,
        bool HorizontalExceeded,
        bool VerticalExceeded)
    {
        /// <summary>Length of the horizontal residual, metres.</summary>
        public double? HorizontalLength => Dx is double x && Dy is double y ? Math.Sqrt((x * x) + (y * y)) : null;
    }
}
