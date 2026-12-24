namespace GeoMap.Core.Stakeout
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;

    /// <summary>
    /// Plane geometry for staking out a line: station and offset of the current position, and the point at a given
    /// station and offset. X is north and Y is east (geodetic axes); offsets are positive to the right of the line.
    /// </summary>
    public static class LineStakeoutMath
    {
        /// <summary>Segments shorter than this are skipped: two vertices at one place.</summary>
        private const double MinSegment = 1e-9;

        /// <summary>Where the position (<paramref name="x"/>, <paramref name="y"/>) is relative to the line.</summary>
        /// <param name="x">The current X (north), metres.</param>
        /// <param name="y">The current Y (east), metres.</param>
        /// <param name="vertices">The line's vertices in order, with heights where known.</param>
        /// <param name="closed">Whether the line is a polygon ring: the segment from the last vertex back to the first counts too.</param>
        /// <returns>The station, offset and nearest point; null when the line has no length.</returns>
        public static LineStakeoutSolution? Solve(double x, double y, IReadOnlyList<(double X, double Y, double? H)> vertices, bool closed)
        {
            var segments = Segments(vertices, closed);
            var best = -1;
            var bestDistance = double.PositiveInfinity;
            var first = -1;
            var last = -1;
            double length = 0;
            for (var i = 0; i < segments.Count; i++)
            {
                var s = segments[i];
                length += s.Length;
                if (s.Length < MinSegment)
                {
                    continue;
                }

                if (first < 0)
                {
                    first = i;
                }

                last = i;
                var t = Math.Clamp(Along(s, x, y), 0, 1);
                var d = Distance(x, y, s.A.X + (t * s.DX), s.A.Y + (t * s.DY));
                if (d < bestDistance - 1e-12)
                {
                    bestDistance = d;
                    best = i;
                }
            }

            if (best < 0)
            {
                return null;
            }

            var seg = segments[best];
            var raw = Along(seg, x, y);
            var position = LinePosition.OnLine;
            var tc = Math.Clamp(raw, 0, 1);
            if (!closed && best == first && raw < 0)
            {
                position = LinePosition.BeforeStart;
                tc = raw;
            }
            else if (!closed && best == last && raw > 1)
            {
                position = LinePosition.AfterEnd;
                tc = raw;
            }

            var nx = seg.A.X + (tc * seg.DX);
            var ny = seg.A.Y + (tc * seg.DY);
            var cross = (seg.DX * (y - seg.A.Y)) - (seg.DY * (x - seg.A.X));
            var offset = Math.Sign(cross) * Distance(x, y, nx, ny);

            double? designH = null;
            if (position == LinePosition.OnLine && seg.A.H is double ha && seg.B.H is double hb)
            {
                designH = ha + (tc * (hb - ha));
            }

            return new LineStakeoutSolution
            {
                Station = seg.Start + (tc * seg.Length),
                Offset = offset,
                Length = length,
                Segment = best,
                SegmentCount = segments.Count,
                Position = position,
                NearestX = nx,
                NearestY = ny,
                SegmentAzimuth = StakeoutMath.Normalize360(Math.Atan2(seg.DY, seg.DX) * 180 / Math.PI),
                DesignH = designH,
            };
        }

        /// <summary>
        /// The point at <paramref name="station"/> along the line, moved <paramref name="offset"/> metres square to the
        /// segment it falls on (positive to the right).
        /// </summary>
        /// <param name="vertices">The line's vertices in order, with heights where known.</param>
        /// <param name="closed">Whether the line is a polygon ring.</param>
        /// <param name="station">The chainage, metres from the first vertex.</param>
        /// <param name="offset">The offset square to the line, metres; positive to the right.</param>
        /// <returns>The point with its design height where both segment ends have one; null when the station is off the line.</returns>
        public static (double X, double Y, double? H)? PointAt(IReadOnlyList<(double X, double Y, double? H)> vertices, bool closed, double station, double offset)
        {
            var segments = Segments(vertices, closed);
            for (var i = 0; i < segments.Count; i++)
            {
                var s = segments[i];
                if (s.Length < MinSegment)
                {
                    continue;
                }

                var isLast = i == segments.Count - 1;
                if (station < s.Start - 1e-9 || (station > s.Start + s.Length + (isLast ? 1e-9 : 0)))
                {
                    continue;
                }

                var t = Math.Clamp((station - s.Start) / s.Length, 0, 1);

                // The unit normal to the right of the direction (DX, DY) is (−DY, DX) / length.
                var px = s.A.X + (t * s.DX) - (offset * s.DY / s.Length);
                var py = s.A.Y + (t * s.DY) + (offset * s.DX / s.Length);
                double? h = s.A.H is double ha && s.B.H is double hb ? ha + (t * (hb - ha)) : null;
                return (px, py, h);
            }

            return null;
        }

        /// <summary>The line's length, with the closing segment of a polygon.</summary>
        /// <param name="vertices">The line's vertices in order.</param>
        /// <param name="closed">Whether the line is a polygon ring.</param>
        /// <returns>The length in metres.</returns>
        public static double Length(IReadOnlyList<(double X, double Y, double? H)> vertices, bool closed)
        {
            double sum = 0;
            foreach (var s in Segments(vertices, closed))
            {
                sum += s.Length;
            }

            return sum;
        }

        /// <summary>A chainage in the road style "km+metres", e.g. 1+234.567 for 1234.567 m.</summary>
        /// <param name="metres">The chainage in metres, possibly negative.</param>
        /// <returns>The chainage as text.</returns>
        public static string FormatStation(double metres)
        {
            var sign = metres < 0 ? "-" : string.Empty;
            var a = Math.Round(Math.Abs(metres), 3);
            var km = Math.Floor(a / 1000);
            var rest = a - (km * 1000);
            return sign + km.ToString("0", CultureInfo.InvariantCulture) + "+" + rest.ToString("000.000", CultureInfo.InvariantCulture);
        }

        /// <summary>The line's segments in order, each with where it starts along the line.</summary>
        /// <param name="v">The vertices.</param>
        /// <param name="closed">Whether to add the segment from the last vertex back to the first.</param>
        /// <returns>The segments; empty with fewer than two vertices.</returns>
        private static List<Segment> Segments(IReadOnlyList<(double X, double Y, double? H)> v, bool closed)
        {
            var list = new List<Segment>();
            double start = 0;
            var count = closed && v.Count > 2 ? v.Count : v.Count - 1;
            for (var i = 0; i < count; i++)
            {
                var a = v[i];
                var b = v[(i + 1) % v.Count];
                var s = new Segment(a, b, start);
                list.Add(s);
                start += s.Length;
            }

            return list;
        }

        /// <summary>How far along the segment the foot of the point is: 0 at its start, 1 at its end.</summary>
        /// <param name="s">The segment, not of zero length.</param>
        /// <param name="x">The point's X.</param>
        /// <param name="y">The point's Y.</param>
        /// <returns>The fraction; below 0 or above 1 off the segment.</returns>
        private static double Along(Segment s, double x, double y)
        {
            return (((x - s.A.X) * s.DX) + ((y - s.A.Y) * s.DY)) / (s.Length * s.Length);
        }

        /// <summary>The plane distance between two points.</summary>
        /// <param name="x1">The first X.</param>
        /// <param name="y1">The first Y.</param>
        /// <param name="x2">The second X.</param>
        /// <param name="y2">The second Y.</param>
        /// <returns>The distance in metres.</returns>
        private static double Distance(double x1, double y1, double x2, double y2)
        {
            var dx = x2 - x1;
            var dy = y2 - y1;
            return Math.Sqrt((dx * dx) + (dy * dy));
        }

        /// <summary>One segment of the line.</summary>
        /// <param name="A">Its start vertex.</param>
        /// <param name="B">Its end vertex.</param>
        /// <param name="Start">The chainage of its start, metres.</param>
        private readonly record struct Segment((double X, double Y, double? H) A, (double X, double Y, double? H) B, double Start)
        {
            /// <summary>The X difference from start to end.</summary>
            public double DX => B.X - A.X;

            /// <summary>The Y difference from start to end.</summary>
            public double DY => B.Y - A.Y;

            /// <summary>The segment's length.</summary>
            public double Length => Math.Sqrt((DX * DX) + (DY * DY));
        }
    }
}
