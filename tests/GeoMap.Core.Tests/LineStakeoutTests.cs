namespace GeoMap.Core.Tests
{
    using GeoMap.Core.Stakeout;
    using Xunit;

    public class LineStakeoutTests
    {
        // An L: 100 m north, then 50 m east. Heights 10 → 20 → 15.
        private static readonly (double X, double Y, double? H)[] Ell =
        [
            (1000, 2000, 10.0),
            (1100, 2000, 20.0),
            (1100, 2050, 15.0),
        ];

        [Fact]
        public void Station_and_offset_on_the_first_segment()
        {
            var s = LineStakeoutMath.Solve(1040, 2003, Ell, closed: false)!;

            Assert.Equal(40, s.Station, 1e-9);
            Assert.Equal(3, s.Offset, 1e-9);
            Assert.Equal(150, s.Length, 1e-9);
            Assert.Equal(110, s.ToEnd, 1e-9);
            Assert.Equal(0, s.Segment);
            Assert.Equal(2, s.SegmentCount);
            Assert.Equal(LinePosition.OnLine, s.Position);
            Assert.Equal(1040, s.NearestX, 1e-9);
            Assert.Equal(2000, s.NearestY, 1e-9);
            Assert.Equal(0, s.SegmentAzimuth, 1e-9);
            Assert.Equal(14, s.DesignH!.Value, 1e-9);
        }

        [Fact]
        public void Left_of_the_line_is_negative()
        {
            var s = LineStakeoutMath.Solve(1040, 1998.5, Ell, closed: false)!;

            Assert.Equal(-1.5, s.Offset, 1e-9);
        }

        [Fact]
        public void Second_segment_carries_on_the_chainage()
        {
            // Walking east on the second segment, south of it is the right-hand side.
            var s = LineStakeoutMath.Solve(1098, 2020, Ell, closed: false)!;

            Assert.Equal(120, s.Station, 1e-9);
            Assert.Equal(2, s.Offset, 1e-9);
            Assert.Equal(1, s.Segment);
            Assert.Equal(90, s.SegmentAzimuth, 1e-9);
            Assert.Equal(18, s.DesignH!.Value, 1e-9);
        }

        [Fact]
        public void Outside_a_corner_the_distance_is_to_the_vertex()
        {
            // North-west of the corner: nearest to the vertex, on the left of both segments.
            var s = LineStakeoutMath.Solve(1103, 1996, Ell, closed: false)!;

            Assert.Equal(100, s.Station, 1e-9);
            Assert.Equal(-5, s.Offset, 1e-9);
            Assert.Equal(LinePosition.OnLine, s.Position);
            Assert.Equal(20, s.DesignH!.Value, 1e-9);
        }

        [Fact]
        public void Before_the_start_and_past_the_end_use_the_extensions()
        {
            var before = LineStakeoutMath.Solve(995, 2001, Ell, closed: false)!;
            Assert.Equal(LinePosition.BeforeStart, before.Position);
            Assert.Equal(-5, before.Station, 1e-9);
            Assert.Equal(1, before.Offset, 1e-9);
            Assert.Null(before.DesignH);

            var after = LineStakeoutMath.Solve(1100.5, 2054, Ell, closed: false)!;
            Assert.Equal(LinePosition.AfterEnd, after.Position);
            Assert.Equal(154, after.Station, 1e-9);
            Assert.Equal(-4, after.ToEnd, 1e-9);
            Assert.Equal(-0.5, after.Offset, 1e-9);
        }

        [Fact]
        public void A_polygon_includes_the_closing_segment()
        {
            // The closing segment runs from (1100, 2050) back to (1000, 2000).
            var s = LineStakeoutMath.Solve(1000, 1990, Ell, closed: true)!;

            Assert.Equal(3, s.SegmentCount);
            Assert.Equal(150 + System.Math.Sqrt(12500), s.Length, 1e-9);
            Assert.Equal(LinePosition.OnLine, s.Position);
            Assert.Equal(-10, s.Offset, 1e-9);
        }

        [Fact]
        public void Point_at_a_station_with_an_offset()
        {
            var p = LineStakeoutMath.PointAt(Ell, closed: false, station: 40, offset: 2)!.Value;
            Assert.Equal(1040, p.X, 1e-9);
            Assert.Equal(2002, p.Y, 1e-9);
            Assert.Equal(14, p.H!.Value, 1e-9);

            var q = LineStakeoutMath.PointAt(Ell, closed: false, station: 125, offset: -1)!.Value;
            Assert.Equal(1101, q.X, 1e-9);
            Assert.Equal(2025, q.Y, 1e-9);

            var end = LineStakeoutMath.PointAt(Ell, closed: false, station: 150, offset: 0)!.Value;
            Assert.Equal(1100, end.X, 1e-9);
            Assert.Equal(2050, end.Y, 1e-9);

            Assert.Null(LineStakeoutMath.PointAt(Ell, closed: false, station: 150.5, offset: 0));
            Assert.Null(LineStakeoutMath.PointAt(Ell, closed: false, station: -1, offset: 0));
        }

        [Fact]
        public void A_line_without_length_has_no_solution()
        {
            Assert.Null(LineStakeoutMath.Solve(0, 0, [(5, 5, null), (5, 5, null)], closed: false));
            Assert.Null(LineStakeoutMath.Solve(0, 0, [(5, 5, null)], closed: false));
        }

        [Theory]
        [InlineData(45.23, "0+045.230")]
        [InlineData(1234.5678, "1+234.568")]
        [InlineData(999.9996, "1+000.000")]
        [InlineData(-3.2, "-0+003.200")]
        public void Stations_are_shown_as_km_plus_metres(double metres, string expected)
        {
            Assert.Equal(expected, LineStakeoutMath.FormatStation(metres));
        }
    }
}
