namespace GeoMap.Presentation.Services
{
    using GeoMap.Core.Gnss;
    using GeoMap.Core.Stakeout;

    /// <summary>
    /// The stakeout state for the UI: the solution, its system, heights and where the heading came from. With a line
    /// and no point target, <see cref="Solution"/> leads to the nearest point on the line.
    /// </summary>
    /// <param name="Solution">Where to go.</param>
    /// <param name="InLocalSystem">Whether the values are in the local system.</param>
    /// <param name="HeadingSource">Where the heading comes from, if any.</param>
    /// <param name="Snapshot">The epoch it was computed from.</param>
    /// <param name="CurrentGridX">The current CCS2005 X.</param>
    /// <param name="CurrentGridY">The current CCS2005 Y.</param>
    /// <param name="Line">Where the position is relative to the staked-out line, when there is one.</param>
    public sealed record StakeoutState(
        StakeoutSolution Solution,
        bool InLocalSystem,
        HeadingSource HeadingSource,
        GnssSnapshot Snapshot,
        double CurrentGridX,
        double CurrentGridY,
        LineStakeoutSolution? Line = null);
}
