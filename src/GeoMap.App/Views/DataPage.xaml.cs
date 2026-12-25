namespace GeoMap.App.Views
{
    using GeoMap.App.Services;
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

        /// <summary>Makes the text of the three filter buttons smaller when it does not fit in one row.</summary>
        /// <param name="width">The page's width.</param>
        /// <param name="height">The page's height.</param>
        protected override void OnSizeAllocated(double width, double height)
        {
            base.OnSizeAllocated(width, height);
            if (width <= 0)
            {
                return;
            }

            // The three texts with two-digit counts are about 230 wide with normal text, the padding and gaps 60.
            var size = (230 * ScreenText.Scale) + 60 <= width ? 13 : 11;
            foreach (var button in new[] { PointsButton, LinesButton, PolygonsButton })
            {
                button.FontSize = size;
            }
        }
    }
}
