namespace GeoMap.Core.Survey
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    /// <summary>Plane measurements in one projected system (CCS2005 or local), metres.</summary>
    public static class FeatureGeometry
    {
        /// <summary>Sum of the segment lengths; for a closed ring includes the closing segment.</summary>
        /// <param name="v">The vertices in plane coordinates.</param>
        /// <param name="closed">Whether to add the segment from the last vertex back to the first.</param>
        /// <returns>The length in metres.</returns>
        public static double Length(IReadOnlyList<(double X, double Y)> v, bool closed)
        {
            double sum = 0;
            for (var i = 1; i < v.Count; i++)
            {
                sum += Distance(v[i - 1], v[i]);
            }

            if (closed && v.Count > 2)
            {
                sum += Distance(v[^1], v[0]);
            }

            return sum;
        }

        /// <summary>Slope length using heights where both ends of a segment have one; plane length otherwise.</summary>
        /// <param name="v">The vertices in plane coordinates, with heights where known.</param>
        /// <param name="closed">Whether to add the segment from the last vertex back to the first.</param>
        /// <returns>The length in metres.</returns>
        public static double Length3D(IReadOnlyList<(double X, double Y, double? H)> v, bool closed)
        {
            double sum = 0;
            for (var i = 1; i < v.Count; i++)
            {
                sum += SlopeDistance(v[i - 1], v[i]);
            }

            if (closed && v.Count > 2)
            {
                sum += SlopeDistance(v[^1], v[0]);
            }

            return sum;
        }

        /// <summary>Area of the ring (shoelace), always positive. Coordinates are centred first to keep precision.</summary>
        /// <param name="v">The ring's vertices in plane coordinates, without repeating the first.</param>
        /// <returns>The area in square metres.</returns>
        public static double Area(IReadOnlyList<(double X, double Y)> v)
        {
            if (v.Count < 3)
            {
                return 0;
            }

            var cx = v.Average(p => p.X);
            var cy = v.Average(p => p.Y);
            double twice = 0;
            for (var i = 0; i < v.Count; i++)
            {
                var (x1, y1) = (v[i].X - cx, v[i].Y - cy);
                var (x2, y2) = (v[(i + 1) % v.Count].X - cx, v[(i + 1) % v.Count].Y - cy);
                twice += (x1 * y2) - (x2 * y1);
            }

            return Math.Abs(twice) / 2;
        }

        /// <summary>True if two non-adjacent edges of the closed ring cross (a "bow tie"): its area would be wrong.</summary>
        /// <param name="v">The ring's vertices in plane coordinates, without repeating the first.</param>
        /// <returns>True when the ring crosses itself.</returns>
        public static bool IsSelfIntersecting(IReadOnlyList<(double X, double Y)> v)
        {
            var n = v.Count;
            if (n < 4)
            {
                return false;
            }

            for (var i = 0; i < n; i++)
            {
                var a1 = v[i];
                var a2 = v[(i + 1) % n];
                for (var j = i + 1; j < n; j++)
                {
                    // Skip shared vertices: neighbours and the first/last edge pair.
                    if (j == i || (j + 1) % n == i || (i + 1) % n == j)
                    {
                        continue;
                    }

                    if (SegmentsCross(a1, a2, v[j], v[(j + 1) % n]))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>The slope length of a segment when both ends have a height, otherwise its plane length.</summary>
        /// <param name="a">The segment's start.</param>
        /// <param name="b">The segment's end.</param>
        /// <returns>The length in metres.</returns>
        private static double SlopeDistance((double X, double Y, double? H) a, (double X, double Y, double? H) b)
        {
            var d = Distance((a.X, a.Y), (b.X, b.Y));
            return a.H is double ha && b.H is double hb ? Math.Sqrt((d * d) + ((hb - ha) * (hb - ha))) : d;
        }

        /// <summary>Whether two segments cross (touching at an end does not count).</summary>
        /// <param name="p1">The first segment's start.</param>
        /// <param name="p2">The first segment's end.</param>
        /// <param name="q1">The second segment's start.</param>
        /// <param name="q2">The second segment's end.</param>
        /// <returns>True when the segments cross.</returns>
        private static bool SegmentsCross((double X, double Y) p1, (double X, double Y) p2, (double X, double Y) q1, (double X, double Y) q2)
        {
            var d1 = Cross(q1, q2, p1);
            var d2 = Cross(q1, q2, p2);
            var d3 = Cross(p1, p2, q1);
            var d4 = Cross(p1, p2, q2);
            return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0));
        }

        /// <summary>The z component of the cross product of OA and OB: which side of OA the point B lies on.</summary>
        /// <param name="o">The common start.</param>
        /// <param name="a">The end of the first vector.</param>
        /// <param name="b">The end of the second vector.</param>
        /// <returns>Positive when B is to the left of OA, negative to the right, zero on the line.</returns>
        private static double Cross((double X, double Y) o, (double X, double Y) a, (double X, double Y) b)
        {
            return ((a.X - o.X) * (b.Y - o.Y)) - ((a.Y - o.Y) * (b.X - o.X));
        }

        /// <summary>Plane distance between two points.</summary>
        /// <param name="a">The first point.</param>
        /// <param name="b">The second point.</param>
        /// <returns>The distance in metres.</returns>
        private static double Distance((double X, double Y) a, (double X, double Y) b)
        {
            var dx = b.X - a.X;
            var dy = b.Y - a.Y;
            return Math.Sqrt((dx * dx) + (dy * dy));
        }
    }
}
