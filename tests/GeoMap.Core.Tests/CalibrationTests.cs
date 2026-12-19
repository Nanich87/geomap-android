namespace GeoMap.Core.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using GeoMap.Core.Calibration;
    using Xunit;

    public class CalibrationTests
    {
        private const double ScalePpm = 25;
        private const double Tx = -1234.5, Ty = 876.25;

        // Control points around a site in Sofia, CCS2005 (X north, Y east) and ellipsoidal height.
        private static readonly (string Name, double X, double Y, double H)[] Site =
        [
            ("A", 4731436.07, 321559.18, 598.5),
            ("B", 4731912.40, 321702.66, 601.2),
            ("C", 4731655.12, 322148.93, 596.8),
            ("D", 4731201.55, 322010.07, 595.1),
            ("E", 4731690.30, 321805.44, 599.0),
        ];

        private static readonly double Rotation = 30.0 / 3600 * Math.PI / 180; // 30″ clockwise

        [Fact]
        public void Helmert_recovers_known_parameters()
        {
            var r = SiteCalibration.Compute(Points(Helmert));

            Assert.Equal(HorizontalMethod.Helmert, r.Horizontal);
            Assert.Equal(ScalePpm, r.ScalePpm, 1e-3);
            Assert.Equal(Rotation, r.Rotation, 1e-10);
            Assert.Equal(Tx, r.Translation.X, 1e-3);
            Assert.Equal(Ty, r.Translation.Y, 1e-3);
            Assert.True(r.HorizontalSigma < 1e-6);
            Assert.All(r.Residuals, x => Assert.True(x.HorizontalLength < 1e-6));

            // A point that was not used transforms like the true Helmert.
            var (ex, ey) = Helmert(4731500, 321900);
            var (lx, ly) = r.TransformHorizontal(4731500, 321900);
            Assert.Equal(ex, lx, 1e-6);
            Assert.Equal(ey, ly, 1e-6);
        }

        [Fact]
        public void Positive_rotation_is_clockwise_on_the_map()
        {
            // 90° clockwise: a point to the north of the origin ends up to the east.
            var pts = Points((x, y) => (-(y - 321800), x - 4731500));
            var r = SiteCalibration.Compute(pts);
            Assert.Equal(Math.PI / 2, r.Rotation, 1e-9);
        }

        [Fact]
        public void Outlier_is_flagged()
        {
            var pts = Points(Helmert);
            pts[2] = pts[2] with { TargetX = pts[2].TargetX + 0.10 };

            var r = SiteCalibration.Compute(pts);

            // Least squares spreads the error, so neighbours may be flagged too; the outlier has the largest residual.
            var worst = r.Residuals.MaxBy(x => x.HorizontalLength)!;
            Assert.Equal("C", worst.Name);
            Assert.True(worst.HorizontalExceeded);
            Assert.Contains(r.Warnings, w => w.Contains("Точка C"));
            Assert.True(r.HorizontalSigma > 0.01);
        }

        [Fact]
        public void Excluded_point_still_gets_a_residual()
        {
            var pts = Points(Helmert);
            pts[2] = pts[2] with { TargetX = pts[2].TargetX + 0.10, UseHorizontal = false };

            var r = SiteCalibration.Compute(pts);

            Assert.Equal(4, r.HorizontalPoints);
            Assert.True(r.HorizontalSigma < 1e-6);
            var c = r.Residuals.Single(x => x.Name == "C");
            Assert.False(c.HorizontalUsed);
            Assert.Equal(0.10, c.Dx!.Value, 1e-6);
        }

        [Fact]
        public void Affine_fits_different_axis_scales()
        {
            var helmert = SiteCalibration.Compute(Points(AffineGrid));
            var affine = SiteCalibration.Compute(Points(AffineGrid), new CalibrationOptions { Horizontal = HorizontalMethod.Affine });

            Assert.True(helmert.HorizontalSigma > 0.01);
            Assert.Equal(HorizontalMethod.Affine, affine.Horizontal);
            Assert.True(affine.HorizontalSigma < 1e-6);
        }

        [Fact]
        public void Inclined_plane_recovers_slopes()
        {
            var r = SiteCalibration.Compute(Points(Helmert, InclinedHeight));

            Assert.Equal(VerticalMethod.InclinedPlane, r.Vertical);
            Assert.Equal(20, r.SlopePpm.X, 1e-6);
            Assert.Equal(-5, r.SlopePpm.Y, 1e-6);
            Assert.True(r.VerticalSigma < 1e-9);
            Assert.Equal(InclinedHeight(4731600, 321700, 600), r.TransformHeight(4731600, 321700, 600)!.Value, 1e-9);
        }

        [Fact]
        public void One_point_gives_translation_and_shift()
        {
            var r = SiteCalibration.Compute(Points(Helmert, (_, _, h) => h - 38.5, count: 1));

            Assert.Equal(HorizontalMethod.Translation, r.Horizontal);
            Assert.Equal(VerticalMethod.Shift, r.Vertical);
            Assert.Equal(-38.5, r.HeightShift, 1e-9);
            Assert.Null(r.HorizontalSigma);
            Assert.Contains(r.Warnings, w => w.Contains("няма контрол"));
        }

        [Fact]
        public void Two_benchmarks_give_a_mean_shift()
        {
            var pts = Points(Helmert, count: 2);
            pts[0] = pts[0] with { TargetH = pts[0].SourceH - 38.50 };
            pts[1] = pts[1] with { TargetH = pts[1].SourceH - 38.52 };

            var r = SiteCalibration.Compute(pts);

            Assert.Equal(VerticalMethod.Shift, r.Vertical);
            Assert.Equal(-38.51, r.HeightShift, 1e-9);
            Assert.Equal(0.01, r.Residuals[0].Dh!.Value, 1e-9);
            Assert.Equal(-0.01, r.Residuals[1].Dh!.Value, 1e-9);
        }

        [Fact]
        public void Too_few_points_give_no_calibration()
        {
            var none = SiteCalibration.Compute([]);
            Assert.False(none.HasHorizontal);
            Assert.False(none.HasVertical);
            Assert.Equal((5.0, 7.0), none.TransformHorizontal(5, 7));
            Assert.Null(none.TransformHeight(5, 7, 100));

            var affine = SiteCalibration.Compute(Points(Helmert, count: 2), new CalibrationOptions { Horizontal = HorizontalMethod.Affine });
            Assert.False(affine.HasHorizontal);
            Assert.Contains(affine.Warnings, w => w.Contains("поне 3"));
        }

        [Fact]
        public void Coincident_points_are_rejected()
        {
            var p = new ControlPoint { Name = "A", SourceX = 1, SourceY = 2, TargetX = 3, TargetY = 4 };
            Assert.Throws<CalibrationException>(() => SiteCalibration.Compute([p, p with { Name = "B" }]));
        }

        [Fact]
        public void Large_scale_is_warned()
        {
            var r = SiteCalibration.Compute(Points((x, y) => (x * 1.001, y * 1.001)));
            Assert.Contains(r.Warnings, w => w.Contains("Мащабът"));
        }

        /// <summary>A local grid with different scales on the two axes and a slight skew.</summary>
        /// <param name="x">The source X.</param>
        /// <param name="y">The source Y.</param>
        /// <returns>The local X and Y.</returns>
        private static (double, double) AffineGrid(double x, double y)
        {
            return (100 + (1.0001 * x) + (0.00002 * y), -50 - (0.00001 * x) + (0.9998 * y));
        }

        /// <summary>Local heights on a plane tilted by 20 ppm along X and -5 ppm along Y around (4731500, 321800).</summary>
        /// <param name="x">The source X.</param>
        /// <param name="y">The source Y.</param>
        /// <param name="h">The source height.</param>
        /// <returns>The local height.</returns>
        private static double InclinedHeight(double x, double y, double h)
        {
            const double x0 = 4731500;
            const double y0 = 321800;
            return h - 38.5 + (20e-6 * (x - x0)) - (5e-6 * (y - y0));
        }

        /// <summary>Local = Helmert(grid) with known parameters, about the origin.</summary>
        /// <param name="x">The grid X.</param>
        /// <param name="y">The grid Y.</param>
        /// <returns>The local X and Y.</returns>
        private static (double X, double Y) Helmert(double x, double y)
        {
            var s = 1 + (ScalePpm * 1e-6);
            var c = Math.Cos(Rotation) * s;
            var n = Math.Sin(Rotation) * s;

            // Clockwise on the map: north (X) turns towards east (Y).
            return (Tx + (c * x) - (n * y), Ty + (n * x) + (c * y));
        }

        private static List<ControlPoint> Points(Func<double, double, (double, double)> horizontal, Func<double, double, double, double>? vertical = null, int count = 5)
        {
            return Site.Take(count).Select((p, i) =>
            {
                var (tx, ty) = horizontal(p.X, p.Y);
                return new ControlPoint
                {
                    Id = i + 1,
                    Name = p.Name,
                    SourceX = p.X,
                    SourceY = p.Y,
                    SourceH = p.H,
                    TargetX = tx,
                    TargetY = ty,
                    TargetH = vertical?.Invoke(p.X, p.Y, p.H),
                };
            }).ToList();
        }
    }
}
