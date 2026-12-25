namespace GeoMap.App.Views
{
    using System;
    using GeoMap.App.Services;
    using GeoMap.Presentation.ViewModels;
    using Microsoft.Maui;
    using Microsoft.Maui.Controls;

    /// <summary>The stakeout page.</summary>
    public partial class StakeoutPage : ContentPage, ICompassPage
    {
        // The page's and the guidance panel's padding, left and right.
        private const double PagePadding = 48;

        // The widths of "Напред 24.5 cm" beside the arrow and of "530.634 m" in full screen, with normal text.
        private const double NumbersWidth = 120;
        private const double DistanceWidth = 279;

        private readonly StakeoutViewModel viewModel;
        private readonly StakeoutArrow arrow = new();
        private readonly StakeoutArrow bigArrow = new();

        /// <summary>Creates the page and redraws the arrow when the view model changes.</summary>
        /// <param name="viewModel">The page's view model.</param>
        public StakeoutPage(StakeoutViewModel viewModel)
        {
            InitializeComponent();
            BindingContext = this.viewModel = viewModel;
            Arrow.Drawable = arrow;
            BigArrow.Drawable = bigArrow;
            this.viewModel.Redraw += (_, _) =>
            {
                foreach (var a in new[] { arrow, bigArrow })
                {
                    a.Angle = this.viewModel.ArrowAngle;
                    a.OnTarget = this.viewModel.OnTarget;
                    a.Colour = Converters.ReadableColorConverter.Adjust(this.viewModel.DistanceColor);
                }

                (this.viewModel.IsFocus ? BigArrow : Arrow).Invalidate();
            };
        }

        /// <summary>Nothing to do: without a compass the course over ground is still used while walking.</summary>
        /// <param name="isAvailable">Whether the phone has a compass.</param>
        public void OnCompassStarted(bool isAvailable)
        {
        }

        /// <summary>Passes the compass heading to the view model.</summary>
        /// <param name="heading">The magnetic heading, degrees.</param>
        public void OnCompassReading(double heading)
        {
            viewModel.SetCompass(heading);
        }

        /// <summary>Forgets the last heading.</summary>
        public void OnCompassStopped()
        {
            viewModel.SetCompass(null);
        }

        /// <summary>Fits the arrow and the numbers; in landscape the full-screen ones sit side by side, without scrolling.</summary>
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
            FocusGrid.ColumnDefinitions = landscape ? [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)] : [new ColumnDefinition(GridLength.Star)];
            FocusGrid.RowDefinitions = landscape ? [new RowDefinition(GridLength.Auto)] : [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto)];
            Grid.SetRow(FocusNumbers, landscape ? 0 : 1);
            Grid.SetColumn(FocusNumbers, landscape ? 1 : 0);

            // The arrow as big as the height allows, below the target line and the page's padding.
            var inner = width - PagePadding;
            var size = landscape ? Math.Clamp(height - 110, 140, 300) : Math.Min(300, inner);
            BigArrow.WidthRequest = size;
            BigArrow.HeightRequest = size;
            FocusDistance.FontSize = Math.Min(56, 56 * (landscape ? inner / 2 : inner) / (DistanceWidth * ScreenText.Scale));

            // The numbers come first: on a narrow screen or with large text the arrow gets smaller.
            var numbers = NumbersWidth * ScreenText.Scale;
            var half = (inner - GuidanceGrid.ColumnSpacing) / 2;
            var arrowSize = half >= Math.Max(160, numbers) ? 160 : Math.Clamp(inner - GuidanceGrid.ColumnSpacing - numbers, 90, 160);
            GuidanceGrid.ColumnDefinitions = [new ColumnDefinition(half >= Math.Max(160, numbers) ? GridLength.Star : new GridLength(arrowSize)), new ColumnDefinition(GridLength.Star)];
            Arrow.WidthRequest = arrowSize;
            Arrow.HeightRequest = arrowSize;
        }

        /// <summary>Opens the compass page.</summary>
        /// <param name="sender">The toolbar item.</param>
        /// <param name="e">Not used.</param>
        private async void OnCompassClicked(object? sender, EventArgs e)
        {
            await Shell.Current.GoToAsync("compass");
        }

        /// <summary>Saves the tolerance when the field loses focus.</summary>
        /// <param name="sender">The entry.</param>
        /// <param name="e">Not used.</param>
        private void OnToleranceUnfocused(object? sender, FocusEventArgs e)
        {
            viewModel.SaveToleranceCommand.Execute(null);
        }
    }
}
