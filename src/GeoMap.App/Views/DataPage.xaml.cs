namespace GeoMap.App.Views
{
    using GeoMap.Presentation.ViewModels;
    using Microsoft.Maui.Controls;

    /// <summary>The page with the project's points, lines and polygons.</summary>
    public partial class DataPage : ContentPage
    {
        /// <summary>Creates the page with its view model.</summary>
        /// <param name="viewModel">The page's view model.</param>
        public DataPage(DataViewModel viewModel)
        {
            InitializeComponent();
            BindingContext = viewModel;
        }
    }
}
