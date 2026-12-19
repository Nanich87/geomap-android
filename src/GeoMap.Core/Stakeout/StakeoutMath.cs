using System;

namespace GeoMap.Core.Stakeout
{
    /// <summary>Plane geometry for staking out a point.</summary>
    public static class StakeoutMath
    {
        /// <summary>
        /// Where to go from the current position to the target; with a <paramref name="heading"/> also forward/right
        /// offsets.
        /// </summary>
        public static StakeoutSolution Solve(
            double currentX, double currentY, double? currentH,
            double targetX, double targetY, double? targetH,
            double? heading = null)
        {
            var dx = targetX - currentX;
            var dy = targetY - currentY;
            var distance = Math.Sqrt(dx * dx + dy * dy);

            double? azimuth = distance < 1e-9 ? null : Normalize360(Math.Atan2(dy, dx) * 180 / Math.PI);

            double? relative = null, forward = null, right = null;
            if (heading is { } hd)
            {
                var h = hd * Math.PI / 180;
                // Rotate (north, east) into (forward, right).
                forward = dx * Math.Cos(h) + dy * Math.Sin(h);
                right = -dx * Math.Sin(h) + dy * Math.Cos(h);
                if (azimuth is { } az)
                {
                    relative = Normalize180(az - hd);
                }
            }

            return new StakeoutSolution
            {
                DeltaX = dx,
                DeltaY = dy,
                Distance = distance,
                Azimuth = azimuth,
                Heading = heading,
                RelativeBearing = relative,
                Forward = forward,
                Right = right,
                DeltaH = targetH is { } th && currentH is { } ch ? th - ch : null,
            };
        }

        /// <summary>Degrees to gon (grads): 360° = 400ᵍ.</summary>
        public static double DegreesToGon(double degrees)
        {
            return degrees * 400.0 / 360.0;
        }

        /// <summary>An angle in degrees brought into 0–360.</summary>
        public static double Normalize360(double degrees)
        {
            var d = degrees % 360;
            return d < 0 ? d + 360 : d;
        }

        /// <summary>An angle in degrees brought into −180–180.</summary>
        public static double Normalize180(double degrees)
        {
            var d = Normalize360(degrees);
            return d > 180 ? d - 360 : d;
        }
    }

    /// <summary>Where to go from the current position to the target, in one plane system (grid or local).</summary>
    public sealed record StakeoutSolution
    {
        /// <summary>Target minus current, metres. X is north, Y is east (geodetic axes).</summary>
        public double DeltaX { get; init; }

        /// <summary>Target minus current east coordinate (Y), metres.</summary>
        public double DeltaY { get; init; }

        /// <summary>Horizontal distance to the target, metres.</summary>
        public double Distance { get; init; }

        /// <summary>Azimuth to the target, degrees clockwise from north (0–360). Null when on the target.</summary>
        public double? Azimuth { get; init; }

        /// <summary>Heading used for the relative values, degrees; null if unknown.</summary>
        public double? Heading { get; init; }

        /// <summary>Target direction relative to the heading, degrees (−180..180, positive = to the right).</summary>
        public double? RelativeBearing { get; init; }

        /// <summary>Components along the heading: forward (positive ahead) and right (positive to the right), metres.</summary>
        public double? Forward { get; init; }

        /// <summary>How far the target is to the right of the walking direction, metres (negative = left).</summary>
        public double? Right { get; init; }

        /// <summary>Target height minus current ground height, metres: positive = fill (насип), negative = cut (изкоп).</summary>
        public double? DeltaH { get; init; }

        /// <summary>Whether the target is within <paramref name="tolerance"/> metres.</summary>
        public bool IsWithin(double tolerance)
        {
            return Distance <= tolerance;
        }
    }
}
