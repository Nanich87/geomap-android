namespace GeoMap.Core.Stakeout
{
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
        /// <param name="tolerance">The allowed horizontal distance, metres.</param>
        /// <returns>True when the horizontal distance is not above the tolerance.</returns>
        public bool IsWithin(double tolerance)
        {
            return Distance <= tolerance;
        }
    }
}
