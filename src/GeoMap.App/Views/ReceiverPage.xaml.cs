using GeoMap.App.ViewModels;
using Microsoft.Maui.Controls;

namespace GeoMap.App.Views
{
    /// <summary>The receiver page: paired devices, connection and the NMEA log.</summary>
    public partial class ReceiverPage : ContentPage
    {
        private readonly ReceiverViewModel viewModel;

        /// <summary>Creates the page with its view model.</summary>
        public ReceiverPage(ReceiverViewModel viewModel)
        {
            InitializeComponent();
            BindingContext = this.viewModel = viewModel;
        }

        /// <summary>Lists the paired devices the first time.</summary>
        protected override void OnAppearing()
        {
            base.OnAppearing();
            if (!viewModel.IsConnected && viewModel.Devices.Count == 0)
            {
                viewModel.RefreshCommand.Execute(null);
            }
        }
    }
}
