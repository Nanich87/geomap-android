namespace GeoMap.Core.Survey
{
    /// <summary>How a point is recorded: number of epochs and the quality an epoch needs.</summary>
    public sealed record RecordingOptions
    {
        /// <summary>Accepted epochs to average. 1 records a single epoch.</summary>
        public int Epochs { get; init; } = 5;

        /// <summary>The worst fix an epoch may have.</summary>
        public MinimumFix MinimumFix { get; init; } = MinimumFix.RtkFixed;

        /// <summary>Reject epochs with a larger GST horizontal accuracy (metres). Null: no limit.</summary>
        public double? MaxHorizontalAccuracy { get; init; }

        /// <summary>Antenna height above the mark, metres (to the antenna reference point / phase centre).</summary>
        public double AntennaHeight { get; init; }
    }
}
