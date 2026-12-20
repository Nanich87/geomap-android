namespace GeoMap.Presentation.Services
{
    using System.Threading.Tasks;

    /// <summary>Hands a file to another app: e-mail, messaging, cloud storage.</summary>
    public interface IShareService
    {
        /// <summary>Shows the system's share sheet for a file.</summary>
        /// <param name="path">The file.</param>
        /// <param name="title">The title of the share sheet.</param>
        /// <param name="contentType">The file's MIME type, e.g. "text/plain".</param>
        /// <returns>A task that completes when the sheet is shown.</returns>
        public Task ShareFileAsync(string path, string title, string contentType);
    }
}
