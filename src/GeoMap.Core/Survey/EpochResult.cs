namespace GeoMap.Core.Survey
{
    /// <summary>What happened to one epoch offered to the averager.</summary>
    public enum EpochResult
    {
        Accepted,
        RejectedNoPosition,
        RejectedFix,
        RejectedAccuracy,
    }
}
