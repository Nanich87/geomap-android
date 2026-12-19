using System;
using System.Collections.Generic;
using System.Linq;

namespace GeoMap.Core.Calibration
{
    /// <summary>How the grid coordinates are fitted to the local ones.</summary>
    public enum HorizontalMethod
    {
        /// <summary>1 point: translation; 2 or more: Helmert.</summary>
        Auto,
        None,
        Translation,
        /// <summary>2D similarity: translation, rotation, one scale (4 parameters).</summary>
        Helmert,
        /// <summary>2D affine (6 parameters). Needs 3 points; use for distorted old networks.</summary>
        Affine,
    }

    /// <summary>How the measured heights are fitted to the local ones.</summary>
    public enum VerticalMethod
    {
        /// <summary>1–2 points: constant shift; 3 or more: inclined plane.</summary>
        Auto,
        None,
        Shift,
        /// <summary>Shift plus slopes along X and Y (3 parameters).</summary>
        InclinedPlane,
    }

    /// <summary>Computes a site calibration from control points by least squares.</summary>
    public static class SiteCalibration
    {
        /// <summary>Fits the chosen transformations to the control points and reports residuals and warnings.</summary>
        public static CalibrationResult Compute(IReadOnlyList<ControlPoint> points, CalibrationOptions? options = null)
        {
            options ??= new CalibrationOptions();
            var warnings = new List<string>();

            var hp = points.Where(p => p.CanUseHorizontal).ToList();
            var vp = points.Where(p => p.CanUseVertical).ToList();

            var hMethod = ResolveHorizontal(options.Horizontal, hp.Count, warnings);
            var vMethod = ResolveVertical(options.Vertical, vp.Count, warnings);

            var h = SolveHorizontal(hMethod, hp);
            var v = SolveVertical(vMethod, vp);

            var temp = new CalibrationResult(hMethod, hp.Count, h, vMethod, vp.Count, v);

            // Residuals for every point with known values, used or not (unused ones are a useful check).
            var residuals = new List<ControlResidual>();
            double sumH = 0, sumV = 0;
            foreach (var p in points)
            {
                double? dx = null, dy = null, dh = null;
                if (temp.HasHorizontal && p.TargetX is { } tx && p.TargetY is { } ty)
                {
                    var (lx, ly) = temp.TransformHorizontal(p.SourceX, p.SourceY);
                    dx = tx - lx;
                    dy = ty - ly;
                    if (p.CanUseHorizontal)
                    {
                        sumH += dx.Value * dx.Value + dy.Value * dy.Value;
                    }
                }

                if (temp.HasVertical && p.TargetH is { } th && p.SourceH is { } sh)
                {
                    dh = th - temp.TransformHeight(p.SourceX, p.SourceY, sh)!.Value;
                    if (p.CanUseVertical)
                    {
                        sumV += dh.Value * dh.Value;
                    }
                }

                var hl = dx is { } a && dy is { } b ? Math.Sqrt(a * a + b * b) : 0;
                residuals.Add(new ControlResidual(
                    p.Id, p.Name, dx, dy, dh,
                    p.CanUseHorizontal && temp.HasHorizontal,
                    p.CanUseVertical && temp.HasVertical,
                    hl > options.HorizontalTolerance,
                    dh is { } d && Math.Abs(d) > options.VerticalTolerance));
            }

            var hRedundancy = 2 * hp.Count - HorizontalUnknowns(hMethod);
            var vRedundancy = vp.Count - VerticalUnknowns(vMethod);
            double? hSigma = temp.HasHorizontal && hRedundancy > 0 ? Math.Sqrt(sumH / hRedundancy) : null;
            double? vSigma = temp.HasVertical && vRedundancy > 0 ? Math.Sqrt(sumV / vRedundancy) : null;

            if (temp.HasHorizontal && hRedundancy <= 0)
            {
                warnings.Add("Хоризонтално: няма излишни точки, затова няма контрол на калибрацията.");
            }

            if (temp.HasVertical && vRedundancy <= 0)
            {
                warnings.Add("Вертикално: няма излишни точки, затова няма контрол на калибрацията.");
            }

            if (hMethod is HorizontalMethod.Helmert or HorizontalMethod.Affine && Math.Abs(temp.ScalePpm) > options.ScaleWarningPpm)
            {
                warnings.Add($"Мащабът е {temp.ScalePpm:+0;-0} ppm. Проверете точките и координатната система.");
            }

            if (vMethod == VerticalMethod.InclinedPlane)
            {
                var (sx, sy) = temp.SlopePpm;
                if (Math.Sqrt(sx * sx + sy * sy) > options.SlopeWarningPpm)
                {
                    warnings.Add($"Наклонът на равнината е голям ({Math.Sqrt(sx * sx + sy * sy):0} ppm). Проверете височините.");
                }
            }

            foreach (var r in residuals.Where(r => r.HorizontalUsed && r.HorizontalExceeded))
            {
                warnings.Add($"Точка {r.Name}: хоризонтално отклонение {r.HorizontalLength * 100:0.0} cm.");
            }

            foreach (var r in residuals.Where(r => r.VerticalUsed && r.VerticalExceeded))
            {
                warnings.Add($"Точка {r.Name}: вертикално отклонение {r.Dh * 100:+0.0;-0.0} cm.");
            }

            return new CalibrationResult(hMethod, hp.Count, h, vMethod, vp.Count, v)
            {
                HorizontalSigma = hSigma,
                VerticalSigma = vSigma,
                Residuals = residuals,
                Warnings = warnings,
            };
        }

