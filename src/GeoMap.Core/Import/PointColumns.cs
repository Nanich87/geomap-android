namespace GeoMap.Core.Import
{
    /// <summary>Which column of a point file holds what, counted from 0; null when the file does not have it.</summary>
    /// <param name="Name">The point's name.</param>
    /// <param name="X">X (north).</param>
    /// <param name="Y">Y (east).</param>
    /// <param name="H">The height.</param>
    /// <param name="Code">The code.</param>
    public sealed record PointColumns(int? Name, int? X, int? Y, int? H, int? Code);
}
