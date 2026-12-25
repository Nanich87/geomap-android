namespace GeoMap.App.Views
{
    using GeoMap.Presentation.ViewModels;
    using Microsoft.Maui.Controls;

    /// <summary>The page for importing points from a CSV or TXT file.</summary>
    public partial class ImportPage : ContentPage
    {
        /// <summary>Creates the page with its view model.</summary>
        /// <param name="viewModel">The page's view model.</param>
        public ImportPage(ImportViewModel viewModel)
        {
            InitializeComponent();
            BindingContext = viewModel;
        }
    }
}
