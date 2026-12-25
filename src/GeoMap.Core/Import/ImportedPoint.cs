namespace GeoMap.Core.Import
{
    /// <summary>A point read from a file, in the file's own coordinate system.</summary>
    /// <param name="Line">The line's number in the file, from 1.</param>
    /// <param name="Name">The name; null when the file has none.</param>
    /// <param name="X">X (north), metres.</param>
    /// <param name="Y">Y (east), metres.</param>
    /// <param name="H">The height, if any, metres.</param>
    /// <param name="Code">The code, if any.</param>
    public sealed record ImportedPoint(int Line, string? Name, double X, double Y, double? H, string? Code);
}
