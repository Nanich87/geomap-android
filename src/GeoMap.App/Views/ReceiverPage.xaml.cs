namespace GeoMap.App.Views
{
    using GeoMap.Presentation.ViewModels;
    using Microsoft.Maui.Controls;

    /// <summary>The receiver page: USB, network and paired devices, connection and the NMEA log.</summary>
    public partial class ReceiverPage : ContentPage
    {
        private readonly ReceiverViewModel viewModel;

        /// <summary>Creates the page with its view model.</summary>
        /// <param name="viewModel">The page's view model.</param>
        public ReceiverPage(ReceiverViewModel viewModel)
        {
            InitializeComponent();
            BindingContext = this.viewModel = viewModel;
        }

        /// <summary>Lists the paired devices the first time, and the USB devices every time: one may have been plugged in.</summary>
        protected override void OnAppearing()
        {
            base.OnAppearing();
            if (!viewModel.IsConnected && viewModel.Devices.Count == 0)
            {
                viewModel.RefreshCommand.Execute(null);
            }
            else
            {
                viewModel.RefreshUsb();
            }
        }
    }
}
