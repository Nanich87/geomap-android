namespace GeoMap.App.Services
{
    using System.Threading.Tasks;
    using GeoMap.Presentation.Services;
    using Microsoft.Maui.Storage;

    /// <summary>The system's file picker.</summary>
    public sealed class MauiFilePickerService : IFilePickerService
    {
        /// <inheritdoc />
        public async Task<PickedFile?> PickFileAsync(string title)
        {
            var file = await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = title });
            return file is null ? null : new PickedFile(file.FileName, file.OpenReadAsync);
        }
    }
}
