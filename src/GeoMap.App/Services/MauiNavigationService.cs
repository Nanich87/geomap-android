namespace GeoMap.App.Services
{
    using System.Threading.Tasks;
    using GeoMap.Presentation.Services;
    using Microsoft.Maui.Controls;

    /// <summary>Navigation through the shell's routes.</summary>
    public sealed class MauiNavigationService : INavigationService
    {
        /// <inheritdoc />
        public Task GoToAsync(string route)
        {
            return Shell.Current.GoToAsync(route);
        }
    }
}
