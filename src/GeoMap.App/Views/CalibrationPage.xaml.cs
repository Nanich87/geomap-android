using GeoMap.App.ViewModels;
using Microsoft.Maui.Controls;

namespace GeoMap.App.Views
{
    /// <summary>The site calibration page.</summary>
    public partial class CalibrationPage : ContentPage
    {
        private readonly CalibrationViewModel viewModel;

        /// <summary>Creates the page with its view model.</summary>
        public CalibrationPage(CalibrationViewModel viewModel)
        {
            InitializeComponent();
            BindingContext = this.viewModel = viewModel;
        }

        /// <summary>Saves the system name when the field loses focus.</summary>
        private void OnSystemNameUnfocused(object? sender, FocusEventArgs e)
        {
            viewModel.SaveSystemNameCommand.Execute(null);
        }
    }
}
