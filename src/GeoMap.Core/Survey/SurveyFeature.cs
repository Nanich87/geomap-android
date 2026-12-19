using System;
using System.Collections.Generic;
using System.Linq;

namespace GeoMap.Core.Survey
{
    /// <summary>The kinds of features drawn from project points.</summary>
    public enum FeatureKind
    {
        Line,
        Polygon,
    }

    /// <summary>Plane measurements in one projected system (CCS2005 or local), metres.</summary>
    public static class FeatureGeometry
    {
        /// <summary>Sum of the segment lengths; for a closed ring includes the closing segment.</summary>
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
        public static double Length3D(IReadOnlyList<(double X, double Y, double? H)> v, bool closed)
        {
            double Seg((double X, double Y, double? H) a, (double X, double Y, double? H) b)
            {
                var d = Distance((a.X, a.Y), (b.X, b.Y));
                return a.H is { } ha && b.H is { } hb ? Math.Sqrt(d * d + (hb - ha) * (hb - ha)) : d;
            }

            double sum = 0;
            for (var i = 1; i < v.Count; i++)
            {
                sum += Seg(v[i - 1], v[i]);
            }

            if (closed && v.Count > 2)
            {
                sum += Seg(v[^1], v[0]);
            }

            return sum;
        }

        /// <summary>Area of the ring (shoelace), always positive. Coordinates are centred first to keep precision.</summary>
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
                twice += x1 * y2 - x2 * y1;
            }

            return Math.Abs(twice) / 2;
        }

        /// <summary>True if two non-adjacent edges of the closed ring cross (a "bow tie"): its area would be wrong.</summary>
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

        /// <summary>Whether two segments cross (touching at an end does not count).</summary>
        private static bool SegmentsCross((double X, double Y) p1, (double X, double Y) p2, (double X, double Y) q1, (double X, double Y) q2)
        {
            static double Cross((double X, double Y) o, (double X, double Y) a, (double X, double Y) b)
            {
                return (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
            }

            var d1 = Cross(q1, q2, p1);
            var d2 = Cross(q1, q2, p2);
            var d3 = Cross(p1, p2, q1);
            var d4 = Cross(p1, p2, q2);
            return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0));
        }

        /// <summary>Plane distance between two points.</summary>
        private static double Distance((double X, double Y) a, (double X, double Y) b)
        {
            var dx = b.X - a.X;
            var dy = b.Y - a.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }
    }

    /// <summary>
    /// A line or polygon whose vertices are survey points of the project, in order. The polygon ring is implicitly
    /// closed: the first point is not repeated in <see cref="PointIds"/>.
    /// </summary>
    public sealed record SurveyFeature
    {
        /// <summary>The feature's id in the project.</summary>
        public long Id { get; init; }

        /// <summary>Line or polygon.</summary>
        public FeatureKind Kind { get; init; }

        /// <summary>The feature's name, e.g. "Линия 1".</summary>
        public required string Name { get; init; }

        /// <summary>Optional code (layer in DXF).</summary>
        public string? Code { get; init; }

        /// <summary>Optional free text.</summary>
        public string? Description { get; init; }

        /// <summary>The ids of its vertices, in order; a polygon is closed implicitly.</summary>
        public IReadOnlyList<long> PointIds { get; init; } = [];

        /// <summary>When the feature was created.</summary>
        public DateTimeOffset CreatedAt { get; init; }

        /// <summary>Whether it has enough vertices: 2 for a line, 3 for a polygon.</summary>
        public bool IsComplete => PointIds.Count >= MinimumVertices(Kind);

        /// <summary>The fewest vertices a feature of this kind needs.</summary>
        public static int MinimumVertices(FeatureKind kind)
        {
            return kind == FeatureKind.Polygon ? 3 : 2;
        }
    }
}