        /// <summary>
        /// The horizontal method actually used for <paramref name="n"/> points (Auto resolved, too few points
        /// downgraded with a warning).
        /// </summary>
        private static HorizontalMethod ResolveHorizontal(HorizontalMethod m, int n, List<string> warnings)
        {
            var resolved = m switch
            {
                HorizontalMethod.Auto => n switch { 0 => HorizontalMethod.None, 1 => HorizontalMethod.Translation, _ => HorizontalMethod.Helmert },
                _ => m,
            };
            var needed = resolved switch
            {
                HorizontalMethod.Translation => 1,
                HorizontalMethod.Helmert => 2,
                HorizontalMethod.Affine => 3,
                _ => 0,
            };
            if (n < needed)
            {
                warnings.Add($"Хоризонтално: нужни са поне {needed} точки, има {n}.");
                return HorizontalMethod.None;
            }

            return resolved;
        }

        /// <summary>
        /// The vertical method actually used for <paramref name="n"/> points (Auto resolved, too few points downgraded
        /// with a warning).
        /// </summary>
        private static VerticalMethod ResolveVertical(VerticalMethod m, int n, List<string> warnings)
        {
            var resolved = m switch
            {
                VerticalMethod.Auto => n switch { 0 => VerticalMethod.None, < 3 => VerticalMethod.Shift, _ => VerticalMethod.InclinedPlane },
                _ => m,
            };
            var needed = resolved switch
            {
                VerticalMethod.Shift => 1,
                VerticalMethod.InclinedPlane => 3,
                _ => 0,
            };
            if (n < needed)
            {
                warnings.Add($"Вертикално: нужни са поне {needed} точки, има {n}.");
                return VerticalMethod.None;
            }

            return resolved;
        }

        /// <summary>Number of unknowns of a horizontal method (points need twice as many coordinates).</summary>
        private static int HorizontalUnknowns(HorizontalMethod m)
        {
            return m switch
            {
                HorizontalMethod.Translation => 2,
                HorizontalMethod.Helmert => 4,
                HorizontalMethod.Affine => 6,
                _ => 0,
            };
        }

        /// <summary>Number of unknowns of a vertical method.</summary>
        private static int VerticalUnknowns(VerticalMethod m)
        {
            return m switch
            {
                VerticalMethod.Shift => 1,
                VerticalMethod.InclinedPlane => 3,
                _ => 0,
            };
        }

