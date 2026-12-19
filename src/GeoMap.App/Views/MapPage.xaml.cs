using GeoMap.App.Services;
using GeoMap.App.ViewModels;
using GeoMap.Core.Gnss;
using GeoMap.Core.Survey;
using Mapsui;
using Mapsui.Layers;
using Mapsui.Nts;
using NetTopologySuite.Geometries;
using Mapsui.Projections;
using Mapsui.Styles;
using Mapsui.Tiling;
using Mapsui.UI.Maui;
using MapsuiColor = Mapsui.Styles.Color;

namespace GeoMap.App.Views;

public partial class MapPage : ContentPage
{
    private const double InitialResolution = 1200; // about zoom level 7: all of Bulgaria
    private const double FollowResolution = 2;     // about zoom level 16 when first centring on the receiver

    private readonly MapViewModel _viewModel;
    private readonly ProjectService _projects;
    private readonly IServiceProvider _services;
    private readonly MapLayersService _layers;
    private readonly TileCacheService _tiles;
    private ILayer? _baseLayer;
    private readonly List<ILayer> _overlayLayers = [];
    private readonly Dictionary<string, WfsState> _wfs = [];
    private CancellationTokenSource? _wfsDelay;

    /// <summary>WFS features load only when zoomed in closer than this (metres per pixel, about zoom 14).</summary>
    private const double WfsMaxResolution = 10;
    private const int WfsMaxFeatures = 1000;

    private sealed class WfsState(MapOverlay overlay, MemoryLayer layer)
    {
        public MapOverlay Overlay { get; set; } = overlay;
        public MemoryLayer Layer { get; } = layer;
        public MRect? Loaded { get; set; }
        public CancellationTokenSource? Loading { get; set; }
    }
    private readonly MapControl _mapControl = new();
    private readonly MemoryLayer _pointsLayer = new() { Name = "Точки", Style = null };
    private readonly MemoryLayer _positionLayer = new() { Name = "Позиция" };
    private readonly MemoryLayer _featuresLayer = new() { Name = "Линии и полигони", Style = null };
    private readonly MemoryLayer _draftLayer = new() { Name = "Чертане", Style = null };
    private readonly DrawingService _drawing;
    private readonly DrawingViewModel _drawingViewModel;
    private readonly StakeoutService _stakeout;
    private readonly MeasureViewModel _measure;
    private readonly MemoryLayer _measureLayer = new() { Name = "Измерване", Style = null };
    private bool _follow = true;
    private bool _hasCentredOnce;

    /// <summary>How close a tap must be to a point to pick it, in device-independent pixels.</summary>
    private const double TapTolerance = 28;

    private static readonly MapsuiColor LineColour = new(21, 101, 192);
    private static readonly MapsuiColor DraftColour = new(230, 81, 0);
    private static readonly MapsuiColor MeasureColour = new(123, 31, 162);

    public MapPage(MapViewModel viewModel, ProjectService projects, DrawingService drawing, DrawingViewModel drawingViewModel,
        StakeoutService stakeout, MeasureViewModel measure, MapLayersService layers, TileCacheService tiles, IServiceProvider services)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
        DrawBar.BindingContext = _drawingViewModel = drawingViewModel;
        MeasureBar.BindingContext = _measure = measure;
        _projects = projects;
        _drawing = drawing;
        _stakeout = stakeout;
        _services = services;
        _layers = layers;
        _tiles = tiles;

        var map = _mapControl.Map;
        map.Layers.Add(_featuresLayer);
        map.Layers.Add(_draftLayer);
        map.Layers.Add(_pointsLayer);
        map.Layers.Add(_measureLayer);
        map.Layers.Add(_positionLayer);
        _mapControl.MapTapped += OnMapTapped;
        RebuildLayers();
        _layers.Changed += (_, _) => RebuildLayers();
        map.Navigator.ViewportChanged += (_, _) =>
        {
            UpdateCurrentView();
            ScheduleWfsLoad();
        };

        var (x, y) = SphericalMercator.FromLonLat(25.5, 42.7);
        map.Navigator.CenterOnAndZoomTo(new MPoint(x, y), InitialResolution);

        MapHost.Content = _mapControl;
        UpdateFollowButton();

