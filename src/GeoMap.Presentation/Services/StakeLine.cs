namespace GeoMap.Presentation.Services
{
    using System.Collections.Generic;

    /// <summary>A line or polygon boundary to stake out, its vertices kept in grid (CCS2005) terms.</summary>
    /// <param name="Name">The line's name.</param>
    /// <param name="Vertices">The vertices in order; a polygon is not closed by repeating the first.</param>
    /// <param name="Closed">Whether the line is a polygon boundary: the last vertex joins the first.</param>
    public sealed record StakeLine(string Name, IReadOnlyList<StakeTarget> Vertices, bool Closed);
}