        /// <summary>
        /// Works on coordinates reduced to the centroids, which keeps the normal equations well conditioned
        /// (CCS2005 values are in the millions) and makes the translation exactly the centroid difference.
        /// </summary>
        private static (double, double, double, double, double, double, double, double) SolveHorizontal(HorizontalMethod m, List<ControlPoint> pts)
        {
            if (m == HorizontalMethod.None || pts.Count == 0)
            {
                return (0, 0, 0, 0, 1, 0, 0, 1);
            }

            var sx0 = pts.Average(p => p.SourceX);
            var sy0 = pts.Average(p => p.SourceY);
            var tx0 = pts.Average(p => p.TargetX!.Value);
            var ty0 = pts.Average(p => p.TargetY!.Value);

            switch (m)
            {
                case HorizontalMethod.Translation:
                    return (sx0, sy0, tx0, ty0, 1, 0, 0, 1);

                case HorizontalMethod.Helmert:
                {
                    // X' = a·x − b·y,  Y' = b·x + a·y  (centred). Closed-form least squares.
                    double sxx = 0, num_a = 0, num_b = 0;
                    foreach (var p in pts)
                    {
                        var x = p.SourceX - sx0;
                        var y = p.SourceY - sy0;
                        var X = p.TargetX!.Value - tx0;
                        var Y = p.TargetY!.Value - ty0;
                        sxx += x * x + y * y;
                        num_a += x * X + y * Y;
                        num_b += x * Y - y * X;
                    }

                    if (sxx < 1e-6)
                    {
                        throw new CalibrationException("Контролните точки съвпадат: нужни са точки на разстояние една от друга.");
                    }

                    var a = num_a / sxx;
                    var b = num_b / sxx;
                    return (sx0, sy0, tx0, ty0, a, -b, b, a);
                }

                case HorizontalMethod.Affine:
                {
                    // X' = m11·x + m12·y,  Y' = m21·x + m22·y  (centred): two 2×2 normal equation systems.
                    double sxx = 0, sxy = 0, syy = 0, sxX = 0, syX = 0, sxY = 0, syY = 0;
                    foreach (var p in pts)
                    {
                        var x = p.SourceX - sx0;
                        var y = p.SourceY - sy0;
                        var X = p.TargetX!.Value - tx0;
                        var Y = p.TargetY!.Value - ty0;
                        sxx += x * x;
                        sxy += x * y;
                        syy += y * y;
                        sxX += x * X;
                        syX += y * X;
                        sxY += x * Y;
                        syY += y * Y;
                    }

                    var det = sxx * syy - sxy * sxy;
                    if (Math.Abs(det) < 1e-9 * (sxx * syy + 1))
                    {
                        throw new CalibrationException("Точките за афинната трансформация са на една линия.");
                    }

                    var m11 = (sxX * syy - syX * sxy) / det;
                    var m12 = (syX * sxx - sxX * sxy) / det;
                    var m21 = (sxY * syy - syY * sxy) / det;
                    var m22 = (syY * sxx - sxY * sxy) / det;
                    return (sx0, sy0, tx0, ty0, m11, m12, m21, m22);
                }

                default:
                    return (0, 0, 0, 0, 1, 0, 0, 1);
            }
        }

        /// <summary>
        /// Least-squares height fit: the reduction origin (x0, y0) and the shift and slopes c0, c1, c2.
        /// </summary>
        private static (double, double, double, double, double) SolveVertical(VerticalMethod m, List<ControlPoint> pts)
        {
            if (m == VerticalMethod.None || pts.Count == 0)
            {
                return (0, 0, 0, 0, 0);
            }

            var x0 = pts.Average(p => p.SourceX);
            var y0 = pts.Average(p => p.SourceY);
            var d0 = pts.Average(p => p.TargetH!.Value - p.SourceH!.Value);

            if (m == VerticalMethod.Shift)
            {
                return (x0, y0, d0, 0, 0);
            }

            // dH − d0 = c1·x + c2·y  (centred): 2×2 normal equations.
            double sxx = 0, sxy = 0, syy = 0, sxd = 0, syd = 0;
            foreach (var p in pts)
            {
                var x = p.SourceX - x0;
                var y = p.SourceY - y0;
                var d = p.TargetH!.Value - p.SourceH!.Value - d0;
                sxx += x * x;
                sxy += x * y;
                syy += y * y;
                sxd += x * d;
                syd += y * d;
            }

            var det = sxx * syy - sxy * sxy;
            if (Math.Abs(det) < 1e-9 * (sxx * syy + 1))
            {
                throw new CalibrationException("Реперите за наклонената равнина са на една линия.");
            }

            var c1 = (sxd * syy - syd * sxy) / det;
            var c2 = (syd * sxx - sxd * sxy) / det;
            return (x0, y0, d0, c1, c2);
        }
    }

    /// <summary>
    /// One control point: where GNSS measured it (source, CCS2005 and ellipsoidal height) and its known
    /// coordinates in the local system (target). Known values may be missing, e.g. a benchmark with height only.
    /// </summary>
    public sealed record ControlPoint
    {
        /// <summary>The point's id in the project.</summary>
        public long Id { get; init; }

        /// <summary>The point's name.</summary>
        public required string Name { get; init; }

        /// <summary>Measured CCS2005 X (north), metres.</summary>
        public double SourceX { get; init; }

        /// <summary>Measured CCS2005 Y (east), metres.</summary>
        public double SourceY { get; init; }

        /// <summary>Measured height (ellipsoidal or the receiver's), metres.</summary>
        public double? SourceH { get; init; }

        /// <summary>Known local X (north), metres; null when only the height is known.</summary>
        public double? TargetX { get; init; }

        /// <summary>Known local Y (east), metres.</summary>
        public double? TargetY { get; init; }

        /// <summary>Known local height, metres; null when only the position is known.</summary>
        public double? TargetH { get; init; }

