namespace GeoMap.App.Views
{
    using System.ComponentModel;
    using System.Globalization;
    using System.Linq;
    using GeoMap.Core.Gnss;
    using GeoMap.Presentation.Resources;
    using GeoMap.Presentation.ViewModels;
    using Microsoft.Maui;
    using Microsoft.Maui.Controls;

    /// <summary>The sky view: where the satellites are, which ones are used and how strong their signals are.</summary>
    public partial class SatellitesPage : ContentPage
    {
        private readonly MapViewModel viewModel;
        private readonly SkyPlot sky = new();
        private readonly SignalBars bars = new();

        /// <summary>Creates the page.</summary>
        /// <param name="viewModel">The map's status panel, which has the same fix, DOP and satellites.</param>
        public SatellitesPage(MapViewModel viewModel)
        {
            InitializeComponent();
            BindingContext = this.viewModel = viewModel;
            Sky.Drawable = sky;
            Bars.Drawable = bars;
        }

        /// <summary>Shows the satellites and follows them while the page is on screen.</summary>
        protected override void OnAppearing()
        {
            base.OnAppearing();
            viewModel.PropertyChanged += OnViewModelChanged;
            Redraw();
        }

        /// <summary>Stops following: the view model outlives the page.</summary>
        protected override void OnDisappearing()
        {
            base.OnDisappearing();
            viewModel.PropertyChanged -= OnViewModelChanged;
        }

        /// <summary>In landscape the sky takes the left half and the rest goes on the right.</summary>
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
                ? [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)]
                : [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star), new RowDefinition(new GridLength(180))];
            Grid.SetColumn(Header, landscape ? 1 : 0);
            Grid.SetRow(Sky, landscape ? 0 : 1);
            Grid.SetRowSpan(Sky, landscape ? 2 : 1);
            Grid.SetColumn(Signals, landscape ? 1 : 0);
            Grid.SetRow(Signals, landscape ? 1 : 2);
        }

        /// <summary>The systems in view with their colour and the used and visible satellites: the plot's legend.</summary>
        /// <param name="satellites">The satellites of one system.</param>
        /// <returns>The coloured dot and the text, e.g. "GPS 9/12".</returns>
        private static Span[] Legend(IGrouping<GnssSystem, SkySatellite> satellites)
        {
            var name = satellites.Key switch
            {
                GnssSystem.Gps => "GPS (G)",
                GnssSystem.Glonass => "GLONASS (R)",
                GnssSystem.Galileo => "Galileo (E)",
                GnssSystem.BeiDou => "BeiDou (C)",
                GnssSystem.Qzss => "QZSS (J)",
                GnssSystem.NavIc => "NavIC (I)",
                GnssSystem.Sbas => "SBAS (S)",
                _ => Strings.OtherSystem,
            };
            var used = satellites.Any(s => s.IsUsed is not null)
                ? satellites.Count(s => s.IsUsed == true).ToString(CultureInfo.InvariantCulture)
                : "—";

            // Non-breaking spaces inside, so a line never ends between a dot and its name.
            var text = string.Create(CultureInfo.InvariantCulture, $"\u00A0{name.Replace(' ', '\u00A0')}\u00A0{used}/{satellites.Count()}   ");
            return [new Span { Text = "●", TextColor = SkyColours.For(satellites.Key) }, new Span { Text = text }];
        }

        /// <summary>Draws again when the satellites change, once per epoch.</summary>
        /// <param name="sender">The view model.</param>
        /// <param name="e">The property that changed.</param>
        private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MapViewModel.Satellites))
            {
                Redraw();
            }
        }

        /// <summary>Draws the sky, the signals and the legend.</summary>
        private void Redraw()
        {
            var satellites = viewModel.Satellites;
            sky.Satellites = satellites;
            bars.Satellites = satellites;

            var legend = new FormattedString();
            foreach (var span in satellites.GroupBy(s => s.System).SelectMany(Legend))
            {
                legend.Spans.Add(span);
            }

            Systems.FormattedText = legend;
            Bars.WidthRequest = satellites.Count * SignalBars.ColumnWidth;
            Sky.Invalidate();
            Bars.Invalidate();
        }
    }
}
