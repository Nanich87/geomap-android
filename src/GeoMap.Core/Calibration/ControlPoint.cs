namespace GeoMap.Core.Calibration
{
    /// <summary>
    /// One control point: where GNSS measured it (source, CCS2005 and ellipsoidal height) and its known
    /// coordinates in the local system (target). Known values may be missing, e.g. a benchmark with height only.
    /// </summary>
    public sealed record ControlPoint
    {
        /// <summary>The point's id in the project.</summary>
        public long Id { get; init; }

        /// <summary>The point's name.</summary>
        public required string Name { get; init; }

        /// <summary>Measured CCS2005 X (north), metres.</summary>
        public double SourceX { get; init; }

        /// <summary>Measured CCS2005 Y (east), metres.</summary>
        public double SourceY { get; init; }

        /// <summary>Measured height (ellipsoidal or the receiver's), metres.</summary>
        public double? SourceH { get; init; }

        /// <summary>Known local X (north), metres; null when only the height is known.</summary>
        public double? TargetX { get; init; }

        /// <summary>Known local Y (east), metres.</summary>
        public double? TargetY { get; init; }

        /// <summary>Known local height, metres; null when only the position is known.</summary>
        public double? TargetH { get; init; }

        /// <summary>Whether the user includes the point in the horizontal fit.</summary>
        public bool UseHorizontal { get; init; } = true;

        /// <summary>Whether the user includes the point in the height fit.</summary>
        public bool UseVertical { get; init; } = true;

        /// <summary>Whether the point takes part in the horizontal fit: included and with a known local X/Y.</summary>
        public bool CanUseHorizontal => UseHorizontal && TargetX is not null && TargetY is not null;

        /// <summary>Whether the point takes part in the height fit: included and with both heights.</summary>
        public bool CanUseVertical => UseVertical && TargetH is not null && SourceH is not null;
    }
}
