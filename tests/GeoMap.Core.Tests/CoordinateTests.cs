namespace GeoMap.Core.Tests
{
    using GeoMap.Core.Coordinates;
    using Xunit;

    public class CoordinateTests
    {
        // Reference values from PROJ (pyproj 3.6, EPSG:7801), easting/northing in metres.
        [Theory]
        [InlineData(42.6977, 23.3219, 4731436.0703, 321559.1776)] // Sofia
        [InlineData(43.2141, 27.9147, 4789304.0894, 696180.9536)] // Varna
        [InlineData(43.9962, 22.8679, 4876690.5019, 288867.2048)] // Vidin
        [InlineData(42.667875683333333, 25.5, 4725824.3591, 500000.0)] // false origin
        public void Ccs2005_matches_proj(double lat, double lon, double expectedX, double expectedY)
        {
            var (x, y) = Ccs2005.FromGeographic(lat, lon);

            Assert.Equal(expectedX, x, 0.001);
            Assert.Equal(expectedY, y, 0.001);
        }

        [Theory]
        [InlineData(4731436.0703, 321559.1776)]
        [InlineData(4789304.0894, 696180.9536)]
        [InlineData(4876690.5019, 288867.2048)]
        public void Ccs2005_round_trip_is_submillimetre(double x, double y)
        {
            var (lat, lon) = Ccs2005.ToGeographic(x, y);
            var (x2, y2) = Ccs2005.FromGeographic(lat, lon);

            Assert.Equal(x, x2, 0.0001);
            Assert.Equal(y, y2, 0.0001);
        }

        // PROJ get_factors().meridian_convergence is the angle from true to grid north; ours is the opposite direction.
        [Theory]
        [InlineData(42.6977, 23.3219, 1.4762018624184738)]   // Sofia, west of the central meridian 25.5°
        [InlineData(43.2141, 27.9147, -1.636556924469504)]   // Varna, east of it
        public void True_north_grid_azimuth_matches_proj(double lat, double lon, double expected)
        {
            Assert.Equal(expected, Ccs2005.TrueNorthGridAzimuth(lat, lon), 1e-4);
        }

        [Fact]
        public void Lcc2sp_matches_iogp_worked_example()
        {
            // IOGP Guidance Note 7-2, Lambert Conic Conformal (2SP) example: NAD27 / Texas South Central.
            const double usFoot = 1200.0 / 3937.0;
            var projection = new LambertConformalConic2SP(
                semiMajorAxis: 6378206.4,
                inverseFlattening: 294.97869821,
                latitudeOfOrigin: 27 + (50.0 / 60),
                longitudeOfOrigin: -99,
                standardParallel1: 28 + (23.0 / 60),
                standardParallel2: 30 + (17.0 / 60),
                falseEasting: 2000000 * usFoot,
                falseNorthing: 0);

            var (e, n) = projection.Forward(28.5, -96);

            Assert.Equal(2963503.91, e / usFoot, 0.01);
            Assert.Equal(254759.80, n / usFoot, 0.01);

            var (lat, lon) = projection.Inverse(e, n);
            Assert.Equal(28.5, lat, 1e-9);
            Assert.Equal(-96, lon, 1e-9);
        }
    }
}
