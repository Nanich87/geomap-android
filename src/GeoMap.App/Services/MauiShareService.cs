namespace GeoMap.App.Services
{
    using System.Threading.Tasks;
    using GeoMap.Presentation.Services;
    using Microsoft.Maui.ApplicationModel.DataTransfer;

    /// <summary>The system's share sheet.</summary>
    public sealed class MauiShareService : IShareService
    {
        /// <inheritdoc />
        public Task ShareFileAsync(string path, string title, string contentType)
        {
            return Share.Default.RequestAsync(new ShareFileRequest(title, new ShareFile(path, contentType)));
        }
    }
}
