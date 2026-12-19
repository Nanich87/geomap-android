namespace GeoMap.Presentation.Services
{
    using System;

    /// <summary>A project file in the list: path, name, number of points and last change.</summary>
    /// <param name="FilePath">The project file.</param>
    /// <param name="Name">The project's name.</param>
    /// <param name="PointCount">The number of points.</param>
    /// <param name="Modified">When the file last changed.</param>
    public sealed record ProjectInfo(string FilePath, string Name, int PointCount, DateTime Modified);
}
