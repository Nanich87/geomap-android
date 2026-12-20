namespace GeoMap.App.Views
{
    using GeoMap.Presentation.ViewModels;
    using Microsoft.Maui.Controls;

    /// <summary>The NTRIP client page.</summary>
    public partial class NtripPage : ContentPage
    {
        private readonly NtripViewModel viewModel;

        /// <summary>Creates the page with its view model.</summary>
        /// <param name="viewModel">The page's view model.</param>
        public NtripPage(NtripViewModel viewModel)
        {
            InitializeComponent();
            BindingContext = this.viewModel = viewModel;
        }

        /// <summary>Loads the password and starts the statistics.</summary>
        protected override async void OnAppearing()
        {
            base.OnAppearing();
            await viewModel.OnAppearingAsync();
        }

        /// <summary>Stops the statistics.</summary>
        protected override void OnDisappearing()
        {
            base.OnDisappearing();
            viewModel.OnDisappearing();
        }
    }
}
