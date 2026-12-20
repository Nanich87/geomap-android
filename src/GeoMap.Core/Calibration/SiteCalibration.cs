namespace GeoMap.Core.Calibration
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using GeoMap.Core.Resources;

    /// <summary>Computes a site calibration from control points by least squares.</summary>
    public static class SiteCalibration
    {
        /// <summary>Fits the chosen transformations to the control points and reports residuals and warnings.</summary>
        /// <param name="points">The control points: measured CCS2005 and known local coordinates.</param>
        /// <param name="options">The methods and tolerances; the defaults when null.</param>
        /// <returns>The parameters, residuals and warnings.</returns>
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
                if (temp.HasHorizontal && p.TargetX is double tx && p.TargetY is double ty)
                {
                    var (lx, ly) = temp.TransformHorizontal(p.SourceX, p.SourceY);
                    dx = tx - lx;
                    dy = ty - ly;
                    if (p.CanUseHorizontal)
                    {
                        sumH += (dx.Value * dx.Value) + (dy.Value * dy.Value);
                    }
                }

                if (temp.HasVertical && p.TargetH is double th && p.SourceH is double sh)
                {
                    dh = th - temp.TransformHeight(p.SourceX, p.SourceY, sh)!.Value;
                    if (p.CanUseVertical)
                    {
                        sumV += dh.Value * dh.Value;
                    }
                }

                var hl = dx is double a && dy is double b ? Math.Sqrt((a * a) + (b * b)) : 0;
                residuals.Add(new ControlResidual(
                    p.Id,
                    p.Name,
                    dx,
                    dy,
                    dh,
                    p.CanUseHorizontal && temp.HasHorizontal,
                    p.CanUseVertical && temp.HasVertical,
                    hl > options.HorizontalTolerance,
                    dh is double d && Math.Abs(d) > options.VerticalTolerance));
            }

            var hRedundancy = (2 * hp.Count) - HorizontalUnknowns(hMethod);
            var vRedundancy = vp.Count - VerticalUnknowns(vMethod);
            double? hSigma = temp.HasHorizontal && hRedundancy > 0 ? Math.Sqrt(sumH / hRedundancy) : null;
            double? vSigma = temp.HasVertical && vRedundancy > 0 ? Math.Sqrt(sumV / vRedundancy) : null;

            if (temp.HasHorizontal && hRedundancy <= 0)
            {
                warnings.Add(CoreStrings.HorizontalNoRedundancy);
            }

            if (temp.HasVertical && vRedundancy <= 0)
            {
                warnings.Add(CoreStrings.VerticalNoRedundancy);
            }

            if (hMethod is HorizontalMethod.Helmert or HorizontalMethod.Affine && Math.Abs(temp.ScalePpm) > options.ScaleWarningPpm)
            {
                warnings.Add(string.Format(CultureInfo.CurrentCulture, CoreStrings.ScaleWarning, temp.ScalePpm));
            }

            if (vMethod == VerticalMethod.InclinedPlane)
            {
                var (sx, sy) = temp.SlopePpm;
                if (Math.Sqrt((sx * sx) + (sy * sy)) > options.SlopeWarningPpm)
                {
                    warnings.Add(string.Format(CultureInfo.CurrentCulture, CoreStrings.SlopeWarning, Math.Sqrt((sx * sx) + (sy * sy))));
                }
            }

            foreach (var r in residuals.Where(r => r.HorizontalUsed && r.HorizontalExceeded))
            {
                warnings.Add(string.Format(CultureInfo.CurrentCulture, CoreStrings.HorizontalResidualWarning, r.Name, r.HorizontalLength * 100));
            }

            foreach (var r in residuals.Where(r => r.VerticalUsed && r.VerticalExceeded))
            {
                warnings.Add(string.Format(CultureInfo.CurrentCulture, CoreStrings.VerticalResidualWarning, r.Name, r.Dh * 100));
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
        /// <param name="m">The method asked for.</param>
        /// <param name="n">The number of points with local X and Y.</param>
        /// <param name="warnings">Gets a warning when the method is downgraded.</param>
        /// <returns>The method to use.</returns>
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
                warnings.Add(string.Format(CultureInfo.CurrentCulture, CoreStrings.HorizontalNeedsPoints, needed, n));
                return HorizontalMethod.None;
            }

            return resolved;
        }

        /// <summary>
        /// The vertical method actually used for <paramref name="n"/> points (Auto resolved, too few points downgraded
        /// with a warning).
        /// </summary>
        /// <param name="m">The method asked for.</param>
        /// <param name="n">The number of points with a local height.</param>
        /// <param name="warnings">Gets a warning when the method is downgraded.</param>
        /// <returns>The method to use.</returns>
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
                warnings.Add(string.Format(CultureInfo.CurrentCulture, CoreStrings.VerticalNeedsPoints, needed, n));
                return VerticalMethod.None;
            }

            return resolved;
        }

        /// <summary>Number of unknowns of a horizontal method (points need twice as many coordinates).</summary>
        /// <param name="m">The horizontal method.</param>
        /// <returns>The number of parameters: 0, 2, 4 or 6.</returns>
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
        /// <param name="m">The vertical method.</param>
        /// <returns>The number of parameters: 0, 1 or 3.</returns>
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
        /// <param name="m">The horizontal method.</param>
        /// <param name="pts">The points used for the fit.</param>
        /// <returns>The source and target centroids and the 2×2 matrix (m11, m12, m21, m22).</returns>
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
                {
                    return (sx0, sy0, tx0, ty0, 1, 0, 0, 1);
                }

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
                        sxx += (x * x) + (y * y);
                        num_a += (x * X) + (y * Y);
                        num_b += (x * Y) - (y * X);
                    }

                    if (sxx < 1e-6)
                    {
                        throw new CalibrationException(CoreStrings.ControlPointsCoincide);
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

                    var det = (sxx * syy) - (sxy * sxy);
                    if (Math.Abs(det) < 1e-9 * ((sxx * syy) + 1))
                    {
                        throw new CalibrationException(CoreStrings.AffinePointsCollinear);
                    }

                    var m11 = ((sxX * syy) - (syX * sxy)) / det;
                    var m12 = ((syX * sxx) - (sxX * sxy)) / det;
                    var m21 = ((sxY * syy) - (syY * sxy)) / det;
                    var m22 = ((syY * sxx) - (sxY * sxy)) / det;
                    return (sx0, sy0, tx0, ty0, m11, m12, m21, m22);
                }

                default:
                {
                    return (0, 0, 0, 0, 1, 0, 0, 1);
                }
            }
        }

        /// <summary>
        /// Least-squares height fit: the reduction origin (x0, y0) and the shift and slopes c0, c1, c2.
        /// </summary>
        /// <param name="m">The vertical method.</param>
        /// <param name="pts">The points used for the fit.</param>
        /// <returns>The reduction origin (x0, y0), the shift c0 and the slopes c1 (along X) and c2 (along Y).</returns>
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

            var det = (sxx * syy) - (sxy * sxy);
            if (Math.Abs(det) < 1e-9 * ((sxx * syy) + 1))
            {
                throw new CalibrationException(CoreStrings.PlanePointsCollinear);
            }

            var c1 = ((sxd * syy) - (syd * sxy)) / det;
            var c2 = ((syd * sxx) - (sxd * sxy)) / det;
            return (x0, y0, d0, c1, c2);
        }
    }
}
