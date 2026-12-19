using Microsoft.Maui;
using Microsoft.Maui.Controls;

namespace GeoMap.App
{
    /// <summary>The MAUI application: styles and the main window.</summary>
    public partial class App : Application
    {
        /// <summary>Loads the app resources (colours, styles).</summary>
        public App()
        {
            InitializeComponent();
        }

        /// <summary>The single window with the shell.</summary>
        protected override Window CreateWindow(IActivationState? activationState)
        {
            return new(new AppShell()) { Title = "GeoMap" };
        }
    }
}