        /// <summary>Whether the user includes the point in the horizontal fit.</summary>
        public bool UseHorizontal { get; init; } = true;

        /// <summary>Whether the user includes the point in the height fit.</summary>
        public bool UseVertical { get; init; } = true;

        /// <summary>Whether the point takes part in the horizontal fit: included and with a known local X/Y.</summary>
        public bool CanUseHorizontal => UseHorizontal && TargetX is not null && TargetY is not null;

        /// <summary>Whether the point takes part in the height fit: included and with both heights.</summary>
        public bool CanUseVertical => UseVertical && TargetH is not null && SourceH is not null;
    }

    /// <summary>The chosen methods and the limits used to flag suspicious points.</summary>
    public sealed record CalibrationOptions
    {
        /// <summary>The horizontal method; Auto picks one from the number of points.</summary>
        public HorizontalMethod Horizontal { get; init; } = HorizontalMethod.Auto;

        /// <summary>The vertical method; Auto picks one from the number of points.</summary>
        public VerticalMethod Vertical { get; init; } = VerticalMethod.Auto;

        /// <summary>Residuals above these limits are flagged, metres.</summary>
        public double HorizontalTolerance { get; init; } = 0.03;

        /// <summary>Height residuals above this are flagged, metres.</summary>
        public double VerticalTolerance { get; init; } = 0.05;

        /// <summary>A scale further from 1 than this (ppm) is flagged: usually a wrong point or system.</summary>
        public double ScaleWarningPpm { get; init; } = 100;

        /// <summary>A plane steeper than this (ppm, i.e. mm per km) is flagged.</summary>
        public double SlopeWarningPpm { get; init; } = 100;
    }

    /// <summary>
    /// How well one control point fits: local minus transformed, metres, and whether it is above the limits.
    /// </summary>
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
        public double? HorizontalLength => Dx is { } x && Dy is { } y ? Math.Sqrt(x * x + y * y) : null;
    }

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
        internal CalibrationResult(
            HorizontalMethod horizontal, int horizontalPoints,
            (double sx0, double sy0, double tx0, double ty0, double m11, double m12, double m21, double m22) h,
            VerticalMethod vertical, int verticalPoints,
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
            ? (Math.Sqrt(m11 * m11 + m21 * m21) + Math.Sqrt(m12 * m12 + m22 * m22)) / 2
            : Math.Sqrt(m11 * m11 + m21 * m21);

        /// <summary>The scale as parts per million away from 1.</summary>
        public double ScalePpm => (Scale - 1) * 1e6;

        /// <summary>
        /// Rotation in radians, positive clockwise as seen on the map (from X/north towards Y/east), the geodetic convention.
        /// For affine: rotation of the X axis.
        /// </summary>
        public double Rotation => Math.Atan2(m21, m11);

        /// <summary>Local coordinates of the source origin (0, 0) — the classic "translation" parameters.</summary>
        public (double X, double Y) Translation =>
            (tx0 - (m11 * sx0 + m12 * sy0), ty0 - (m21 * sx0 + m22 * sy0));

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
        public (double X, double Y) TransformHorizontal(double x, double y)
        {
            if (!HasHorizontal)
            {
                return (x, y);
            }

            var dx = x - sx0;
            var dy = y - sy0;
            return (tx0 + m11 * dx + m12 * dy, ty0 + m21 * dx + m22 * dy);
        }

        /// <summary>Ellipsoidal height at grid position (x, y) → local height. Null if there is no vertical calibration.</summary>
        public double? TransformHeight(double x, double y, double h)
        {
            return HasVertical ? h + c0 + c1 * (x - vx0) + c2 * (y - vy0) : null;
        }

        /// <summary>Local X/Y → CCS2005 X/Y (inverse of <see cref="TransformHorizontal"/>).</summary>
        public (double X, double Y) InverseHorizontal(double localX, double localY)
        {
            if (!HasHorizontal)
            {
                return (localX, localY);
            }

            var det = m11 * m22 - m12 * m21;
            var dx = localX - tx0;
            var dy = localY - ty0;
            return (sx0 + (m22 * dx - m12 * dy) / det, sy0 + (-m21 * dx + m11 * dy) / det);
        }

        /// <summary>Local height at grid position (x, y) → ellipsoidal height (inverse of <see cref="TransformHeight"/>).</summary>
        public double? InverseHeight(double x, double y, double localH)
        {
            return HasVertical ? localH - (c0 + c1 * (x - vx0) + c2 * (y - vy0)) : null;
        }
    }

    /// <summary>A calibration that cannot be computed, e.g. points on one line; the message is for the user.</summary>
    public sealed class CalibrationException(string message) : Exception(message);
}
