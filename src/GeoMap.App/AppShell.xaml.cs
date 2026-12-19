using Microsoft.Maui.Controls;

namespace GeoMap.App
{
    /// <summary>The app's navigation: the bottom tabs and the pages opened from them.</summary>
    public partial class AppShell : Shell
    {
        /// <summary>
        /// Builds the tabs and registers the routes of the pages that are pushed (calibration, data, layers, NTRIP…).
        /// </summary>
        public AppShell()
        {
            InitializeComponent();
            Routing.RegisterRoute("calibration", typeof(Views.CalibrationPage));
            Routing.RegisterRoute("ntrip", typeof(Views.NtripPage));
            Routing.RegisterRoute("data", typeof(Views.DataPage));
            Routing.RegisterRoute("layers", typeof(Views.LayersPage));
        }
    }
}
