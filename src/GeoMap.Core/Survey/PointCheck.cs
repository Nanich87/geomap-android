namespace GeoMap.Core.Survey
{
    using System;
    using GeoMap.Core.Gnss;

    /// <summary>
    /// A control measurement: a point with known coordinates, measured again. Both positions are in the same plane system
    /// (<see cref="System"/>), and the differences are measured minus known.
    /// </summary>
    public sealed record PointCheck
    {
        /// <summary>The check's id in the project.</summary>
        public long Id { get; init; }

        /// <summary>The known point's name.</summary>
        public required string PointName { get; init; }

        /// <summary>The system of the coordinates, e.g. "КС 2005" or the local system's name.</summary>
        public string System { get; init; } = string.Empty;

        /// <summary>The known X, metres.</summary>
        public double KnownX { get; init; }

        /// <summary>The known Y, metres.</summary>
        public double KnownY { get; init; }

        /// <summary>The known height, metres; null when there is none in the height system in use.</summary>
        public double? KnownH { get; init; }

        /// <summary>The measured X, metres.</summary>
        public double MeasuredX { get; init; }

        /// <summary>The measured Y, metres.</summary>
        public double MeasuredY { get; init; }

        /// <summary>The measured height of the ground, metres.</summary>
        public double? MeasuredH { get; init; }

        /// <summary>The largest horizontal difference allowed, metres.</summary>
        public double HorizontalTolerance { get; init; }

        /// <summary>The largest height difference allowed, metres.</summary>
        public double VerticalTolerance { get; init; }

        /// <summary>The antenna height used, metres.</summary>
        public double AntennaHeight { get; init; }

        /// <summary>The worst fix among the averaged epochs.</summary>
        public FixQuality Quality { get; init; }

        /// <summary>The number of averaged epochs.</summary>
        public int Epochs { get; init; }

        /// <summary>When the last epoch was measured.</summary>
        public DateTimeOffset MeasuredAt { get; init; }

        /// <summary>The corrections used; null without any, or for points measured before they were kept.</summary>
        public CorrectionInfo? Corrections { get; init; }

        /// <summary>The difference in X, metres.</summary>
        public double DeltaX => MeasuredX - KnownX;

        /// <summary>The difference in Y, metres.</summary>
        public double DeltaY => MeasuredY - KnownY;

        /// <summary>The difference in height, metres; null when one of the heights is missing.</summary>
        public double? DeltaH => MeasuredH - KnownH;

        /// <summary>The horizontal distance between the two positions, metres.</summary>
        public double Distance => Math.Sqrt((DeltaX * DeltaX) + (DeltaY * DeltaY));

        /// <summary>Whether the horizontal difference is allowed.</summary>
        public bool IsHorizontalWithin => Distance <= HorizontalTolerance;

        /// <summary>Whether the height difference is allowed; null when the heights cannot be compared.</summary>
        public bool? IsVerticalWithin => DeltaH is double dh ? Math.Abs(dh) <= VerticalTolerance : null;

        /// <summary>Whether everything that could be compared is within the tolerances.</summary>
        public bool IsWithin => IsHorizontalWithin && IsVerticalWithin != false;
    }
}
