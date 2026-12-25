namespace GeoMap.Core.Import
{
    using System.Collections.Generic;

    /// <summary>A line of a point file, split into its columns.</summary>
    /// <param name="Line">The line's number in the file, from 1.</param>
    /// <param name="Fields">The columns, without quotes and outer spaces.</param>
    public sealed record PointRow(int Line, IReadOnlyList<string> Fields);
}
