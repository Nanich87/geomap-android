namespace GeoMap.Core.Stakeout
{
    /// <summary>Where the current position projects onto a staked-out line.</summary>
    public enum LinePosition
    {
        /// <summary>Between the line's start and end.</summary>
        OnLine,

        /// <summary>Before the first vertex, on the extension of the first segment (open lines only).</summary>
        BeforeStart,

        /// <summary>Past the last vertex, on the extension of the last segment (open lines only).</summary>
        AfterEnd,
    }
}
