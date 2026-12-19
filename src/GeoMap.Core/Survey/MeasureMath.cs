using System;
using System.Collections.Generic;
using System.Linq;
using GeoMap.Core.Stakeout;

namespace GeoMap.Core.Survey
{
    /// <summary>What the measuring tool measures.</summary>
    public enum MeasureMode
    {
        Distance,
        Area,
        Angle,
    }

    /// <summary>A measured vertex in a plane where X is north and Y is east. H is known only for surveyed points.</summary>
    public readonly record struct MeasureVertex(double X, double Y, double? H = null);

    /// <summary>Plane geometry for the map measuring tools.</summary>
    public static class MeasureMath
    {
        /// <summary>Grid bearing from a to b, clockwise from north, 0–360°.</summary>
        public static double Azimuth(MeasureVertex a, MeasureVertex b)
        {
            return StakeoutMath.Normalize360(Math.Atan2(b.Y - a.Y, b.X - a.X) * 180 / Math.PI);
        }

        /// <summary>
        /// Distance, azimuth and, when both heights are known, height difference, slope distance and grade from A to B.
        /// </summary>
        public static MeasureSegment Segment(MeasureVertex a, MeasureVertex b)
        {
            var d = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
            double? dh = a.H is { } ha && b.H is { } hb ? hb - ha : null;
            return new MeasureSegment(
                d,
                Azimuth(a, b),
                dh,
                dh is { } v ? Math.Sqrt(d * d + v * v) : null,
                dh is { } g && d > 1e-9 ? g / d * 100 : null);
        }

        /// <summary>Null when an arm has no length.</summary>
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
        public static double Length(IReadOnlyList<MeasureVertex> v, bool closed)
        {
            return FeatureGeometry.Length(v.Select(p => (p.X, p.Y)).ToList(), closed);
        }

        /// <summary>Area of the polygon through the vertices, square metres.</summary>
        public static double Area(IReadOnlyList<MeasureVertex> v)
        {
            return FeatureGeometry.Area(v.Select(p => (p.X, p.Y)).ToList());
        }

        /// <summary>Degrees as d°mm′ss″, seconds rounded to whole.</summary>
        public static string ToDms(double degrees)
        {
            var totalSeconds = (long)Math.Round(Math.Abs(degrees) * 3600);
            var d = totalSeconds / 3600;
            var m = totalSeconds / 60 % 60;
            var s = totalSeconds % 60;
            return $"{(degrees < 0 ? "-" : "")}{d}°{m:00}′{s:00}″";
        }

        /// <summary>Whether two vertices are at the same place.</summary>
        private static bool Same(MeasureVertex p, MeasureVertex q)
        {
            return Math.Abs(p.X - q.X) < 1e-9 && Math.Abs(p.Y - q.Y) < 1e-9;
        }
    }

    /// <summary>
    /// One measured segment: horizontal distance (m), azimuth (degrees), height difference, slope distance and grade
    /// (%).
    /// </summary>
    public sealed record MeasureSegment(double Distance, double AzimuthDegrees, double? DeltaH, double? SlopeDistance, double? GradePercent);

    /// <summary>The angle at B from A to C: <see cref="Clockwise"/> is the horizontal angle a total station reads
    /// (backsight A, foresight C); <see cref="Interior"/> is the smaller of the two, 0–180°.</summary>
    public sealed record MeasureAngle(double Clockwise, double Interior);
}
