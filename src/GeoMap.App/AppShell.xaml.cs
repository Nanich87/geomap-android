namespace GeoMap.App
{
    using Microsoft.Maui.Controls;

    /// <summary>The app's navigation: the bottom tabs and the pages opened from them.</summary>
    public partial class AppShell : Shell
    {
        /// <summary>
        /// Builds the tabs and registers the routes of the pages that are pushed (calibration, data, layers, tracks, NTRIP…).
        /// </summary>
        public AppShell()
        {
            InitializeComponent();
            Routing.RegisterRoute("calibration", typeof(Views.CalibrationPage));
            Routing.RegisterRoute("ntrip", typeof(Views.NtripPage));
            Routing.RegisterRoute("import", typeof(Views.ImportPage));
            Routing.RegisterRoute("check", typeof(Views.CheckPage));
            Routing.RegisterRoute("data", typeof(Views.DataPage));
            Routing.RegisterRoute("layers", typeof(Views.LayersPage));
            Routing.RegisterRoute("tracks", typeof(Views.TracksPage));
            Routing.RegisterRoute("satellites", typeof(Views.SatellitesPage));
            Routing.RegisterRoute("compass", typeof(Views.CompassPage));
        }
    }
}
