namespace GeoMap.App.Views
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Threading;
    using GeoMap.Core.Survey;
    using GeoMap.Presentation.Resources;
    using GeoMap.Presentation.Services;
    using GeoMap.Presentation.ViewModels;
    using Mapsui;
    using Mapsui.Layers;
    using Mapsui.Projections;
    using Mapsui.Styles;
    using Mapsui.UI.Maui;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Maui;
    using Microsoft.Maui.Controls;
    using Microsoft.Maui.Devices;
    using NetTopologySuite.Geometries;
    using MapsuiColor = Mapsui.Styles.Color;

    /// <summary>The map: base map and layers, project points and features, position, stakeout, drawing and measuring.</summary>
    public partial class MapPage : ContentPage
    {
        private const double InitialResolution = 1200; // about zoom level 7: all of Bulgaria
        private const double FollowResolution = 2;     // about zoom level 16 when first centring on the receiver

        /// <summary>WFS features load only when zoomed in closer than this (metres per pixel, about zoom 14).</summary>
        private const double WfsMaxResolution = 10;

        private const int WfsMaxFeatures = 1000;

        /// <summary>How close a tap must be to a point to pick it, in device-independent pixels.</summary>
        private const double TapTolerance = 28;

        private static readonly MapsuiColor LineColour = new(21, 101, 192);
        private static readonly MapsuiColor DraftColour = new(230, 81, 0);
        private static readonly MapsuiColor MeasureColour = new(123, 31, 162);

        private readonly MapViewModel viewModel;
        private readonly ProjectService projects;
        private readonly IServiceProvider services;
        private readonly MapLayersService layers;
        private readonly TileCacheService tiles;
        private readonly MapViewStore views;
        private readonly List<ILayer> overlayLayers = [];
        private readonly Dictionary<string, WfsState> wfs = [];
        private readonly MapControl mapControl = new();
        private readonly MemoryLayer pointsLayer = new() { Name = Strings.Points, Style = null };
        private readonly MemoryLayer positionLayer = new() { Name = Strings.Position };
        private readonly MemoryLayer featuresLayer = new() { Name = Strings.LinesAndPolygons, Style = null };
        private readonly MemoryLayer draftLayer = new() { Name = Strings.Drawing, Style = null };
        private readonly DrawingService drawing;
        private readonly DrawingViewModel drawingViewModel;
        private readonly StakeoutService stakeout;
        private readonly MeasureViewModel measure;
        private readonly MemoryLayer measureLayer = new() { Name = Strings.Measuring, Style = null };
        private readonly TrackViewModel track;
        private readonly MemoryLayer trackLayer = new() { Name = Strings.GpxTrack, Style = null };
        private readonly MemoryLayer stakeoutLayer = new() { Name = Strings.TabStakeout, Style = null };
        private ILayer? baseLayer;
        private CancellationTokenSource? wfsDelay;
        private bool follow = true;
        private bool hasCentredOnce;

        /// <summary>Creates the map with its layers and follows the receiver, project, drawing and measuring.</summary>
        /// <param name="viewModel">The position panel's view model.</param>
        /// <param name="projects">The projects, whose points and features are drawn.</param>
        /// <param name="drawing">The drawing in progress.</param>
        /// <param name="drawingViewModel">The drawing panel's view model.</param>
        /// <param name="stakeout">The stakeout, for its target and line.</param>
        /// <param name="measure">The measuring panel's view model.</param>
        /// <param name="track">The GPX track button's view model.</param>
        /// <param name="layers">The base map and layers.</param>
        /// <param name="tiles">The tile caches.</param>
        /// <param name="views">Remembers what the map shows between starts.</param>
        /// <param name="services">The app's services, for opening the other pages.</param>
        public MapPage(
            MapViewModel viewModel,
            ProjectService projects,
            DrawingService drawing,
            DrawingViewModel drawingViewModel,
            StakeoutService stakeout,
            MeasureViewModel measure,
            TrackViewModel track,
            MapLayersService layers,
            TileCacheService tiles,
            MapViewStore views,
            IServiceProvider services)
        {
            InitializeComponent();
            _ = new StatusBarIcons(this);
            BindingContext = this.viewModel = viewModel;
            DrawBar.BindingContext = this.drawingViewModel = drawingViewModel;
            MeasureBar.BindingContext = this.measure = measure;
            TrackBadge.BindingContext = this.track = track;
            this.projects = projects;
            this.drawing = drawing;
            this.stakeout = stakeout;
            this.services = services;
            this.layers = layers;
            this.tiles = tiles;
            this.views = views;

            var map = mapControl.Map;
            map.Layers.Add(trackLayer);
            map.Layers.Add(featuresLayer);
            map.Layers.Add(draftLayer);
            map.Layers.Add(pointsLayer);
            map.Layers.Add(stakeoutLayer);
            map.Layers.Add(measureLayer);
            map.Layers.Add(positionLayer);
            mapControl.MapTapped += OnMapTapped;
            RebuildLayers();
            this.layers.Changed += (_, _) => RebuildLayers();
            map.Navigator.ViewportChanged += (_, _) =>
            {
                UpdateCurrentView();
                ScheduleWfsLoad();
                ScheduleViewSave();
            };

            RestoreView();
            StatusPanel.SizeChanged += (_, _) => OnStatusPanelResized();

            MapHost.Content = mapControl;
            UpdateFollowButton();

            this.viewModel.PositionUpdated += OnPositionUpdated;
            this.projects.PointsChanged += (_, _) =>
            {
                UpdatePoints();
                UpdateFeatures();
            };
            this.projects.FeaturesChanged += (_, _) => UpdateFeatures();
            this.drawing.Changed += (_, _) =>
            {
                UpdateToolButtons();
                UpdateDraft();
            };
            this.measure.Changed += (_, _) => UpdateMeasure();
            this.measure.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(MeasureViewModel.IsActive))
                {
                    UpdateToolButtons();
                }
            };

            // Every target change recomputes the state, so this also covers a new or cleared target.
            this.stakeout.StateChanged += (_, _) => UpdateStakeout();
            this.track.LineChanged += (_, _) => UpdateTrack();
            this.track.ZoomRequested += OnTrackZoomRequested;
            this.track.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(TrackViewModel.IsRecording))
                {
                    UpdateTrack();
                }
            };
            UpdateToolButtons();
            UpdateTrack();
            UpdateStakeout();
            UpdatePoints();
            UpdateFeatures();
            UpdateDraft();
        }

        /// <summary>A project point in Web Mercator.</summary>
        /// <param name="p">The point.</param>
        /// <returns>The coordinate in Web Mercator metres.</returns>
        private static Coordinate Mercator(SurveyPoint p)
        {
            var (x, y) = SphericalMercator.FromLonLat(p.Longitude, p.Latitude);
            return new Coordinate(x, y);
        }

        /// <summary>The feature with this style added, for building features in one expression.</summary>
        /// <typeparam name="T">The feature's type.</typeparam>
        /// <param name="feature">The feature.</param>
        /// <param name="style">The style to add.</param>
        /// <returns>The same feature.</returns>
        private static T Styled<T>(T feature, IStyle style)
            where T : BaseFeature
        {
            feature.Styles.Add(style);
            return feature;
        }

        /// <summary>
        /// The project point nearest a tap, within <see cref="TapTolerance"/> pixels; null when none.
        /// </summary>
        /// <param name="world">The tap in Web Mercator.</param>
        /// <returns>The point, or null.</returns>
        private SurveyPoint? PointNear(MPoint world)
        {
            var tolerance = TapTolerance * mapControl.Map.Navigator.Viewport.Resolution;
            SurveyPoint? best = null;
            var bestDistance = double.MaxValue;
            foreach (var p in projects.Points)
            {
                var (x, y) = SphericalMercator.FromLonLat(p.Longitude, p.Latitude);
                var d = Math.Sqrt(((x - world.X) * (x - world.X)) + ((y - world.Y) * (y - world.Y)));
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = p;
                }
            }

            return bestDistance <= tolerance ? best : null;
        }

        /// <summary>Drawing and measuring use map taps, so only one of them can be on.</summary>
        private void UpdateToolButtons()
        {
            var free = !drawing.IsActive && !measure.IsActive;
            DrawButton.IsVisible = free;
            MeasureButton.IsVisible = free;
        }

        /// <summary>
        /// A map tap: adds a measuring point, adds a vertex or stakes out a point, or shows a WFS feature.
        /// </summary>
        /// <param name="sender">The map.</param>
        /// <param name="e">The tap's position.</param>
        private async void OnMapTapped(object? sender, MapEventArgs e)
        {
            if (measure.IsActive)
            {
                e.Handled = true;
                if (PointNear(e.WorldPosition) is SurveyPoint snapped)
                {
                    measure.AddSurveyPoint(snapped);
                }
                else
                {
                    var (lon, lat) = SphericalMercator.ToLonLat(e.WorldPosition.X, e.WorldPosition.Y);
                    measure.AddMapLocation(lat, lon);
                }

                try
                {
                    HapticFeedback.Default.Perform(HapticFeedbackType.Click);
                }
                catch (Exception)
                {
                    // Haptics are optional; some phones have no vibrator.
                }

                return;
            }

            if (PointNear(e.WorldPosition) is not SurveyPoint point)
            {
                if (!drawing.IsActive && WfsFeatureAt(e.WorldPosition) is { } wfs)
                {
                    e.Handled = true;
                    await ShowWfsFeatureAsync(wfs.Overlay, wfs.Feature, wfs.Geometry, e.WorldPosition);
                }

                return;
            }

            e.Handled = true;

            if (drawing.IsActive)
            {
                if (drawing.AddVertex(point))
                {
                    try
                    {
                        HapticFeedback.Default.Perform(HapticFeedbackType.Click);
                    }
                    catch (Exception)
                    {
                        // Haptics are optional; some phones have no vibrator.
                    }
                }

                return;
            }

            var stake = Strings.StakeOut;
            var choice = await DisplayActionSheetAsync(string.Format(CultureInfo.CurrentCulture, Strings.PointName, point.Name), Strings.Close, null, stake);
            if (choice == stake)
            {
                stakeout.SetTarget(point);
                await Shell.Current.GoToAsync("//stakeout");
            }
        }

        /// <summary>Opens the compass.</summary>
        /// <param name="sender">The button.</param>
        /// <param name="e">Not used.</param>
        private async void OnCompassClicked(object? sender, EventArgs e)
        {
            await Shell.Current.GoToAsync("compass");
        }

        /// <summary>Opens the point recording sheet.</summary>
        /// <param name="sender">The button.</param>
        /// <param name="e">Not used.</param>
        private async void OnRecordClicked(object? sender, EventArgs e)
        {
            if (projects.Current is null)
            {
                await DisplayAlertAsync(Strings.NoProjectTitle, Strings.OpenOrCreateProject, "OK");
                return;
            }

            var page = services.GetRequiredService<RecordPointPage>();
            await Navigation.PushModalAsync(page);
        }
    }
}
