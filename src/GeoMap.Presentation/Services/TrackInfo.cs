namespace GeoMap.Presentation.Services
{
    using System;

    /// <summary>A saved track file.</summary>
    /// <param name="FilePath">The GPX file.</param>
    /// <param name="Name">The name shown, from the file name.</param>
    /// <param name="Modified">When the file last changed.</param>
    /// <param name="Size">The file's size, bytes.</param>
    public sealed record TrackInfo(string FilePath, string Name, DateTime Modified, long Size);
}
