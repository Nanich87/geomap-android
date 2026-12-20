namespace GeoMap.Presentation.Services
{
    using System;
    using System.IO;
    using System.Threading.Tasks;

    /// <summary>A file the user chose; it may live outside the app, so it is read through a stream.</summary>
    /// <param name="FileName">The file's name.</param>
    /// <param name="OpenReadAsync">Opens the file for reading.</param>
    public sealed record PickedFile(string FileName, Func<Task<Stream>> OpenReadAsync);
}
