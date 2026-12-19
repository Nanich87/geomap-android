namespace GeoMap.Core.Stakeout
{
    using System;

    /// <summary>Plane geometry for staking out a point.</summary>
    public static class StakeoutMath
    {
        /// <summary>
        /// Where to go from the current position to the target; with a <paramref name="heading"/> also forward/right
        /// offsets.
        /// </summary>
        /// <param name="currentX">The current X (north), metres.</param>
        /// <param name="currentY">The current Y (east), metres.</param>
        /// <param name="currentH">The current height, when known.</param>
        /// <param name="targetX">The target's X.</param>
        /// <param name="targetY">The target's Y.</param>
        /// <param name="targetH">The target's height, when known.</param>
        /// <param name="heading">The grid heading of the user, degrees, when known.</param>
        /// <returns>The distance, bearing, coordinate differences and the forward/right split.</returns>
        public static StakeoutSolution Solve(
            double currentX,
            double currentY,
            double? currentH,
            double targetX,
            double targetY,
            double? targetH,
            double? heading = null)
        {
            var dx = targetX - currentX;
            var dy = targetY - currentY;
            var distance = Math.Sqrt((dx * dx) + (dy * dy));

            double? azimuth = distance < 1e-9 ? null : Normalize360(Math.Atan2(dy, dx) * 180 / Math.PI);

            double? relative = null, forward = null, right = null;
            if (heading is double hd)
            {
                var h = hd * Math.PI / 180;

                // Rotate (north, east) into (forward, right).
                forward = (dx * Math.Cos(h)) + (dy * Math.Sin(h));
                right = (-dx * Math.Sin(h)) + (dy * Math.Cos(h));
                if (azimuth is double az)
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
                DeltaH = targetH is double th && currentH is double ch ? th - ch : null,
            };
        }

        /// <summary>Degrees to gon (grads): 360° = 400ᵍ.</summary>
        /// <param name="degrees">The angle in degrees.</param>
        /// <returns>The angle in gon.</returns>
        public static double DegreesToGon(double degrees)
        {
            return degrees * 400.0 / 360.0;
        }

        /// <summary>An angle in degrees brought into 0–360.</summary>
        /// <param name="degrees">Any angle in degrees.</param>
        /// <returns>The same direction as an angle from 0 up to 360.</returns>
        public static double Normalize360(double degrees)
        {
            var d = degrees % 360;
            return d < 0 ? d + 360 : d;
        }

        /// <summary>An angle in degrees brought into −180–180.</summary>
        /// <param name="degrees">Any angle in degrees.</param>
        /// <returns>The same direction as an angle from −180 up to 180.</returns>
        public static double Normalize180(double degrees)
        {
            var d = Normalize360(degrees);
            return d > 180 ? d - 360 : d;
        }
    }
}
