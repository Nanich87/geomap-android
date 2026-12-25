namespace GeoMap.Core.Survey
{
    /// <summary>Where the corrections of a measured point came from, and how fresh they were.</summary>
    public sealed record CorrectionInfo
    {
        /// <summary>The largest age of the corrections among the averaged epochs, seconds.</summary>
        public double? Age { get; init; }

        /// <summary>The reference station's ID, as the receiver reports it.</summary>
        public string? StationId { get; init; }

        /// <summary>The NTRIP mountpoint; null when the corrections did not come through the phone.</summary>
        public string? Mountpoint { get; init; }

        /// <summary>The distance to the reference station, metres.</summary>
        public double? Baseline { get; init; }

        /// <summary>Whether nothing is known.</summary>
        public bool IsEmpty => Age is null && StationId is null && Mountpoint is null && Baseline is null;
    }
}