        _viewModel.PositionUpdated += OnPositionUpdated;
        _projects.PointsChanged += (_, _) =>
        {
            UpdatePoints();
            UpdateFeatures();
        };
        _projects.FeaturesChanged += (_, _) => UpdateFeatures();
        _drawing.Changed += (_, _) =>
        {
            UpdateToolButtons();
            UpdateDraft();
        };
        _measure.Changed += (_, _) => UpdateMeasure();
        _measure.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MeasureViewModel.IsActive))
                UpdateToolButtons();
        };
        UpdateToolButtons();
        UpdatePoints();
        UpdateFeatures();
        UpdateDraft();
    }

    private static Coordinate Mercator(SurveyPoint p)
    {
        var (x, y) = SphericalMercator.FromLonLat(p.Longitude, p.Latitude);
        return new Coordinate(x, y);
    }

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
        foreach (var f in _projects.Features)
        {
            if (_projects.Vertices(f) is not { } vertices)
                continue;
            var coords = vertices.Select(Mercator).ToList();
            Geometry geometry;
            if (f.Kind == FeatureKind.Polygon && coords.Count >= 3)
                geometry = new NetTopologySuite.Geometries.Polygon(new LinearRing([.. coords, coords[0]]));
            else if (coords.Count >= 2)
                geometry = new LineString([.. coords]);
            else
                continue;
            var feature = new GeometryFeature(geometry);
            feature["name"] = f.Name;
            feature.Styles.Add(f.Kind == FeatureKind.Polygon ? polygonStyle : lineStyle);
            feature.Styles.Add(label);
            features.Add(feature);
        }
        _featuresLayer.Features = features;
        _featuresLayer.DataHasChanged();
    }

    /// <summary>The feature being surveyed, plus dashed "rubber band" segments to the current position.</summary>
    private void UpdateDraft()
    {
        var features = new List<IFeature>();
        if (_drawing.IsActive)
        {
            var coords = _drawing.Vertices.Select(Mercator).ToList();
            var solid = new VectorStyle { Line = new Mapsui.Styles.Pen(DraftColour, 4) };
            var dashed = new VectorStyle { Line = new Mapsui.Styles.Pen(DraftColour, 2) { PenStyle = PenStyle.Dash } };

            if (coords.Count >= 2)
                features.Add(Styled(new GeometryFeature(new LineString([.. coords])), solid));

            if (coords.Count >= 1 && _viewModel.Snapshot.HasPosition)
            {
                var (px, py) = SphericalMercator.FromLonLat(_viewModel.Snapshot.Longitude!.Value, _viewModel.Snapshot.Latitude!.Value);
                var here = new Coordinate(px, py);
                features.Add(Styled(new GeometryFeature(new LineString([coords[^1], here])), dashed));
                if (_drawing.Kind == FeatureKind.Polygon && coords.Count >= 2)
                    features.Add(Styled(new GeometryFeature(new LineString([here, coords[0]])), dashed));
            }
            else if (_drawing.Kind == FeatureKind.Polygon && coords.Count >= 3)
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
                features.Add(Styled(new PointFeature(c.X, c.Y), vertexStyle));
        }
        _draftLayer.Features = features;
        _draftLayer.DataHasChanged();
    }

    private static T Styled<T>(T feature, IStyle style) where T : BaseFeature
    {
        feature.Styles.Add(style);
        return feature;
    }

    private SurveyPoint? PointNear(MPoint world)
    {
        var tolerance = TapTolerance * _mapControl.Map.Navigator.Viewport.Resolution;
        SurveyPoint? best = null;
        var bestDistance = double.MaxValue;
        foreach (var p in _projects.Points)
        {
            var (x, y) = SphericalMercator.FromLonLat(p.Longitude, p.Latitude);
            var d = Math.Sqrt((x - world.X) * (x - world.X) + (y - world.Y) * (y - world.Y));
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
        var free = !_drawing.IsActive && !_measure.IsActive;
        DrawButton.IsVisible = free;
        MeasureButton.IsVisible = free;
    }

    private void OnMeasureClicked(object? sender, EventArgs e) => _measure.StartCommand.Execute(null);

    private void UpdateMeasure()
    {
        var features = new List<IFeature>();
        var coords = _measure.Points
            .Select(p => SphericalMercator.FromLonLat(p.Longitude, p.Latitude))
            .Select(m => new Coordinate(m.x, m.y)).ToList();
        if (_measure.IsActive && coords.Count > 0)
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

            if (_measure.Mode == Core.Survey.MeasureMode.Area && coords.Count >= 3)
            {
                features.Add(Styled(new GeometryFeature(new NetTopologySuite.Geometries.Polygon(new LinearRing([.. coords, coords[0]]))),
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
            var v = _measure.Points;
            if (_measure.Mode == Core.Survey.MeasureMode.Distance)
            {
                var lengths = _measure.SegmentLengths();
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
                if (_measure.Mode == Core.Survey.MeasureMode.Angle && i == 1 && coords.Count == 3)
                {
                    vertex["label"] = _measure.ResultText;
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
        _measureLayer.Features = features;
        _measureLayer.DataHasChanged();
    }

    // ---- Base map and WMS/WFS overlays ----

    private void RebuildLayers()
    {
        var map = _mapControl.Map;
        if (_baseLayer is not null)
            map.Layers.Remove(_baseLayer);
        foreach (var l in _overlayLayers)
            map.Layers.Remove(l);
        _overlayLayers.Clear();

        _baseLayer = MapLayerFactory.CreateBasemap(_layers.Basemap, _tiles);
        map.BackColor = _layers.Basemap == Basemap.None ? MapsuiColor.White : new MapsuiColor(240, 240, 240);
        var at = 0;
        if (_baseLayer is not null)
            map.Layers.Insert(at++, _baseLayer);

        var keep = new HashSet<string>();
        for (var i = 0; i < _layers.Overlays.Count; i++)
        {
            var o = _layers.Overlays[i];
            if (!o.Visible)
                continue;
            ILayer layer;
            if (o.IsMbTiles)
            {
                try
                {
                    layer = MapLayerFactory.CreateMbTiles(o, _tiles);
                }
                catch (Exception ex)
                {
                    _layers.SetStatus(o.Id, "Файлът не може да се отвори: " + ex.Message);
                    continue;
                }
            }
            else if (o.IsWms)
            {
                layer = MapLayerFactory.CreateWms(o, _tiles);
            }
            else
            {
                // Keep loaded WFS features when only the list around them changed.
                if (!_wfs.TryGetValue(o.Id, out var state))
                    _wfs[o.Id] = state = new WfsState(o, new MemoryLayer { Name = o.Title, Style = null, Tag = o.Id });
                state.Overlay = o;
                state.Layer.Opacity = o.Opacity;
                layer = state.Layer;
                keep.Add(o.Id);
            }
            map.Layers.Insert(at++, layer);
            _overlayLayers.Add(layer);
        }
        foreach (var id in _wfs.Keys.Where(k => !keep.Contains(k)).ToList())
        {
            _wfs[id].Loading?.Cancel();
            _wfs.Remove(id);
        }
        ScheduleWfsLoad();
    }

    private void ScheduleWfsLoad()
    {
        if (_wfs.Count == 0)
            return;
        _wfsDelay?.Cancel();
        var cts = _wfsDelay = new CancellationTokenSource();
        _ = Task.Delay(700, cts.Token).ContinueWith(t =>
        {
            if (!t.IsCanceled)
                MainThread.BeginInvokeOnMainThread(LoadWfs);
        }, TaskScheduler.Default);
    }

    private void UpdateCurrentView()
    {
        var v = _mapControl.Map.Navigator.Viewport;
        if (v.Width <= 0)
            return;
        var (minLon, minLat) = SphericalMercator.ToLonLat(v.CenterX - v.Width * v.Resolution / 2, v.CenterY - v.Height * v.Resolution / 2);
        var (maxLon, maxLat) = SphericalMercator.ToLonLat(v.CenterX + v.Width * v.Resolution / 2, v.CenterY + v.Height * v.Resolution / 2);
        _layers.CurrentView = (minLon, minLat, maxLon, maxLat, v.Resolution);
    }

    private void LoadWfs()
    {
        var v = _mapControl.Map.Navigator.Viewport;
        if (v.Width <= 0)
            return;
        var half = new MPoint(v.Width * v.Resolution / 2, v.Height * v.Resolution / 2);
        var view = new MRect(v.CenterX - half.X, v.CenterY - half.Y, v.CenterX + half.X, v.CenterY + half.Y);

        foreach (var (id, state) in _wfs)
        {
            if (v.Resolution > WfsMaxResolution)
            {
                _layers.SetStatus(id, "Приближете картата, за да се заредят обектите.");
                continue;
            }
            if (state.Loaded is { } loaded && loaded.Contains(view))
                continue;
            _ = LoadWfsAsync(state, view.Grow(view.Width * 0.25, view.Height * 0.25), _overlayLayers.IndexOf(state.Layer));
        }
    }

    private async Task LoadWfsAsync(WfsState state, MRect extent, int index)
    {
        state.Loading?.Cancel();
        var cts = state.Loading = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var o = state.Overlay;
        var (minLon, minLat) = SphericalMercator.ToLonLat(extent.MinX, extent.MinY);
        var (maxLon, maxLat) = SphericalMercator.ToLonLat(extent.MaxX, extent.MaxY);
        _layers.SetStatus(o.Id, "Зареждане…");
        try
        {
            var features = await _layers.Client.GetFeaturesAsync(o.Url, o.Version, o.AsOgcLayer(), o.Format,
                (minLon, minLat, maxLon, maxLat), WfsMaxFeatures, cts.Token);
            if (cts.IsCancellationRequested)
                return;
            state.Layer.Features = MapLayerFactory.WfsFeatures(features, MapLayerFactory.ColourFor(Math.Max(0, index)));
            state.Layer.DataHasChanged();
            state.Loaded = features.Count >= WfsMaxFeatures ? null : extent; // at the limit: reload on every move
            _layers.SetStatus(o.Id, features.Count >= WfsMaxFeatures
                ? $"{features.Count} обекта (лимит; приближете за всички)"
                : $"{features.Count} обекта");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _layers.SetStatus(o.Id, "Грешка: " + ex.Message);
        }
    }

    /// <summary>The WFS feature under a tap: points and lines within the tap tolerance, polygons containing it.</summary>
    private (MapOverlay Overlay, Core.Ogc.OgcFeature Feature, NetTopologySuite.Geometries.Geometry Geometry)? WfsFeatureAt(MPoint world)
    {
        var tolerance = TapTolerance * _mapControl.Map.Navigator.Viewport.Resolution;
        var here = new NetTopologySuite.Geometries.Point(world.X, world.Y);
        // Topmost layer first; within a layer points and lines before the polygons around them.
        foreach (var state in _wfs.Values.OrderByDescending(s => _overlayLayers.IndexOf(s.Layer)))
        {
            var hit = state.Layer.Features.OfType<GeometryFeature>()
                .Where(f => f.Geometry is not null && f["ogc"] is Core.Ogc.OgcFeature)
                .Select(f => (Feature: f, Distance: f.Geometry!.Distance(here)))
                .Where(x => x.Distance <= tolerance)
                .OrderBy(x => x.Feature.Geometry is NetTopologySuite.Geometries.Polygon or NetTopologySuite.Geometries.MultiPolygon ? 1 : 0)
                .ThenBy(x => x.Distance)
                .FirstOrDefault();
            if (hit.Feature is not null)
                return (state.Overlay, (Core.Ogc.OgcFeature)hit.Feature["ogc"]!, hit.Feature.Geometry!);
        }
        return null;
    }

    private async Task ShowWfsFeatureAsync(MapOverlay overlay, Core.Ogc.OgcFeature feature, NetTopologySuite.Geometries.Geometry geometry, MPoint world)
    {
        // Skip empty values and the "*_void" (reason for a missing value) fields INSPIRE services add.
        var lines = feature.Attributes
            .Where(a => !string.IsNullOrWhiteSpace(a.Value) && !a.Value.Equals("null", StringComparison.OrdinalIgnoreCase) &&
                        !a.Key.EndsWith("_void", StringComparison.OrdinalIgnoreCase))
            .Take(25).Select(a => $"{a.Key}: {a.Value}").ToList();
        if (lines.Count == 0)
            lines.Add("(без атрибути)");
        if (Measure(feature) is { } measured)
            lines.Insert(0, measured + "\n");
        var title = feature.Id is { } id ? $"{overlay.Title} · {id}" : overlay.Title;

        // The vertex nearest to the tap can be staked out.
        var nearest = geometry.Coordinates.MinBy(c => (c.X - world.X) * (c.X - world.X) + (c.Y - world.Y) * (c.Y - world.Y))!;
        var (lon, lat) = SphericalMercator.ToLonLat(nearest.X, nearest.Y);
        var (gx, gy) = Core.Coordinates.Ccs2005.FromGeographic(lat, lon);
        var stake = geometry is NetTopologySuite.Geometries.Point ? "Трасирай точката" : "Трасирай най-близкия връх";

        if (await DisplayAlertAsync(title, string.Join("\n", lines), stake, "Затвори"))
        {
            var name = feature.Attributes.FirstOrDefault(a => a.Key.Contains("name", StringComparison.OrdinalIgnoreCase) && a.Value.Length > 0).Value
                       ?? feature.Id ?? overlay.Title;
            _stakeout.SetTarget(new StakeTarget(name, gx, gy, null, null, null));
            await Shell.Current.GoToAsync("//stakeout");
        }
    }

    /// <summary>Area and perimeter (polygons) or length (lines) in CCS2005, from the lon/lat geometry.</summary>
    private static string? Measure(Core.Ogc.OgcFeature feature)
    {
        var num = System.Globalization.CultureInfo.InvariantCulture;
        List<(double X, double Y)> Plane(IReadOnlyList<(double Lon, double Lat)> part) =>
            part.Select(v => Core.Coordinates.Ccs2005.FromGeographic(v.Lat, v.Lon)).Select(c => (c.X, c.Y)).ToList();
        double area = 0, perimeter = 0, length = 0;
        foreach (var g in feature.Geometries)
        {
            switch (g.Type)
            {
                case Core.Ogc.OgcGeometryType.Polygon:
                    area += FeatureGeometry.Area(Plane(g.Parts[0])) - g.Parts.Skip(1).Sum(h => FeatureGeometry.Area(Plane(h)));
                    perimeter += FeatureGeometry.Length(Plane(g.Parts[0]), closed: false);
                    break;
                case Core.Ogc.OgcGeometryType.LineString:
                    length += FeatureGeometry.Length(Plane(g.Parts[0]), closed: false);
                    break;
            }
        }
        if (area > 0)
            return $"Изчислено (КС 2005): {DrawingViewModel.Area(area)}, P {perimeter.ToString("0.00", num)} m";
        return length > 0 ? $"Изчислено (КС 2005): {length.ToString("0.00", num)} m" : null;
    }

    private void OnLayersClicked(object? sender, EventArgs e) => Shell.Current.GoToAsync("layers");

    private async void OnMapTapped(object? sender, MapEventArgs e)
    {
        if (_measure.IsActive)
        {
            e.Handled = true;
            if (PointNear(e.WorldPosition) is { } snapped)
                _measure.AddSurveyPoint(snapped);
            else
            {
                var (lon, lat) = SphericalMercator.ToLonLat(e.WorldPosition.X, e.WorldPosition.Y);
                _measure.AddMapLocation(lat, lon);
            }
            try { HapticFeedback.Default.Perform(HapticFeedbackType.Click); }
            catch (Exception) { }
            return;
        }

        if (PointNear(e.WorldPosition) is not { } point)
        {
            if (!_drawing.IsActive && WfsFeatureAt(e.WorldPosition) is { } wfs)
            {
                e.Handled = true;
                await ShowWfsFeatureAsync(wfs.Overlay, wfs.Feature, wfs.Geometry, e.WorldPosition);
            }
            return;
        }
        e.Handled = true;

        if (_drawing.IsActive)
        {
            if (_drawing.AddVertex(point))
            {
                try { HapticFeedback.Default.Perform(HapticFeedbackType.Click); }
                catch (Exception) { }
            }
            return;
        }

        const string stake = "Трасирай";
        var choice = await DisplayActionSheetAsync($"Точка {point.Name}", "Затвори", null, stake);
        if (choice == stake)
        {
            _stakeout.SetTarget(point);
            await Shell.Current.GoToAsync("//stakeout");
        }
    }

    private void OnDrawClicked(object? sender, EventArgs e) => _drawingViewModel.StartCommand.Execute(null);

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

        var features = new List<IFeature>(_projects.Points.Count);
        foreach (var p in _projects.Points)
        {
            var (x, y) = SphericalMercator.FromLonLat(p.Longitude, p.Latitude);
            var f = new PointFeature(x, y);
            f["name"] = p.Name;
            f.Styles.Add(symbol);
            f.Styles.Add(label);
            features.Add(f);
        }

        _pointsLayer.Features = features;
        _pointsLayer.DataHasChanged();
    }

    private async void OnRecordClicked(object? sender, EventArgs e)
    {
        if (_projects.Current is null)
        {
            await DisplayAlertAsync("Няма проект", "Отворете или създайте проект от „Проекти“.", "OK");
            return;
        }

        var page = _services.GetRequiredService<RecordPointPage>();
        await Navigation.PushModalAsync(page);
    }

    private void OnPositionUpdated(object? sender, GnssSnapshot s)
    {
        if (!s.HasPosition)
            return;

        var (x, y) = SphericalMercator.FromLonLat(s.Longitude!.Value, s.Latitude!.Value);
        var fix = MapViewModel.ColorFor(s.Quality);

        _positionLayer.Style = new SymbolStyle
        {
            SymbolType = SymbolType.Ellipse,
            SymbolScale = 0.7,
            Fill = new Mapsui.Styles.Brush(new MapsuiColor((int)(fix.Red * 255), (int)(fix.Green * 255), (int)(fix.Blue * 255), 60)),
            Outline = new Mapsui.Styles.Pen(new MapsuiColor((int)(fix.Red * 255), (int)(fix.Green * 255), (int)(fix.Blue * 255)), 5),
        };
        _positionLayer.Features = [new PointFeature(x, y)];
        _positionLayer.DataHasChanged();
        if (_drawing.IsActive)
            UpdateDraft();

        if (!_follow)
            return;

        if (_hasCentredOnce)
        {
            _mapControl.Map.Navigator.CenterOn(x, y);
        }
        else
        {
            _mapControl.Map.Navigator.CenterOnAndZoomTo(new MPoint(x, y), FollowResolution);
            _hasCentredOnce = true;
        }
    }

    private void OnFollowClicked(object? sender, EventArgs e)
    {
        _follow = !_follow;
        UpdateFollowButton();
        if (_follow && _viewModel.Snapshot.HasPosition)
            OnPositionUpdated(this, _viewModel.Snapshot);
    }

    private void UpdateFollowButton()
    {
        // On: filled green; off: the normal white button.
        FollowButton.BackgroundColor = _follow ? Microsoft.Maui.Graphics.Color.FromArgb("#1B5E20") : (Application.Current?.RequestedTheme == AppTheme.Dark ? Microsoft.Maui.Graphics.Color.FromArgb("#303134") : Colors.White);
        FollowButton.TextColor = _follow ? Colors.White : (Application.Current?.RequestedTheme == AppTheme.Dark ? Microsoft.Maui.Graphics.Color.FromArgb("#E8EAED") : Microsoft.Maui.Graphics.Color.FromArgb("#202124"));
    }

    private void OnZoomToPointsClicked(object? sender, EventArgs e)
    {
        var points = _projects.Points;
        if (points.Count == 0)
        {
            if (_viewModel.Snapshot.HasPosition)
                OnPositionUpdated(this, _viewModel.Snapshot);
            return;
        }

        // Stop following, otherwise the next epoch pulls the view back.
        _follow = false;
        UpdateFollowButton();

        var xs = new List<double>(points.Count + 1);
        var ys = new List<double>(points.Count + 1);
        foreach (var p in points)
        {
            var (x, y) = SphericalMercator.FromLonLat(p.Longitude, p.Latitude);
            xs.Add(x);
            ys.Add(y);
        }
        var minX = xs.Min(); var maxX = xs.Max(); var minY = ys.Min(); var maxY = ys.Max();
        // At least 50 m across, plus a margin so the edge points are not under the buttons.
        var size = Math.Max(Math.Max(maxX - minX, maxY - minY), 50) * 0.3;
        _mapControl.Map.Navigator.ZoomToBox(new MRect(minX - size, minY - size, maxX + size, maxY + size), MBoxFit.Fit);
    }
}
