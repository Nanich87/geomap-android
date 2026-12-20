namespace GeoMap.App.Views
{
    using GeoMap.Presentation.ViewModels;
    using Microsoft.Maui;
    using Microsoft.Maui.Controls;

    /// <summary>The base map and layers page.</summary>
    public partial class LayersPage : ContentPage
    {
        private readonly LayersViewModel viewModel;

        /// <summary>Creates the page with its view model.</summary>
        /// <param name="viewModel">The page's view model.</param>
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

        /// <summary>
        /// In landscape the base map goes in a column on the left and the layers with the cache on the right, so the
        /// list keeps its height.
        /// </summary>
        /// <param name="width">The page's width.</param>
        /// <param name="height">The page's height.</param>
        protected override void OnSizeAllocated(double width, double height)
        {
            base.OnSizeAllocated(width, height);
            if (width <= 0 || height <= 0)
            {
                return;
            }

            var landscape = width > height;
            Root.ColumnDefinitions = landscape
                ? [new ColumnDefinition(new GridLength(2, GridUnitType.Star)), new ColumnDefinition(new GridLength(3, GridUnitType.Star))]
                : [new ColumnDefinition(GridLength.Star)];
            Grid.SetColumn(LayersPanel, landscape ? 1 : 0);
            Grid.SetRow(LayersPanel, landscape ? 0 : 2);
            Grid.SetRowSpan(LayersPanel, landscape ? 3 : 1);
            Grid.SetColumn(CacheRow, landscape ? 1 : 0);
            LayersPanel.Margin = landscape ? new Thickness(0) : new Thickness(0, 8, 0, 0);
        }
    }
}
