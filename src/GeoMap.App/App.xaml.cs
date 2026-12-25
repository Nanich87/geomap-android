namespace GeoMap.App
{
    using GeoMap.App.Services;
    using Microsoft.Maui;
    using Microsoft.Maui.Controls;

    /// <summary>The MAUI application: styles and the main window.</summary>
    public partial class App : Application
    {
        private readonly CompassWatch compass;

        /// <summary>Loads the app resources (colours, styles).</summary>
        /// <param name="compass">The phone's compass, told which page is in front.</param>
        public App(CompassWatch compass)
        {
            this.compass = compass;
            InitializeComponent();
        }

        /// <summary>The single window with the shell.</summary>
        /// <param name="activationState">Not used.</param>
        /// <returns>The window.</returns>
        protected override Window CreateWindow(IActivationState? activationState)
        {
            var shell = new AppShell();
            shell.Navigated += (_, _) => compass.SetFrontPage(shell.CurrentPage);

            var window = new Window(shell) { Title = "GeoMap" };
            window.Stopped += (_, _) => compass.SetFrontPage(null);
            window.Resumed += (_, _) => compass.SetFrontPage(shell.CurrentPage);
            return window;
        }
    }
}
