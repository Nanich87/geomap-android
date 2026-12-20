namespace GeoMap.Presentation.Services
{
    using System.Threading.Tasks;

    /// <summary>Lets the user choose a file on the device.</summary>
    public interface IFilePickerService
    {
        /// <summary>Shows the system's file picker.</summary>
        /// <param name="title">The picker's title.</param>
        /// <returns>The chosen file, or null when the user cancelled.</returns>
        public Task<PickedFile?> PickFileAsync(string title);
    }
}
