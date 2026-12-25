namespace GeoMap.App.Views
{
    using System.Linq;
    using Microsoft.Maui;
    using Microsoft.Maui.Controls;

    /// <summary>The map page in landscape: two columns of buttons and a narrower status panel.</summary>
    public partial class MapPage
    {
        // Two button columns with their margins: 16 + 76 + 14 + 56, and a gap.
        private const double ButtonColumnsWidth = 180;

        private bool? landscape;

        /// <summary>Lays the page out for the new orientation.</summary>
        /// <param name="width">The page's width.</param>
        /// <param name="height">The page's height.</param>
        protected override void OnSizeAllocated(double width, double height)
        {
            base.OnSizeAllocated(width, height);
            if (width <= 0 || height <= 0)
            {
                return;
            }

            var isLandscape = width > height;
            if (isLandscape == landscape)
            {
                return;
            }

            landscape = isLandscape;
            ArrangeButtons(isLandscape);

            // The panel ends where the button columns start, whatever the screen's width.
            StatusPanel.Margin = new Thickness(8, 8, isLandscape ? ButtonColumnsWidth : 8, 8);
            var bars = new Thickness(8, 0, isLandscape ? ButtonColumnsWidth : 100, 24);
            DrawBar.Margin = bars;
            MeasureBar.Margin = bars;
        }

        /// <summary>Keeps the compass button just under the status panel, folded or not.</summary>
        private void PlaceCompassButton()
        {
            CompassButton.Margin = new Thickness(16, StatusPanel.Y + StatusPanel.Height + 12, 0, 0);
        }

        /// <summary>
        /// One column of seven buttons is taller than a phone in landscape: there the first four go in a column on the
        /// left and the other three, with the record button at the bottom, on the right.
        /// </summary>
        /// <param name="isLandscape">Whether the page is wider than tall.</param>
        private void ArrangeButtons(bool isLandscape)
        {
            Button[] left = [LayersButton, MeasureButton, DrawButton, ZoomButton];
            Button[] right = [TrackButton, FollowButton, RecordButton];
            var rows = isLandscape ? left.Length : left.Length + right.Length;
            Fabs.RowDefinitions = [.. Enumerable.Range(0, rows).Select(_ => new RowDefinition(GridLength.Auto))];
            Fabs.ColumnDefinitions = isLandscape
                ? [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)]
                : [new ColumnDefinition(GridLength.Auto)];

            for (var i = 0; i < left.Length; i++)
            {
                Grid.SetColumn(left[i], 0);
                Grid.SetRow(left[i], i);
            }

            for (var i = 0; i < right.Length; i++)
            {
                Grid.SetColumn(right[i], isLandscape ? 1 : 0);
                Grid.SetRow(right[i], isLandscape ? rows - right.Length + i : left.Length + i);
            }
        }
    }
}
