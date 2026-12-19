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
        public CalibrationPage(CalibrationViewModel viewModel)
        {
            InitializeComponent();
            BindingContext = this.viewModel = viewModel;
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
