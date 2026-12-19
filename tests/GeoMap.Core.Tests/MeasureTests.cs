namespace GeoMap.Core.Tests
{
    using System;
    using GeoMap.Core.Survey;
    using Xunit;

    public class MeasureTests
    {
        [Theory]
        [InlineData(10, 0, 0)]      // north
        [InlineData(0, 10, 90)]     // east
        [InlineData(-10, 0, 180)]
        [InlineData(0, -10, 270)]
        [InlineData(10, 10, 45)]
        [InlineData(-10, -10, 225)]
        public void Azimuth_is_clockwise_from_north(double dx, double dy, double expected)
        {
            Assert.Equal(expected, MeasureMath.Azimuth(new(100, 200), new(100 + dx, 200 + dy)), 9);
        }

        [Fact]
        public void Segment_with_heights_gives_slope_and_grade()
        {
            var s = MeasureMath.Segment(new(0, 0, 100), new(30, 40, 105));
            Assert.Equal(50, s.Distance, 9);
            Assert.Equal(5, s.DeltaH!.Value, 9);
            Assert.Equal(Math.Sqrt(2525), s.SlopeDistance!.Value, 9);
            Assert.Equal(10, s.GradePercent!.Value, 9);
        }

        [Fact]
        public void Segment_without_a_height_has_no_slope()
        {
            var s = MeasureMath.Segment(new(0, 0, 100), new(30, 40));
            Assert.Null(s.DeltaH);
            Assert.Null(s.SlopeDistance);
            Assert.Null(s.GradePercent);
        }

        [Theory]

        // station at the origin; backsight north
        [InlineData(10, 0, 0, 10, 90, 90)]     // foresight east: 90° clockwise
        [InlineData(10, 0, 0, -10, 270, 90)]   // foresight west: 270° clockwise, 90° interior
        [InlineData(10, 0, -10, 0, 180, 180)]
        [InlineData(10, 0, 10, 10, 45, 45)]
        [InlineData(0, 10, 10, 0, 270, 90)]    // backsight east, foresight north
        public void Angle_at_the_station(double ax, double ay, double cx, double cy, double clockwise, double interior)
        {
            var a = MeasureMath.Angle(new(ax, ay), new(0, 0), new(cx, cy))!;
            Assert.Equal(clockwise, a.Clockwise, 9);
            Assert.Equal(interior, a.Interior, 9);
        }

        [Fact]
        public void Angle_with_a_zero_arm_is_null()
        {
            Assert.Null(MeasureMath.Angle(new(0, 0), new(0, 0), new(1, 1)));
        }

        [Fact]
        public void Square_area_and_lengths()
        {
            MeasureVertex[] v = [new(0, 0), new(0, 20), new(20, 20), new(20, 0)];
            Assert.Equal(400, MeasureMath.Area(v), 9);
            Assert.Equal(60, MeasureMath.Length(v, closed: false), 9);
            Assert.Equal(80, MeasureMath.Length(v, closed: true), 9);
        }

        [Theory]
        [InlineData(90, "90°00′00″")]
        [InlineData(123.456789, "123°27′24″")]
        [InlineData(59.99999, "60°00′00″")]
        [InlineData(-0.5, "-0°30′00″")]
        public void Dms(double deg, string expected)
        {
            Assert.Equal(expected, MeasureMath.ToDms(deg));
        }
    }
}
