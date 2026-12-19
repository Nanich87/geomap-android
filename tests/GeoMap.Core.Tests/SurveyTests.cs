namespace GeoMap.Core.Tests
{
    using System;
    using System.IO;
    using GeoMap.Core.Coordinates;
    using GeoMap.Core.Gnss;
    using GeoMap.Core.Survey;
    using GeoMap.Data;
    using Xunit;

    public class SurveyTests
    {
        [Fact]
        public void Averager_averages_and_reports_std_dev()
        {
            var avg = new PointAverager(new RecordingOptions { Epochs = 4, AntennaHeight = 1.8 });
            avg.Add(Epoch(0.01, 0.00, 560.00));
            avg.Add(Epoch(-0.01, 0.00, 560.02));
            avg.Add(Epoch(0.01, 0.02, 560.00));
            avg.Add(Epoch(-0.01, -0.02, 560.02));
            Assert.True(avg.IsComplete);

            var p = avg.Build("1", code: " ОГР ");
            var (x0, y0) = Ccs2005.FromGeographic(42.6977, 23.3219);

            Assert.Equal(x0, p.X, 1e-6);
            Assert.Equal(y0, p.Y, 1e-6);
            Assert.Equal(560.01 - 1.8, p.H!.Value, 1e-9);
            Assert.Equal(560.01 + 38.5 - 1.8, p.EllipsoidalHeight!.Value, 1e-9);
            Assert.Equal(Math.Sqrt(4 * 0.0001 / 3), p.StdDevX!.Value, 1e-6);
            Assert.Equal(Math.Sqrt(2 * 0.0004 / 3), p.StdDevY!.Value, 1e-6);
            Assert.Equal(4, p.Epochs);
            Assert.Equal("ОГР", p.Code);
            Assert.Equal(FixQuality.RtkFixed, p.Quality);
        }

        [Fact]
        public void Averager_rejects_epochs_below_the_limits()
        {
            var avg = new PointAverager(new RecordingOptions { Epochs = 2, MinimumFix = MinimumFix.RtkFixed, MaxHorizontalAccuracy = 0.05 });

            Assert.Equal(EpochResult.RejectedFix, avg.Add(Epoch(0, 0, 560, FixQuality.RtkFloat)));
            Assert.Equal(EpochResult.RejectedAccuracy, avg.Add(Epoch(0, 0, 560, FixQuality.RtkFixed, hAcc: 0.2)));
            Assert.Equal(EpochResult.RejectedNoPosition, avg.Add(GnssSnapshot.Empty));
            Assert.Equal(EpochResult.Accepted, avg.Add(Epoch(0, 0, 560)));

            Assert.Equal(1, avg.Accepted);
            Assert.Equal(3, avg.Rejected);
            Assert.False(avg.IsComplete);
        }

        [Fact]
        public void Averager_keeps_the_worst_fix()
        {
            var avg = new PointAverager(new RecordingOptions { Epochs = 2, MinimumFix = MinimumFix.RtkFloat });
            avg.Add(Epoch(0, 0, 560, FixQuality.RtkFixed));
            avg.Add(Epoch(0, 0, 560, FixQuality.RtkFloat));
            Assert.Equal(FixQuality.RtkFloat, avg.Build("1").Quality);
        }

        [Theory]
        [InlineData(null, "1")]
        [InlineData("12", "13")]
        [InlineData("T09", "T10")]
        [InlineData("ОГР-7", "ОГР-8")]
        [InlineData("99", "100")]
        [InlineData("A", "A1")]
        public void Point_names_increment(string? last, string expected)
        {
            Assert.Equal(expected, PointNaming.Next(last));
        }

        [Fact]
        public void GeoPackage_round_trip()
        {
            var path = Path.Combine(Path.GetTempPath(), $"geomap-test-{Guid.NewGuid():N}.gpkg");
            try
            {
                var project = GeoPackageProject.Create(path, "Тестов обект");
                Assert.Equal("Тестов обект", project.Name);
                Assert.Equal(0, project.CountPoints());

                var avg = new PointAverager(new RecordingOptions { Epochs = 2, AntennaHeight = 2.0 });
                avg.Add(Epoch(0.01, 0, 560));
                avg.Add(Epoch(-0.01, 0, 560.02));
                var saved = project.AddPoint(avg.Build("101", "ОГР", "ъгъл на ограда", "ThinkPad-X220"));
                Assert.True(saved.Id > 0);

                var reopened = GeoPackageProject.Open(path);
                var points = reopened.GetPoints();
                var p = Assert.Single(points);
                Assert.Equal("101", p.Name);
                Assert.Equal("ОГР", p.Code);
                Assert.Equal(saved.X, p.X, 1e-9);
                Assert.Equal(saved.Y, p.Y, 1e-9);
                Assert.Equal(558.01, p.H!.Value, 1e-9);
                Assert.Equal(2, p.Epochs);
                Assert.Equal("101", reopened.LastPointName());
                Assert.True(reopened.PointNameExists("101"));

                Assert.True(reopened.DeletePoint(p.Id));
                Assert.Equal(0, reopened.CountPoints());
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void GeoPackage_stores_control_points_and_migrates_old_files()
        {
            var path = Path.Combine(Path.GetTempPath(), $"geomap-test-{Guid.NewGuid():N}.gpkg");
            try
            {
                GeoPackageProject.Create(path, "Калибрация");

                // Make it look like a file from the first version, before calibration existed.
                using (var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False"))
                {
                    c.Open();
                    using var cmd = c.CreateCommand();
                    cmd.CommandText = $"DROP TABLE {GeoPackageProject.ControlPointsTable}; DELETE FROM gpkg_contents WHERE table_name = '{GeoPackageProject.ControlPointsTable}'";
                    cmd.ExecuteNonQuery();
                }

                var project = GeoPackageProject.Open(path); // migrates
                var saved = project.SaveControlPoint(new Calibration.ControlPoint
                {
                    Name = "ОТ-12",
                    SourceX = 4731436.07,
                    SourceY = 321559.18,
                    SourceH = 598.5,
                    TargetX = 3500.01,
                    TargetY = 1200.0,
                    TargetH = null,
                    UseVertical = false,
                });
                Assert.True(saved.Id > 0);

                project.SaveControlPoint(saved with { TargetH = 560.03, UseVertical = true });

                var cp = Assert.Single(GeoPackageProject.Open(path).GetControlPoints());
                Assert.Equal("ОТ-12", cp.Name);
                Assert.Equal(560.03, cp.TargetH);
                Assert.True(cp.UseVertical);

                Assert.True(project.DeleteControlPoint(cp.Id));
                Assert.Empty(project.GetControlPoints());
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void GeoPackage_geometry_is_easting_northing()
        {
            var blob = GeoPackageGeometry.Point(7801, 321559.1776, 4731436.0703, 558.0);
            Assert.Equal(8 + 1 + 4 + 24, blob.Length);
            var (x, y, z) = GeoPackageGeometry.ReadPoint(blob);
            Assert.Equal(321559.1776, x);
            Assert.Equal(4731436.0703, y);
            Assert.Equal(558.0, z);
        }

        [Fact]
        public void Opening_a_non_geopackage_fails()
        {
            var path = Path.Combine(Path.GetTempPath(), $"geomap-test-{Guid.NewGuid():N}.gpkg");
            File.WriteAllText(path, string.Empty);
            try
            {
                Assert.ThrowsAny<Exception>(() => GeoPackageProject.Open(path));
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static GnssSnapshot Epoch(double dxNorth, double dyEast, double msl, FixQuality q = FixQuality.RtkFixed, double? hAcc = 0.01)
        {
            // Offsets in metres from a point in Sofia, through CCS2005 so they are exact.
            var (x0, y0) = Ccs2005.FromGeographic(42.6977, 23.3219);
            var (lat, lon) = Ccs2005.ToGeographic(x0 + dxNorth, y0 + dyEast);
            return new GnssSnapshot
            {
                ReceivedAt = DateTimeOffset.UtcNow,
                Quality = q,
                Latitude = lat,
                Longitude = lon,
                AltitudeMsl = msl,
                GeoidSeparation = 38.5,
                SatellitesUsed = 30,
                Hdop = 0.6,
                HorizontalAccuracy = hAcc,
                VerticalAccuracy = 0.02,
            };
        }
    }
}
