namespace GeoMap.App.Views
{
    using System;
    using System.Linq;
    using GeoMap.App.Services;
    using Microsoft.Maui;
    using Microsoft.Maui.Controls;

    /// <summary>The map page's layout: landscape, narrow screens and large text.</summary>
    public partial class MapPage
    {
        // Two button columns with their margins: 16 + 76 + 14 + 56, and a gap.
        private const double ButtonColumnsWidth = 180;

        // The width of "4731737.925", "319772.078" and "550.003" with the panel's 15 pt font, and of all three.
        private const double XWidth = 89;
        private const double YWidth = 80;
        private const double HeightWidth = 60;
        private const double CoordinatesWidth = XWidth + YWidth + HeightWidth;

        private bool? twoColumns;

        /// <summary>Lays the page out for its new size.</summary>
        /// <param name="width">The page's width.</param>
        /// <param name="height">The page's height.</param>
        protected override void OnSizeAllocated(double width, double height)
        {
            base.OnSizeAllocated(width, height);
            if (width <= 0 || height <= 0)
            {
                return;
            }

            // The panel ends where the button columns start, whatever the screen's width.
            var isLandscape = width > height;
            StatusPanel.Margin = new Thickness(8, 8, isLandscape ? ButtonColumnsWidth : 8, 8);
            FitCoordinates(width - StatusPanel.Margin.HorizontalThickness - StatusPanel.Padding.HorizontalThickness);
            FitButtons();
        }

        /// <summary>The height of the map buttons with their margin.</summary>
        /// <param name="two">Whether they are in two columns.</param>
        /// <param name="compact">Whether they are the smaller ones.</param>
        /// <returns>The height.</returns>
        private static double ButtonsHeight(bool two, bool compact)
        {
            var (button, main, spacing, margin) = compact ? (48, 60, 6, 16) : (56, 76, 14, 24);
            return margin + (two ? (4 * button) + (3 * spacing) : (6 * button) + main + (6 * spacing));
        }

        /// <summary>Makes a round button larger or smaller.</summary>
        /// <param name="button">The button.</param>
        /// <param name="diameter">Its new diameter.</param>
        private static void SetDiameter(Button button, int diameter)
        {
            button.MinimumHeightRequest = diameter;
            button.WidthRequest = diameter;
            button.HeightRequest = diameter;
            button.CornerRadius = diameter / 2;
        }

        /// <summary>Keeps the buttons clear of the status panel, folded or not: the compass just under it.</summary>
        private void OnStatusPanelResized()
        {
            CompassButton.Margin = new Thickness(16, StatusPanel.Y + StatusPanel.Height + 12, 0, 0);
            FitButtons();
        }

        /// <summary>
        /// Shows the coordinates to the millimetre whatever the screen and the text size: first the columns take only
        /// the width they need, then the font gets smaller.
        /// </summary>
        /// <param name="width">The width inside the panel.</param>
        private void FitCoordinates(double width)
        {
            var available = width - (2 * PanelGrid.ColumnSpacing);
            var scale = ScreenText.Scale;
            var equal = available / 3 >= XWidth * scale;
            PanelGrid.ColumnDefinitions = equal
                ? [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)]
                :
                [
                    new ColumnDefinition(new GridLength(XWidth, GridUnitType.Star)),
                    new ColumnDefinition(new GridLength(YWidth, GridUnitType.Star)),
                    new ColumnDefinition(new GridLength(HeightWidth, GridUnitType.Star)),
                ];

            // An eighth to spare: a cut last digit would look like a complete, wrong number.
            var size = Math.Min(15, 15 * available / (CoordinatesWidth * scale * 1.125));
            foreach (var label in new[] { XValue, YValue, HeightValue })
            {
                label.FontSize = size;
            }

            foreach (var label in new[] { AccuracyValue, SatellitesValue, CorrectionsValue })
            {
                label.FontSize = Math.Min(13, size);
            }
        }

        /// <summary>
        /// Chooses the size and the columns of the map buttons so they do not cover the status panel: normal, then
        /// smaller (still 48 dp to touch), then in two columns.
        /// </summary>
        private void FitButtons()
        {
            if (MapHost.Width <= 0 || MapHost.Height <= 0)
            {
                return;
            }

            var isLandscape = MapHost.Width > MapHost.Height;
            var available = isLandscape ? MapHost.Height : MapHost.Height - StatusPanel.Y - StatusPanel.Height - 8;
            var compact = available < ButtonsHeight(isLandscape, false);
            var two = isLandscape || available < ButtonsHeight(false, true);

            foreach (var button in new[] { LayersButton, MeasureButton, DrawButton, ZoomButton, TrackButton, FollowButton })
            {
                SetDiameter(button, compact ? 48 : 56);
            }

            SetDiameter(RecordButton, compact ? 60 : 76);
            Fabs.RowSpacing = compact ? 6 : 14;
            Fabs.Margin = new Thickness(0, 0, 16, compact ? 16 : 24);
            if (two == twoColumns)
            {
                return;
            }

            twoColumns = two;
            ArrangeButtons(two);
            var bars = new Thickness(8, 0, two ? ButtonColumnsWidth : 100, 24);
            DrawBar.Margin = bars;
            MeasureBar.Margin = bars;
        }

        /// <summary>
        /// One column of seven buttons is taller than a phone in landscape: then the first four go in a column on the
        /// left and the other three, with the record button at the bottom, on the right.
        /// </summary>
        /// <param name="two">Whether to use two columns.</param>
        private void ArrangeButtons(bool two)
        {
            Button[] left = [LayersButton, MeasureButton, DrawButton, ZoomButton];
            Button[] right = [TrackButton, FollowButton, RecordButton];
            var rows = two ? left.Length : left.Length + right.Length;
            Fabs.RowDefinitions = [.. Enumerable.Range(0, rows).Select(_ => new RowDefinition(GridLength.Auto))];
            Fabs.ColumnDefinitions = two
                ? [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)]
                : [new ColumnDefinition(GridLength.Auto)];

            for (var i = 0; i < left.Length; i++)
            {
                Grid.SetColumn(left[i], 0);
                Grid.SetRow(left[i], i);
            }

            for (var i = 0; i < right.Length; i++)
            {
                Grid.SetColumn(right[i], two ? 1 : 0);
                Grid.SetRow(right[i], two ? rows - right.Length + i : left.Length + i);
            }
        }
    }
}
