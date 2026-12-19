namespace GeoMap.App.Views
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using GeoMap.App.Services;
    using GeoMap.App.ViewModels;
    using GeoMap.Core.Gnss;
    using GeoMap.Core.Survey;
    using Mapsui;
    using Mapsui.Layers;
    using Mapsui.Nts;
    using Mapsui.Projections;
    using Mapsui.Styles;
    using Mapsui.UI.Maui;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Maui;
    using Microsoft.Maui.ApplicationModel;
    using Microsoft.Maui.Controls;
    using Microsoft.Maui.Devices;
    using Microsoft.Maui.Graphics;
    using NetTopologySuite.Geometries;
    using MapsuiColor = Mapsui.Styles.Color;

    /// <summary>The map: base map and layers, project points and features, position, drawing and measuring.</summary>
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
        private readonly List<ILayer> overlayLayers = [];
        private readonly Dictionary<string, WfsState> wfs = [];
        private readonly MapControl mapControl = new();
        private readonly MemoryLayer pointsLayer = new() { Name = "Точки", Style = null };
        private readonly MemoryLayer positionLayer = new() { Name = "Позиция" };
        private readonly MemoryLayer featuresLayer = new() { Name = "Линии и полигони", Style = null };
        private readonly MemoryLayer draftLayer = new() { Name = "Чертане", Style = null };
        private readonly DrawingService drawing;
        private readonly DrawingViewModel drawingViewModel;
        private readonly StakeoutService stakeout;
        private readonly MeasureViewModel measure;
        private readonly MemoryLayer measureLayer = new() { Name = "Измерване", Style = null };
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
        /// <param name="layers">The base map and layers.</param>
        /// <param name="tiles">The tile caches.</param>
        /// <param name="services">The app's services, for opening the other pages.</param>
        public MapPage(
            MapViewModel viewModel,
            ProjectService projects,
            DrawingService drawing,
            DrawingViewModel drawingViewModel,
            StakeoutService stakeout,
            MeasureViewModel measure,
            MapLayersService layers,
            TileCacheService tiles,
            IServiceProvider services)
        {
            InitializeComponent();
            BindingContext = this.viewModel = viewModel;
            DrawBar.BindingContext = this.drawingViewModel = drawingViewModel;
            MeasureBar.BindingContext = this.measure = measure;
            this.projects = projects;
            this.drawing = drawing;
            this.stakeout = stakeout;
            this.services = services;
            this.layers = layers;
            this.tiles = tiles;

            var map = mapControl.Map;
            map.Layers.Add(featuresLayer);
            map.Layers.Add(draftLayer);
            map.Layers.Add(pointsLayer);
            map.Layers.Add(measureLayer);
            map.Layers.Add(positionLayer);
            mapControl.MapTapped += OnMapTapped;
            RebuildLayers();
            this.layers.Changed += (_, _) => RebuildLayers();
            map.Navigator.ViewportChanged += (_, _) =>
            {
                UpdateCurrentView();
                ScheduleWfsLoad();
            };

            var (x, y) = SphericalMercator.FromLonLat(25.5, 42.7);
            map.Navigator.CenterOnAndZoomTo(new MPoint(x, y), InitialResolution);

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
            UpdateToolButtons();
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

        /// <summary>Area and perimeter (polygons) or length (lines) in CCS2005, from the lon/lat geometry.</summary>
        /// <param name="feature">The WFS feature.</param>
        /// <returns>The text, or null for a point.</returns>
        private static string? Measure(Core.Ogc.OgcFeature feature)
        {
            var num = System.Globalization.CultureInfo.InvariantCulture;

            double area = 0, perimeter = 0, length = 0;
            foreach (var g in feature.Geometries)
            {
                switch (g.Type)
                {
                    case Core.Ogc.OgcGeometryType.Polygon:
                    {
                        area += FeatureGeometry.Area(ToPlane(g.Parts[0])) - g.Parts.Skip(1).Sum(h => FeatureGeometry.Area(ToPlane(h)));
                        perimeter += FeatureGeometry.Length(ToPlane(g.Parts[0]), closed: false);
                        break;
                    }

                    case Core.Ogc.OgcGeometryType.LineString:
                    {
                        length += FeatureGeometry.Length(ToPlane(g.Parts[0]), closed: false);
                        break;
                    }
                }
            }

            if (area > 0)
            {
                return $"Изчислено (КС 2005): {DrawingViewModel.Area(area)}, P {perimeter.ToString("0.00", num)} m";
            }

            return length > 0 ? $"Изчислено (КС 2005): {length.ToString("0.00", num)} m" : null;
        }

        /// <summary>A lon/lat part of a feature in CCS2005 plane coordinates, for lengths and areas.</summary>
        /// <param name="part">The vertices as lon/lat.</param>
        /// <returns>The vertices as CCS2005 X/Y.</returns>
        private static List<(double X, double Y)> ToPlane(IReadOnlyList<(double Lon, double Lat)> part)
        {
            return part.Select(v => Core.Coordinates.Ccs2005.FromGeographic(v.Lat, v.Lon)).Select(c => (c.X, c.Y)).ToList();
        }

        /// <summary>Draws the project's lines and polygons with their names.</summary>
        private void UpdateFeatures()
        {
            var lineStyle = new VectorStyle { Line = new Mapsui.Styles.Pen(LineColour, 3) };
            var polygonStyle = new VectorStyle
            {
                Fill = new Mapsui.Styles.Brush(new MapsuiColor(LineColour.R, LineColour.G, LineColour.B, 50)),
                Outline = new Mapsui.Styles.Pen(LineColour, 2.5),
            };
            var label = new LabelStyle
            {
                LabelColumn = "name",
                Font = new Mapsui.Styles.Font { Size = 11 },
                ForeColor = new MapsuiColor(13, 71, 161),
                BackColor = new Mapsui.Styles.Brush(new MapsuiColor(255, 255, 255, 180)),
                Halo = null,
            };

            var features = new List<IFeature>();
            foreach (var f in projects.Features)
            {
                if (projects.Vertices(f) is not IReadOnlyList<SurveyPoint> vertices)
                {
                    continue;
                }

                var coords = vertices.Select(Mercator).ToList();
                Geometry geometry;
                if (f.Kind == FeatureKind.Polygon && coords.Count >= 3)
                {
                    geometry = new NetTopologySuite.Geometries.Polygon(new LinearRing([.. coords, coords[0]]));
                }
                else if (coords.Count >= 2)
                {
                    geometry = new LineString([.. coords]);
                }
                else
                {
                    continue;
                }

                var feature = new GeometryFeature(geometry);
                feature["name"] = f.Name;
                feature.Styles.Add(f.Kind == FeatureKind.Polygon ? polygonStyle : lineStyle);
                feature.Styles.Add(label);
                features.Add(feature);
            }

            featuresLayer.Features = features;
            featuresLayer.DataHasChanged();
        }

        /// <summary>The feature being surveyed, plus dashed "rubber band" segments to the current position.</summary>
        private void UpdateDraft()
        {
            var features = new List<IFeature>();
            if (drawing.IsActive)
            {
                var coords = drawing.Vertices.Select(Mercator).ToList();
                var solid = new VectorStyle { Line = new Mapsui.Styles.Pen(DraftColour, 4) };
                var dashed = new VectorStyle { Line = new Mapsui.Styles.Pen(DraftColour, 2) { PenStyle = PenStyle.Dash } };

                if (coords.Count >= 2)
                {
                    features.Add(Styled(new GeometryFeature(new LineString([.. coords])), solid));
                }

                if (coords.Count >= 1 && viewModel.Snapshot.HasPosition)
                {
                    var (px, py) = SphericalMercator.FromLonLat(viewModel.Snapshot.Longitude!.Value, viewModel.Snapshot.Latitude!.Value);
                    var here = new Coordinate(px, py);
                    features.Add(Styled(new GeometryFeature(new LineString([coords[^1], here])), dashed));
                    if (drawing.Kind == FeatureKind.Polygon && coords.Count >= 2)
                    {
                        features.Add(Styled(new GeometryFeature(new LineString([here, coords[0]])), dashed));
                    }
                }
                else if (drawing.Kind == FeatureKind.Polygon && coords.Count >= 3)
                {
                    features.Add(Styled(new GeometryFeature(new LineString([coords[^1], coords[0]])), dashed));
                }

                var vertexStyle = new SymbolStyle
                {
                    SymbolType = SymbolType.Ellipse,
                    SymbolScale = 0.45,
                    Fill = new Mapsui.Styles.Brush(DraftColour),
                    Outline = new Mapsui.Styles.Pen(MapsuiColor.White, 2),
                };
                foreach (var c in coords)
                {
                    features.Add(Styled(new PointFeature(c.X, c.Y), vertexStyle));
                }
            }

            draftLayer.Features = features;
            draftLayer.DataHasChanged();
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

        /// <summary>Starts measuring.</summary>
        /// <param name="sender">The button.</param>
        /// <param name="e">Not used.</param>
        private void OnMeasureClicked(object? sender, EventArgs e)
        {
            measure.StartCommand.Execute(null);
        }

        /// <summary>Draws the measured points, lines and labels.</summary>
        private void UpdateMeasure()
        {
            var features = new List<IFeature>();
            var coords = measure.Points
                .Select(p => SphericalMercator.FromLonLat(p.Longitude, p.Latitude))
                .Select(m => new Coordinate(m.x, m.y)).ToList();
            if (measure.IsActive && coords.Count > 0)
            {
                var line = new VectorStyle { Line = new Mapsui.Styles.Pen(MeasureColour, 3) { PenStyle = PenStyle.Dash } };
                var label = new LabelStyle
                {
                    LabelColumn = "label",
                    Font = new Mapsui.Styles.Font { Size = 12 },
                    ForeColor = MapsuiColor.White,
                    BackColor = new Mapsui.Styles.Brush(new MapsuiColor(MeasureColour.R, MeasureColour.G, MeasureColour.B, 220)),
                    Halo = null,
                };

                if (measure.Mode == Core.Survey.MeasureMode.Area && coords.Count >= 3)
                {
                    features.Add(Styled(
                        new GeometryFeature(new NetTopologySuite.Geometries.Polygon(new LinearRing([.. coords, coords[0]]))),
                        new VectorStyle
                        {
                            Fill = new Mapsui.Styles.Brush(new MapsuiColor(MeasureColour.R, MeasureColour.G, MeasureColour.B, 45)),
                            Outline = new Mapsui.Styles.Pen(MeasureColour, 3) { PenStyle = PenStyle.Dash },
                        }));
                }
                else if (coords.Count >= 2)
                {
                    features.Add(Styled(new GeometryFeature(new LineString([.. coords])), line));
                }

                // Segment lengths at the middle of each segment (distance mode), the angle at the station.
                var v = measure.Points;
                if (measure.Mode == Core.Survey.MeasureMode.Distance)
                {
                    var lengths = measure.SegmentLengths();
                    for (var i = 1; i < v.Count; i++)
                    {
                        var d = lengths[i - 1];
                        var mid = new PointFeature((coords[i].X + coords[i - 1].X) / 2, (coords[i].Y + coords[i - 1].Y) / 2);
                        mid["label"] = $"{d.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)} m";
                        features.Add(Styled(mid, label));
                    }
                }

                var vertexStyle = new SymbolStyle
                {
                    SymbolType = SymbolType.Ellipse,
                    SymbolScale = 0.4,
                    Fill = new Mapsui.Styles.Brush(MapsuiColor.White),
                    Outline = new Mapsui.Styles.Pen(MeasureColour, 3),
                };
                for (var i = 0; i < coords.Count; i++)
                {
                    var vertex = Styled(new PointFeature(coords[i].X, coords[i].Y), vertexStyle);
                    if (measure.Mode == Core.Survey.MeasureMode.Angle && i == 1 && coords.Count == 3)
                    {
                        vertex["label"] = measure.ResultText;
                        vertex.Styles.Add(new LabelStyle
                        {
                            LabelColumn = "label",
                            Font = new Mapsui.Styles.Font { Size = 12 },
                            ForeColor = MapsuiColor.White,
                            BackColor = label.BackColor,
                            Halo = null,
                            Offset = new Offset(0, -22),
                        });
                    }

                    features.Add(vertex);
                }
            }

            measureLayer.Features = features;
            measureLayer.DataHasChanged();
        }

        /// <summary>Puts the base map and the visible layers on the map, below the project data.</summary>
        private void RebuildLayers()
        {
            var map = mapControl.Map;
            if (baseLayer is not null)
            {
                map.Layers.Remove(baseLayer);
            }

            foreach (var l in overlayLayers)
            {
                map.Layers.Remove(l);
            }

            overlayLayers.Clear();

            baseLayer = MapLayerFactory.CreateBasemap(layers.Basemap, tiles);
            map.BackColor = layers.Basemap == Basemap.None ? MapsuiColor.White : new MapsuiColor(240, 240, 240);
            var at = 0;
            if (baseLayer is not null)
            {
                map.Layers.Insert(at++, baseLayer);
            }

            var keep = new HashSet<string>();
            for (var i = 0; i < layers.Overlays.Count; i++)
            {
                var o = layers.Overlays[i];
                if (!o.Visible)
                {
                    continue;
                }

                ILayer layer;
                if (o.IsMbTiles)
                {
                    try
                    {
                        layer = MapLayerFactory.CreateMbTiles(o, tiles);
                    }
                    catch (Exception ex)
                    {
                        layers.SetStatus(o.Id, "Файлът не може да се отвори: " + ex.Message);
                        continue;
                    }
                }
                else if (o.IsWms)
                {
                    layer = MapLayerFactory.CreateWms(o, tiles);
                }
                else
                {
                    // Keep loaded WFS features when only the list around them changed.
                    if (!wfs.TryGetValue(o.Id, out var state))
                    {
                        wfs[o.Id] = state = new WfsState(o, new MemoryLayer { Name = o.Title, Style = null, Tag = o.Id });
                    }

                    state.Overlay = o;
                    state.Layer.Opacity = o.Opacity;
                    layer = state.Layer;
                    keep.Add(o.Id);
                }

                map.Layers.Insert(at++, layer);
                overlayLayers.Add(layer);
            }

            foreach (var id in wfs.Keys.Where(k => !keep.Contains(k)).ToList())
            {
                wfs[id].Loading?.Cancel();
                wfs.Remove(id);
            }

            ScheduleWfsLoad();
        }

        /// <summary>Loads the WFS features shortly after the map stops moving.</summary>
        private void ScheduleWfsLoad()
        {
            if (wfs.Count == 0)
            {
                return;
            }

            wfsDelay?.Cancel();
            var cts = wfsDelay = new CancellationTokenSource();
            _ = Task.Delay(700, cts.Token).ContinueWith(
                t =>
            {
                if (!t.IsCanceled)
                {
                    MainThread.BeginInvokeOnMainThread(LoadWfs);
                }
            },
                TaskScheduler.Default);
        }

        /// <summary>Tells the layer service which area the map shows.</summary>
        private void UpdateCurrentView()
        {
            var v = mapControl.Map.Navigator.Viewport;
            if (v.Width <= 0)
            {
                return;
            }

            var (minLon, minLat) = SphericalMercator.ToLonLat(v.CenterX - (v.Width * v.Resolution / 2), v.CenterY - (v.Height * v.Resolution / 2));
            var (maxLon, maxLat) = SphericalMercator.ToLonLat(v.CenterX + (v.Width * v.Resolution / 2), v.CenterY + (v.Height * v.Resolution / 2));
            layers.CurrentView = (minLon, minLat, maxLon, maxLat, v.Resolution);
        }

        /// <summary>Loads WFS features for the visible area when zoomed in enough and not loaded yet.</summary>
        private void LoadWfs()
        {
            var v = mapControl.Map.Navigator.Viewport;
            if (v.Width <= 0)
            {
                return;
            }

            var half = new MPoint(v.Width * v.Resolution / 2, v.Height * v.Resolution / 2);
            var view = new MRect(v.CenterX - half.X, v.CenterY - half.Y, v.CenterX + half.X, v.CenterY + half.Y);

            foreach (var (id, state) in wfs)
            {
                if (v.Resolution > WfsMaxResolution)
                {
                    layers.SetStatus(id, "Приближете картата, за да се заредят обектите.");
                    continue;
                }

                if (state.Loaded is MRect loaded && loaded.Contains(view))
                {
                    continue;
                }

                _ = LoadWfsAsync(state, view.Grow(view.Width * 0.25, view.Height * 0.25), overlayLayers.IndexOf(state.Layer));
            }
        }

        /// <summary>Loads one WFS layer's features for an area and draws them.</summary>
        /// <param name="state">The layer on the map.</param>
        /// <param name="extent">The visible area in Web Mercator.</param>
        /// <param name="index">The layer's position among the WFS layers, for its colour.</param>
        private async Task LoadWfsAsync(WfsState state, MRect extent, int index)
        {
            state.Loading?.Cancel();
            var cts = state.Loading = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            var o = state.Overlay;
            var (minLon, minLat) = SphericalMercator.ToLonLat(extent.MinX, extent.MinY);
            var (maxLon, maxLat) = SphericalMercator.ToLonLat(extent.MaxX, extent.MaxY);
            layers.SetStatus(o.Id, "Зареждане…");
            try
            {
                var features = await layers.Client.GetFeaturesAsync(
                    o.Url,
                    o.Version,
                    o.AsOgcLayer(),
                    o.Format,
                    (minLon, minLat, maxLon, maxLat),
                    WfsMaxFeatures,
                    cts.Token);
                if (cts.IsCancellationRequested)
                {
                    return;
                }

                state.Layer.Features = MapLayerFactory.WfsFeatures(features, MapLayerFactory.ColourFor(Math.Max(0, index)));
                state.Layer.DataHasChanged();
                state.Loaded = features.Count >= WfsMaxFeatures ? null : extent; // at the limit: reload on every move
                var status = features.Count >= WfsMaxFeatures
                    ? $"{features.Count} обекта (лимит; приближете за всички)"
                    : $"{features.Count} обекта";
                layers.SetStatus(o.Id, status);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                layers.SetStatus(o.Id, "Грешка: " + ex.Message);
            }
        }

        /// <summary>The WFS feature under a tap: points and lines within the tap tolerance, polygons containing it.</summary>
        /// <param name="world">The tap in Web Mercator.</param>
        /// <returns>The layer, the feature and its geometry, or null.</returns>
        private (MapOverlay Overlay, Core.Ogc.OgcFeature Feature, NetTopologySuite.Geometries.Geometry Geometry)? WfsFeatureAt(MPoint world)
        {
            var tolerance = TapTolerance * mapControl.Map.Navigator.Viewport.Resolution;
            var here = new NetTopologySuite.Geometries.Point(world.X, world.Y);

            // Topmost layer first; within a layer points and lines before the polygons around them.
            foreach (var state in wfs.Values.OrderByDescending(s => overlayLayers.IndexOf(s.Layer)))
            {
                var hit = state.Layer.Features.OfType<GeometryFeature>()
                    .Where(f => f.Geometry is not null && f["ogc"] is Core.Ogc.OgcFeature)
                    .Select(f => (Feature: f, Distance: f.Geometry!.Distance(here)))
                    .Where(x => x.Distance <= tolerance)
                    .OrderBy(x => x.Feature.Geometry is NetTopologySuite.Geometries.Polygon or NetTopologySuite.Geometries.MultiPolygon ? 1 : 0)
                    .ThenBy(x => x.Distance)
                    .FirstOrDefault();
                if (hit.Feature is not null)
                {
                    return (state.Overlay, (Core.Ogc.OgcFeature)hit.Feature["ogc"]!, hit.Feature.Geometry!);
                }
            }

            return null;
        }

        /// <summary>
        /// Shows a WFS feature's attributes and measured size, and offers to stake out its nearest vertex.
        /// </summary>
        /// <param name="overlay">The WFS layer.</param>
        /// <param name="feature">The feature.</param>
        /// <param name="geometry">Its geometry on the map.</param>
        /// <param name="world">The tap in Web Mercator.</param>
        private async Task ShowWfsFeatureAsync(MapOverlay overlay, Core.Ogc.OgcFeature feature, NetTopologySuite.Geometries.Geometry geometry, MPoint world)
        {
            // Skip empty values and the "*_void" (reason for a missing value) fields INSPIRE services add.
            var lines = feature.Attributes
                .Where(a => !string.IsNullOrWhiteSpace(a.Value) && !a.Value.Equals("null", StringComparison.OrdinalIgnoreCase) &&
                            !a.Key.EndsWith("_void", StringComparison.OrdinalIgnoreCase))
                .Take(25).Select(a => $"{a.Key}: {a.Value}").ToList();
            if (lines.Count == 0)
            {
                lines.Add("(без атрибути)");
            }

            if (Measure(feature) is string measured)
            {
                lines.Insert(0, measured + Environment.NewLine);
            }

            var title = feature.Id is string id ? $"{overlay.Title} · {id}" : overlay.Title;

            // The vertex nearest to the tap can be staked out.
            var nearest = geometry.Coordinates.MinBy(c => ((c.X - world.X) * (c.X - world.X)) + ((c.Y - world.Y) * (c.Y - world.Y)))!;
            var (lon, lat) = SphericalMercator.ToLonLat(nearest.X, nearest.Y);
            var (gx, gy) = Core.Coordinates.Ccs2005.FromGeographic(lat, lon);
            var stake = geometry is NetTopologySuite.Geometries.Point ? "Трасирай точката" : "Трасирай най-близкия връх";

            if (await DisplayAlertAsync(title, string.Join(Environment.NewLine, lines), stake, "Затвори"))
            {
                var name = feature.Attributes.FirstOrDefault(a => a.Key.Contains("name", StringComparison.OrdinalIgnoreCase) && a.Value.Length > 0).Value
                           ?? feature.Id ?? overlay.Title;
                stakeout.SetTarget(new StakeTarget(name, gx, gy, null, null, null));
                await Shell.Current.GoToAsync("//stakeout");
            }
        }

        /// <summary>Opens the layers page.</summary>
        /// <param name="sender">The button.</param>
        /// <param name="e">Not used.</param>
        private void OnLayersClicked(object? sender, EventArgs e)
        {
            Shell.Current.GoToAsync("layers");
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

            const string stake = "Трасирай";
            var choice = await DisplayActionSheetAsync($"Точка {point.Name}", "Затвори", null, stake);
            if (choice == stake)
            {
                stakeout.SetTarget(point);
                await Shell.Current.GoToAsync("//stakeout");
            }
        }

        /// <summary>Starts drawing.</summary>
        /// <param name="sender">The button.</param>
        /// <param name="e">Not used.</param>
        private void OnDrawClicked(object? sender, EventArgs e)
        {
            drawingViewModel.StartCommand.Execute(null);
        }

        /// <summary>Draws the project points with their names.</summary>
        private void UpdatePoints()
        {
            var symbol = new SymbolStyle
            {
                SymbolType = SymbolType.Triangle,
                SymbolScale = 0.4,
                Fill = new Mapsui.Styles.Brush(new MapsuiColor(255, 193, 7)),
                Outline = new Mapsui.Styles.Pen(new MapsuiColor(32, 33, 36), 1.5),
            };
            var label = new LabelStyle
            {
                LabelColumn = "name",
                Offset = new Offset(0, -16),
                Font = new Mapsui.Styles.Font { Size = 12 },
                ForeColor = new MapsuiColor(32, 33, 36),
                BackColor = new Mapsui.Styles.Brush(new MapsuiColor(255, 255, 255, 200)),
                Halo = null,
            };

            var features = new List<IFeature>(projects.Points.Count);
            foreach (var p in projects.Points)
            {
                var (x, y) = SphericalMercator.FromLonLat(p.Longitude, p.Latitude);
                var f = new PointFeature(x, y);
                f["name"] = p.Name;
                f.Styles.Add(symbol);
                f.Styles.Add(label);
                features.Add(f);
            }

            pointsLayer.Features = features;
            pointsLayer.DataHasChanged();
        }

        /// <summary>Opens the point recording sheet.</summary>
        /// <param name="sender">The button.</param>
        /// <param name="e">Not used.</param>
        private async void OnRecordClicked(object? sender, EventArgs e)
        {
            if (projects.Current is null)
            {
                await DisplayAlertAsync("Няма проект", "Отворете или създайте проект от „Проекти“.", "OK");
                return;
            }

            var page = services.GetRequiredService<RecordPointPage>();
            await Navigation.PushModalAsync(page);
        }

        /// <summary>Moves the position marker, its accuracy circle and, when following, the map.</summary>
        /// <param name="sender">The GNSS service.</param>
        /// <param name="s">The latest epoch.</param>
        private void OnPositionUpdated(object? sender, GnssSnapshot s)
        {
            if (!s.HasPosition)
            {
                return;
            }

            var (x, y) = SphericalMercator.FromLonLat(s.Longitude!.Value, s.Latitude!.Value);
            var fix = MapViewModel.ColorFor(s.Quality);

            positionLayer.Style = new SymbolStyle
            {
                SymbolType = SymbolType.Ellipse,
                SymbolScale = 0.7,
                Fill = new Mapsui.Styles.Brush(new MapsuiColor((int)(fix.Red * 255), (int)(fix.Green * 255), (int)(fix.Blue * 255), 60)),
                Outline = new Mapsui.Styles.Pen(new MapsuiColor((int)(fix.Red * 255), (int)(fix.Green * 255), (int)(fix.Blue * 255)), 5),
            };
            positionLayer.Features = [new PointFeature(x, y)];
            positionLayer.DataHasChanged();
            if (drawing.IsActive)
            {
                UpdateDraft();
            }

            if (!follow)
            {
                return;
            }

            if (hasCentredOnce)
            {
                mapControl.Map.Navigator.CenterOn(x, y);
            }
            else
            {
                mapControl.Map.Navigator.CenterOnAndZoomTo(new MPoint(x, y), FollowResolution);
                hasCentredOnce = true;
            }
        }

        /// <summary>Switches following the position on or off.</summary>
        /// <param name="sender">The button.</param>
        /// <param name="e">Not used.</param>
        private void OnFollowClicked(object? sender, EventArgs e)
        {
            follow = !follow;
            UpdateFollowButton();
            if (follow && viewModel.Snapshot.HasPosition)
            {
                OnPositionUpdated(this, viewModel.Snapshot);
            }
        }

        /// <summary>Shows whether following is on.</summary>
        private void UpdateFollowButton()
        {
            // On: filled green; off: the normal white button.
            FollowButton.BackgroundColor = follow ? Microsoft.Maui.Graphics.Color.FromArgb("#1B5E20") : (Application.Current?.RequestedTheme == AppTheme.Dark ? Microsoft.Maui.Graphics.Color.FromArgb("#303134") : Colors.White);
            FollowButton.TextColor = follow ? Colors.White : (Application.Current?.RequestedTheme == AppTheme.Dark ? Microsoft.Maui.Graphics.Color.FromArgb("#E8EAED") : Microsoft.Maui.Graphics.Color.FromArgb("#202124"));
        }

        /// <summary>Zooms to all project points.</summary>
        /// <param name="sender">The button.</param>
        /// <param name="e">Not used.</param>
        private void OnZoomToPointsClicked(object? sender, EventArgs e)
        {
            var points = projects.Points;
            if (points.Count == 0)
            {
                if (viewModel.Snapshot.HasPosition)
                {
                    OnPositionUpdated(this, viewModel.Snapshot);
                }

                return;
            }

            // Stop following, otherwise the next epoch pulls the view back.
            follow = false;
            UpdateFollowButton();

            var xs = new List<double>(points.Count + 1);
            var ys = new List<double>(points.Count + 1);
            foreach (var p in points)
            {
                var (x, y) = SphericalMercator.FromLonLat(p.Longitude, p.Latitude);
                xs.Add(x);
                ys.Add(y);
            }

            var minX = xs.Min();
            var maxX = xs.Max();
            var minY = ys.Min();
            var maxY = ys.Max();

            // At least 50 m across, plus a margin so the edge points are not under the buttons.
            var size = Math.Max(Math.Max(maxX - minX, maxY - minY), 50) * 0.3;
            mapControl.Map.Navigator.ZoomToBox(new MRect(minX - size, minY - size, maxX + size, maxY + size), MBoxFit.Fit);
        }

        /// <summary>A WFS layer on the map: its features and which area is loaded.</summary>
        /// <param name="overlay">The WFS layer.</param>
        /// <param name="layer">The map layer that draws it.</param>
        private sealed class WfsState(MapOverlay overlay, MemoryLayer layer)
        {
            /// <summary>The layer's settings.</summary>
            public MapOverlay Overlay { get; set; } = overlay;

            /// <summary>The map layer with the features.</summary>
            public MemoryLayer Layer { get; } = layer;

            /// <summary>The area the features were loaded for; null before the first load.</summary>
            public MRect? Loaded { get; set; }

            /// <summary>Cancels the running load.</summary>
            public CancellationTokenSource? Loading { get; set; }
        }
    }
}
