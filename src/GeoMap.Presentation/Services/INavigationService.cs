namespace GeoMap.Presentation.Services
{
    using System.Threading.Tasks;

    /// <summary>Moves between the app's pages.</summary>
    public interface INavigationService
    {
        /// <summary>Opens a page by its route.</summary>
        /// <param name="route">The route, e.g. "//map" for a tab or "ntrip" for a page on top of the current one.</param>
        /// <returns>A task that completes when the page is shown.</returns>
        public Task GoToAsync(string route);
    }
}
