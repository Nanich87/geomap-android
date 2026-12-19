namespace GeoMap.Core.Survey
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using GeoMap.Core.Stakeout;

    /// <summary>Plane geometry for the map measuring tools.</summary>
    public static class MeasureMath
    {
        /// <summary>Grid bearing from a to b, clockwise from north, 0–360°.</summary>
        /// <param name="a">The start.</param>
        /// <param name="b">The end.</param>
        /// <returns>The bearing in degrees.</returns>
        public static double Azimuth(MeasureVertex a, MeasureVertex b)
        {
            return StakeoutMath.Normalize360(Math.Atan2(b.Y - a.Y, b.X - a.X) * 180 / Math.PI);
        }

        /// <summary>
        /// Distance, azimuth and, when both heights are known, height difference, slope distance and grade from A to B.
        /// </summary>
        /// <param name="a">The start.</param>
        /// <param name="b">The end.</param>
        /// <returns>The measured segment.</returns>
        public static MeasureSegment Segment(MeasureVertex a, MeasureVertex b)
        {
            var d = Math.Sqrt(((b.X - a.X) * (b.X - a.X)) + ((b.Y - a.Y) * (b.Y - a.Y)));
            double? dh = a.H is double ha && b.H is double hb ? hb - ha : null;
            return new MeasureSegment(
                d,
                Azimuth(a, b),
                dh,
                dh is double v ? Math.Sqrt((d * d) + (v * v)) : null,
                dh is double g && d > 1e-9 ? g / d * 100 : null);
        }

        /// <summary>Null when an arm has no length.</summary>
        /// <param name="a">The backsight point.</param>
        /// <param name="b">The vertex of the angle.</param>
        /// <param name="c">The foresight point.</param>
        /// <returns>The clockwise and interior angles, or null.</returns>
        public static MeasureAngle? Angle(MeasureVertex a, MeasureVertex b, MeasureVertex c)
        {
            if (Same(a, b) || Same(c, b))
            {
                return null;
            }

            var cw = StakeoutMath.Normalize360(Azimuth(b, c) - Azimuth(b, a));
            return new MeasureAngle(cw, cw > 180 ? 360 - cw : cw);
        }

        /// <summary>Total length of a line, or the perimeter when <paramref name="closed"/>, metres.</summary>
        /// <param name="v">The vertices.</param>
        /// <param name="closed">Whether to add the segment from the last vertex back to the first.</param>
        /// <returns>The length in metres.</returns>
        public static double Length(IReadOnlyList<MeasureVertex> v, bool closed)
        {
            return FeatureGeometry.Length(v.Select(p => (p.X, p.Y)).ToList(), closed);
        }

        /// <summary>Area of the polygon through the vertices, square metres.</summary>
        /// <param name="v">The vertices, without repeating the first.</param>
        /// <returns>The area in square metres.</returns>
        public static double Area(IReadOnlyList<MeasureVertex> v)
        {
            return FeatureGeometry.Area(v.Select(p => (p.X, p.Y)).ToList());
        }

        /// <summary>Degrees as d°mm′ss″, seconds rounded to whole.</summary>
        /// <param name="degrees">The angle in degrees.</param>
        /// <returns>The angle as text, e.g. "123°04′05″".</returns>
        public static string ToDms(double degrees)
        {
            var totalSeconds = (long)Math.Round(Math.Abs(degrees) * 3600);
            var d = totalSeconds / 3600;
            var m = (totalSeconds / 60) % 60;
            var s = totalSeconds % 60;
            return $"{(degrees < 0 ? "-" : string.Empty)}{d}°{m:00}′{s:00}″";
        }

        /// <summary>Whether two vertices are at the same place.</summary>
        /// <param name="p">The first vertex.</param>
        /// <param name="q">The second vertex.</param>
        /// <returns>True when their X and Y are equal, ignoring rounding noise.</returns>
        private static bool Same(MeasureVertex p, MeasureVertex q)
        {
            return Math.Abs(p.X - q.X) < 1e-9 && Math.Abs(p.Y - q.Y) < 1e-9;
        }
    }
}
