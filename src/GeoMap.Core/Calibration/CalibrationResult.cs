namespace GeoMap.Core.Calibration
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// A computed site calibration: grid (CCS2005 + ellipsoidal height) → local system.
    /// Residuals are known minus transformed (target − f(source)).
    /// </summary>
    public sealed class CalibrationResult
    {
        // Horizontal: local = T + M · (source − sourceCentroid), M = [[m11, m12], [m21, m22]]
        private readonly double sx0, sy0, tx0, ty0, m11, m12, m21, m22;

        // Vertical: localH = sourceH + c0 + c1 · (x − vx0) + c2 · (y − vy0)
        private readonly double vx0, vy0, c0, c1, c2;

        /// <summary>
        /// Creates a result from the fitted parameters; only <see cref="SiteCalibration.Compute"/> does.
        /// </summary>
        /// <param name="horizontal">The horizontal method used.</param>
        /// <param name="horizontalPoints">How many points took part in the horizontal fit.</param>
        /// <param name="h">The horizontal parameters: the source and target centroids and the 2×2 matrix applied to the reduced coordinates.</param>
        /// <param name="vertical">The vertical method used.</param>
        /// <param name="verticalPoints">How many points took part in the vertical fit.</param>
        /// <param name="v">The vertical parameters: the reduction origin, the shift and the two slopes.</param>
        internal CalibrationResult(
            HorizontalMethod horizontal,
            int horizontalPoints,
            (double sx0, double sy0, double tx0, double ty0, double m11, double m12, double m21, double m22) h,
            VerticalMethod vertical,
            int verticalPoints,
            (double vx0, double vy0, double c0, double c1, double c2) v)
        {
            Horizontal = horizontal;
            HorizontalPoints = horizontalPoints;
            (sx0, sy0, tx0, ty0, m11, m12, m21, m22) = h;
            Vertical = vertical;
            VerticalPoints = verticalPoints;
            (vx0, vy0, c0, c1, c2) = v;
        }

        /// <summary>The method actually used (Auto resolved). None if there were not enough points.</summary>
        public HorizontalMethod Horizontal { get; }

        /// <summary>Number of points in the horizontal fit.</summary>
        public int HorizontalPoints { get; }

        /// <summary>The vertical method used.</summary>
        public VerticalMethod Vertical { get; }

        /// <summary>Number of points in the height fit.</summary>
        public int VerticalPoints { get; }

        /// <summary>Whether positions are transformed.</summary>
        public bool HasHorizontal => Horizontal != HorizontalMethod.None;

        /// <summary>Whether heights are transformed.</summary>
        public bool HasVertical => Vertical != VerticalMethod.None;

        /// <summary>Helmert scale (1 = no scale). For affine: mean of the two axis scales.</summary>
        public double Scale => Horizontal == HorizontalMethod.Affine
            ? (Math.Sqrt((m11 * m11) + (m21 * m21)) + Math.Sqrt((m12 * m12) + (m22 * m22))) / 2
            : Math.Sqrt((m11 * m11) + (m21 * m21));

        /// <summary>The scale as parts per million away from 1.</summary>
        public double ScalePpm => (Scale - 1) * 1e6;

        /// <summary>
        /// Rotation in radians, positive clockwise as seen on the map (from X/north towards Y/east), the geodetic convention.
        /// For affine: rotation of the X axis.
        /// </summary>
        public double Rotation => Math.Atan2(m21, m11);

        /// <summary>Local coordinates of the source origin (0, 0) — the classic "translation" parameters.</summary>
        public (double X, double Y) Translation =>
            (tx0 - ((m11 * sx0) + (m12 * sy0)), ty0 - ((m21 * sx0) + (m22 * sy0)));

        /// <summary>Vertical shift at the vertical centroid, metres.</summary>
        public double HeightShift => c0;

        /// <summary>Plane slopes along X (north) and Y (east), ppm (mm per km).</summary>
        public (double X, double Y) SlopePpm => (c1 * 1e6, c2 * 1e6);

        /// <summary>Standard deviation of unit weight, metres. Null when there is no redundancy (no check).</summary>
        public double? HorizontalSigma { get; internal init; }

        /// <summary>Standard deviation of unit weight of the height fit, metres; null without redundancy.</summary>
        public double? VerticalSigma { get; internal init; }

        /// <summary>The fit of every control point that took part.</summary>
        public IReadOnlyList<ControlResidual> Residuals { get; internal init; } = [];

        /// <summary>
        /// What the user should check (too few points, large residuals, unusual scale…), in Bulgarian.
        /// </summary>
        public IReadOnlyList<string> Warnings { get; internal init; } = [];

        /// <summary>CCS2005 X/Y → local X/Y. Unchanged if there is no horizontal calibration.</summary>
        /// <param name="x">The CCS2005 X (northing), metres.</param>
        /// <param name="y">The CCS2005 Y (easting), metres.</param>
        /// <returns>The local X and Y.</returns>
        public (double X, double Y) TransformHorizontal(double x, double y)
        {
            if (!HasHorizontal)
            {
                return (x, y);
            }

            var dx = x - sx0;
            var dy = y - sy0;
            return (tx0 + (m11 * dx) + (m12 * dy), ty0 + (m21 * dx) + (m22 * dy));
        }

        /// <summary>Ellipsoidal height at grid position (x, y) → local height. Null if there is no vertical calibration.</summary>
        /// <param name="x">The CCS2005 X of the point, for the slopes.</param>
        /// <param name="y">The CCS2005 Y of the point, for the slopes.</param>
        /// <param name="h">The ellipsoidal height, metres.</param>
        /// <returns>The local height, or null without a vertical calibration.</returns>
        public double? TransformHeight(double x, double y, double h)
        {
            return HasVertical ? h + c0 + (c1 * (x - vx0)) + (c2 * (y - vy0)) : null;
        }

        /// <summary>Local X/Y → CCS2005 X/Y (inverse of <see cref="TransformHorizontal"/>).</summary>
        /// <param name="localX">The local X.</param>
        /// <param name="localY">The local Y.</param>
        /// <returns>The CCS2005 X and Y.</returns>
        public (double X, double Y) InverseHorizontal(double localX, double localY)
        {
            if (!HasHorizontal)
            {
                return (localX, localY);
            }

            var det = (m11 * m22) - (m12 * m21);
            var dx = localX - tx0;
            var dy = localY - ty0;
            return (sx0 + (((m22 * dx) - (m12 * dy)) / det), sy0 + (((-m21 * dx) + (m11 * dy)) / det));
        }

        /// <summary>Local height at grid position (x, y) → ellipsoidal height (inverse of <see cref="TransformHeight"/>).</summary>
        /// <param name="x">The CCS2005 X of the point, for the slopes.</param>
        /// <param name="y">The CCS2005 Y of the point, for the slopes.</param>
        /// <param name="localH">The local height.</param>
        /// <returns>The ellipsoidal height, or null without a vertical calibration.</returns>
        public double? InverseHeight(double x, double y, double localH)
        {
            return HasVertical ? localH - (c0 + (c1 * (x - vx0)) + (c2 * (y - vy0))) : null;
        }
    }
}
