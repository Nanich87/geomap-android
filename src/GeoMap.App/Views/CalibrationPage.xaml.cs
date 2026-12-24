namespace GeoMap.App.Views
{
    using GeoMap.Presentation.ViewModels;
    using Microsoft.Maui.Controls;

    /// <summary>The site calibration page.</summary>
    public partial class CalibrationPage : ContentPage
    {
        private readonly CalibrationViewModel viewModel;

        /// <summary>Creates the page with its view model.</summary>
        /// <param name="viewModel">The page's view model.</param>
        /// <param name="geoid">The view model of the geoid model section.</param>
        public CalibrationPage(CalibrationViewModel viewModel, GeoidViewModel geoid)
        {
            InitializeComponent();
            BindingContext = this.viewModel = viewModel;
            GeoidSection.BindingContext = geoid;
        }

        /// <summary>Saves the system name when the field loses focus.</summary>
        /// <param name="sender">The entry.</param>
        /// <param name="e">Not used.</param>
        private void OnSystemNameUnfocused(object? sender, FocusEventArgs e)
        {
            viewModel.SaveSystemNameCommand.Execute(null);
        }
    }
}
