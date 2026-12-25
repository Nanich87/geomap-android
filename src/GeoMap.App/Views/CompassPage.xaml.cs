namespace GeoMap.App.Views
{
    using GeoMap.App.Services;
    using GeoMap.Presentation.ViewModels;
    using Microsoft.Maui;
    using Microsoft.Maui.Controls;

    /// <summary>The compass page: a turning rose and the azimuth the phone points to.</summary>
    public partial class CompassPage : ContentPage, ICompassPage
    {
        private readonly CompassViewModel viewModel;
        private readonly CompassRose rose = new();

        /// <summary>Creates the page.</summary>
        /// <param name="viewModel">The page's view model.</param>
        public CompassPage(CompassViewModel viewModel)
        {
            InitializeComponent();
            BindingContext = this.viewModel = viewModel;
            Rose.Drawable = rose;
        }

        /// <summary>Says so when the phone has no compass.</summary>
        /// <param name="isAvailable">Whether the phone has one.</param>
        public void OnCompassStarted(bool isAvailable)
        {
            viewModel.SetAvailable(isAvailable);
        }

        /// <summary>Shows a reading and turns the rose.</summary>
        /// <param name="heading">The magnetic heading, degrees.</param>
        public void OnCompassReading(double heading)
        {
            viewModel.SetReading(heading);
            rose.Heading = viewModel.Heading;
            Rose.Invalidate();
        }

        /// <summary>Nothing to do: the last reading stays until the page closes.</summary>
        public void OnCompassStopped()
        {
        }

        /// <summary>In landscape the rose goes on the left and the numbers on the right.</summary>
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
                ? [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)]
                : [new ColumnDefinition(GridLength.Star)];
            Root.RowDefinitions = landscape
                ? [new RowDefinition(GridLength.Star)]
                : [new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto)];
            Grid.SetColumn(Numbers, landscape ? 1 : 0);
            Grid.SetRow(Numbers, landscape ? 0 : 1);
        }
    }
}
