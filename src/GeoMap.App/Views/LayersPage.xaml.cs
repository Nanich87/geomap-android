using GeoMap.App.ViewModels;
using Microsoft.Maui.Controls;

namespace GeoMap.App.Views
{
    /// <summary>The base map and layers page.</summary>
    public partial class LayersPage : ContentPage
    {
        private readonly LayersViewModel viewModel;

        /// <summary>Creates the page with its view model.</summary>
        public LayersPage(LayersViewModel viewModel)
        {
            InitializeComponent();
            BindingContext = this.viewModel = viewModel;
        }

        /// <summary>Shows the current cache sizes.</summary>
        protected override void OnAppearing()
        {
            base.OnAppearing();
            viewModel.RefreshCacheInfo();
        }
    }
}
