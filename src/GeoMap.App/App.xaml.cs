namespace GeoMap.App
{
    using Microsoft.Maui;
    using Microsoft.Maui.Controls;

    /// <summary>The MAUI application: styles and the main window.</summary>
    public partial class App : Application
    {
        /// <summary>Loads the app resources (colours, styles).</summary>
        public App()
        {
            InitializeComponent();
        }

        /// <summary>The single window with the shell.</summary>
        /// <param name="activationState">Not used.</param>
        /// <returns>The window.</returns>
        protected override Window CreateWindow(IActivationState? activationState)
        {
            return new(new AppShell()) { Title = "GeoMap" };
        }
    }
}
