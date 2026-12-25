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
                    a.Colour = this.viewModel.DistanceColor;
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

        /// <summary>In landscape the full-screen arrow and numbers sit side by side, so they fit without scrolling.</summary>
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
            var size = landscape ? Math.Clamp(height - 110, 140, 300) : 300;
            BigArrow.WidthRequest = size;
            BigArrow.HeightRequest = size;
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
