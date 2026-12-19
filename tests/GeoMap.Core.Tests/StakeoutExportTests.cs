namespace GeoMap.Core.Tests
{
    using System;
    using System.Text;
    using GeoMap.Core.Calibration;
    using GeoMap.Core.Export;
    using GeoMap.Core.Gnss;
    using GeoMap.Core.Stakeout;
    using GeoMap.Core.Survey;
    using Xunit;

    public class StakeoutExportTests
    {
        [Fact]
        public void Stakeout_deltas_azimuth_and_cut_fill()
        {
            // Target 3 m north and 4 m east, 0.25 m higher.
            var s = StakeoutMath.Solve(1000, 2000, 100.00, 1003, 2004, 100.25);

            Assert.Equal(3, s.DeltaX, 1e-12);
            Assert.Equal(4, s.DeltaY, 1e-12);
            Assert.Equal(5, s.Distance, 1e-12);
            Assert.Equal(Math.Atan2(4, 3) * 180 / Math.PI, s.Azimuth!.Value, 1e-9);
            Assert.Equal(0.25, s.DeltaH!.Value, 1e-12); // fill
            Assert.Null(s.Forward);
        }

        [Theory]
        [InlineData(0, 10, 0, 10, 0, 0)]      // heading north, target north: straight ahead
        [InlineData(90, 10, 0, 0, -10, -90)]  // heading east, target north: 10 m to the left
        [InlineData(180, 10, 0, -10, 0, 180)] // heading south, target north: behind
        [InlineData(270, 0, 10, -10, 0, 180)] // heading west, target east: behind
        [InlineData(45, 10, 0, 7.0710678118654755, -7.0710678118654755, -45)] // heading NE, target north: ahead-left
        public void Stakeout_relative_to_heading(double heading, double dx, double dy, double forward, double right, double relative)
        {
            var s = StakeoutMath.Solve(0, 0, null, dx, dy, null, heading);

            Assert.Equal(forward, s.Forward!.Value, 1e-9);
            Assert.Equal(right, s.Right!.Value, 1e-9);
            Assert.Equal(Math.Abs(relative), Math.Abs(s.RelativeBearing!.Value), 1e-9); // ±180 are the same direction
            if (Math.Abs(relative) < 180)
            {
                Assert.Equal(relative, s.RelativeBearing!.Value, 1e-9);
            }

            Assert.Null(s.DeltaH);
        }

        [Fact]
        public void Stakeout_heading_east_target_south_is_to_the_right()
        {
            var s = StakeoutMath.Solve(0, 0, null, -10, 0, null, heading: 90);
            Assert.Equal(0, s.Forward!.Value, 1e-9);
            Assert.Equal(10, s.Right!.Value, 1e-9);
            Assert.Equal(90, s.RelativeBearing!.Value, 1e-9);
        }

        [Fact]
        public void Gon_conversion()
        {
            Assert.Equal(100, StakeoutMath.DegreesToGon(90), 1e-12);
            Assert.Equal(400, StakeoutMath.DegreesToGon(360), 1e-12);
        }

        [Fact]
        public void Calibration_inverse_round_trips()
        {
            var r = SiteCalibration.Compute(
                [
                    Control("A", 4731436.07, 321559.18, 598.5, 4682488.39, 8535120.31, 560.03),
                    Control("B", 4731912.40, 321702.66, 601.2, 4682964.73, 8535263.80, 562.71),
                    Control("C", 4731655.12, 322148.93, 596.8, 4682707.43, 8535710.04, 558.32),
                    Control("D", 4731201.55, 322010.07, 595.1, 4682253.88, 8535571.21, 556.60),
                ],
                new CalibrationOptions { Horizontal = HorizontalMethod.Affine });

            var (lx, ly) = r.TransformHorizontal(4731500, 321900);
            var (gx, gy) = r.InverseHorizontal(lx, ly);
            Assert.Equal(4731500, gx, 1e-6);
            Assert.Equal(321900, gy, 1e-6);

            var lh = r.TransformHeight(gx, gy, 600)!.Value;
            Assert.Equal(600, r.InverseHeight(gx, gy, lh)!.Value, 1e-9);
        }

        [Fact]
        public void Pxyhc_is_number_x_y_h_code()
        {
            var text = Encoding.UTF8.GetString(PointExporter.Export(
                [Point("101", "ОГР", 4731436.0703, 321559.1776, 558.2), Point("102 a", null, 1, 2, null)],
                ExportFormat.Pxyhc));

            Assert.Equal("101 4731436.070 321559.178 558.200 ОГР\r\n102_a 1.000 2.000 0.000\r\n", text);
        }

        [Fact]
        public void Csv_has_local_and_grid_columns_when_calibrated()
        {
            var csv = Encoding.UTF8.GetString(PointExporter.Export(
                [Point("1", "a,b", 4731436.07, 321559.18, 558.2)],
                ExportFormat.Csv,
                new ExportOptions { Coordinates = p => new ExportCoordinates(p.X - 1000, p.Y + 1000, p.H - 1) }));

            Assert.StartsWith("\uFEFFname,code,description,x,y,h,x_ccs2005,y_ccs2005,h_receiver,", csv);
            Assert.Contains("1,\"a,b\",,4730436.070,322559.180,557.200,4731436.070,321559.180,558.200,", csv);
        }

        [Fact]
        public void Dxf_layers_are_transliterated_and_text_escaped()
        {
            Assert.Equal("PT_OGR", PointExporter.LayerName("огр"));
            Assert.Equal("PT_SHTIT-1", PointExporter.LayerName("ЩИТ-1"));
            Assert.Equal("GEOMAP_POINTS", PointExporter.LayerName(null));

            var dxf = Encoding.ASCII.GetString(PointExporter.Export([Point("Т1", "ОГР", 4731436.07, 321559.18, 558.2)], ExportFormat.Dxf));
            Assert.Contains("\\U+0422" + "1", dxf); // "Т1"
            Assert.Contains("POINT\r\n8\r\nPT_OGR\r\n10\r\n321559.1800\r\n20\r\n4731436.0700\r\n30\r\n558.2000", dxf);
            Assert.EndsWith("0\r\nEOF\r\n", dxf);
        }

        /// <summary>A control point with measured (source) and known (target) coordinates.</summary>
        /// <param name="n">The name.</param>
        /// <param name="x">The measured X.</param>
        /// <param name="y">The measured Y.</param>
        /// <param name="h">The measured height.</param>
        /// <param name="tx">The known X.</param>
        /// <param name="ty">The known Y.</param>
        /// <param name="th">The known height.</param>
        /// <returns>The control point.</returns>
        private static ControlPoint Control(string n, double x, double y, double h, double tx, double ty, double th)
        {
            return new() { Name = n, SourceX = x, SourceY = y, SourceH = h, TargetX = tx, TargetY = ty, TargetH = th };
        }

        private static SurveyPoint Point(string name, string? code, double x, double y, double? h)
        {
            return new()
            {
                Name = name,
                Code = code,
                X = x,
                Y = y,
                H = h,
                Latitude = 42.6977,
                Longitude = 23.3219,
                EllipsoidalHeight = h + 38.5,
                AntennaHeight = 1.8,
                Quality = FixQuality.RtkFixed,
                Epochs = 5,
                StartedAt = new DateTimeOffset(2026, 12, 18, 9, 30, 0, TimeSpan.Zero),
                EndedAt = new DateTimeOffset(2026, 12, 18, 9, 30, 4, TimeSpan.Zero),
            };
        }
    }
}
