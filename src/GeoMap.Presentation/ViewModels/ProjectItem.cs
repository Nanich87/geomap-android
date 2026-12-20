namespace GeoMap.Presentation.ViewModels
{
    using GeoMap.Presentation.Resources;
    using GeoMap.Presentation.Services;

    /// <summary>One project in the list, marked when it is open.</summary>
    /// <param name="Info">The project.</param>
    /// <param name="IsCurrent">Whether it is open.</param>
    public sealed record ProjectItem(ProjectInfo Info, bool IsCurrent)
    {
        /// <summary>The project name.</summary>
        public string Name => Info.Name;

        /// <summary>The number of points and the last change.</summary>
        public string Details => $"{ProjectsViewModel.Points(Info.PointCount)} · {Info.Modified:dd.MM.yyyy HH:mm}";

        /// <summary>"● отворен" for the open project.</summary>
        public string Marker => IsCurrent ? Strings.OpenMarker : string.Empty;
    }
}
