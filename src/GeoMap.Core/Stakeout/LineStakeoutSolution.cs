namespace GeoMap.Core.Stakeout
{
    /// <summary>The current position relative to a staked-out line, in one plane system (grid or local).</summary>
    public sealed record LineStakeoutSolution
    {
        /// <summary>
        /// The chainage of the position's foot on the line, metres from the first vertex. Negative before the start
        /// and above <see cref="Length"/> past the end of an open line.
        /// </summary>
        public double Station { get; init; }

        /// <summary>The distance from the line, metres: positive to the right of the line's direction, negative to the left.</summary>
        public double Offset { get; init; }

        /// <summary>The line's whole length, metres (with the closing segment of a polygon).</summary>
        public double Length { get; init; }

        /// <summary>The length still ahead along the line, metres; negative past the end.</summary>
        public double ToEnd => Length - Station;

        /// <summary>The index of the nearest segment, from 0.</summary>
        public int Segment { get; init; }

        /// <summary>How many segments the line has.</summary>
        public int SegmentCount { get; init; }

        /// <summary>Whether the foot is on the line or on the extension of its first or last segment.</summary>
        public LinePosition Position { get; init; }

        /// <summary>The X of the nearest point on the line (or its extension), metres.</summary>
        public double NearestX { get; init; }

        /// <summary>The Y of the nearest point on the line (or its extension), metres.</summary>
        public double NearestY { get; init; }

        /// <summary>The azimuth of the nearest segment, degrees clockwise from north.</summary>
        public double SegmentAzimuth { get; init; }

        /// <summary>The design height at the foot, from the heights of the segment's ends; null when one is unknown or off the line.</summary>
        public double? DesignH { get; init; }
    }
}
