namespace GeoMap.Presentation.Services
{
    using GeoMap.Core.Gnss;
    using GeoMap.Core.Stakeout;

    /// <summary>
    /// The stakeout state for the UI: the solution, its system, heights and where the heading came from.
    /// </summary>
    /// <param name="Solution">Where to go.</param>
    /// <param name="InLocalSystem">Whether the values are in the local system.</param>
    /// <param name="HeadingSource">Where the heading comes from, if any.</param>
    /// <param name="Snapshot">The epoch it was computed from.</param>
    /// <param name="CurrentGridX">The current CCS2005 X.</param>
    /// <param name="CurrentGridY">The current CCS2005 Y.</param>
    public sealed record StakeoutState(
        StakeoutSolution Solution,
        bool InLocalSystem,
        HeadingSource HeadingSource,
        GnssSnapshot Snapshot,
        double CurrentGridX,
        double CurrentGridY);
}
