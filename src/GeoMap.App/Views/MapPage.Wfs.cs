namespace GeoMap.App.Views
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using GeoMap.Core.Survey;
    using GeoMap.Presentation.Resources;
    using GeoMap.Presentation.Services;
    using GeoMap.Presentation.ViewModels;
    using Mapsui;
    using Mapsui.Layers;
    using Mapsui.Nts;
    using Mapsui.Projections;
    using Microsoft.Maui.ApplicationModel;
    using Microsoft.Maui.Controls;

    /// <summary>The map page's WFS layers: loading features for the visible area and showing a tapped feature.</summary>
    public partial class MapPage
    {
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
                return string.Format(CultureInfo.CurrentCulture, Strings.ComputedAreaPerimeter, DrawingViewModel.Area(area), perimeter.ToString("0.00", num));
            }

            return length > 0 ? string.Format(CultureInfo.CurrentCulture, Strings.ComputedLength, length.ToString("0.00", num)) : null;
        }

        /// <summary>A lon/lat part of a feature in CCS2005 plane coordinates, for lengths and areas.</summary>
        /// <param name="part">The vertices as lon/lat.</param>
        /// <returns>The vertices as CCS2005 X/Y.</returns>
        private static List<(double X, double Y)> ToPlane(IReadOnlyList<(double Lon, double Lat)> part)
        {
            return part.Select(v => Core.Coordinates.Ccs2005.FromGeographic(v.Lat, v.Lon)).Select(c => (c.X, c.Y)).ToList();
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
                    layers.SetStatus(id, Strings.ZoomInToLoadFeatures);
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
            layers.SetStatus(o.Id, Strings.Loading);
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
                    ? string.Format(CultureInfo.CurrentCulture, Strings.FeaturesLimited, features.Count)
                    : string.Format(CultureInfo.CurrentCulture, Strings.FeatureCount, features.Count);
                layers.SetStatus(o.Id, status);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                layers.SetStatus(o.Id, Strings.ErrorPrefix + ex.Message);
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
                lines.Add(Strings.NoAttributes);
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
            var stake = geometry is NetTopologySuite.Geometries.Point ? Strings.StakeOutThePoint : Strings.StakeOutNearestVertex;

            if (await DisplayAlertAsync(title, string.Join(Environment.NewLine, lines), stake, Strings.Close))
            {
                var name = feature.Attributes.FirstOrDefault(a => a.Key.Contains("name", StringComparison.OrdinalIgnoreCase) && a.Value.Length > 0).Value
                           ?? feature.Id ?? overlay.Title;
                stakeout.SetTarget(new StakeTarget(name, gx, gy, null, null, null));
                await Shell.Current.GoToAsync("//stakeout");
            }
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
