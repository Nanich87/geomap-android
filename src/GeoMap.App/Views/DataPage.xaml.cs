using GeoMap.App.ViewModels;
using Microsoft.Maui.Controls;

namespace GeoMap.App.Views
{
    /// <summary>The page with the project's points, lines and polygons.</summary>
    public partial class DataPage : ContentPage
    {
        /// <summary>Creates the page with its view model.</summary>
        public DataPage(DataViewModel viewModel)
        {
            InitializeComponent();
            BindingContext = viewModel;
        }
    }
}
