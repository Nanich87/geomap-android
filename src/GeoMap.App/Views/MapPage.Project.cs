namespace GeoMap.App.Views
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using GeoMap.Core.Survey;
    using Mapsui;
    using Mapsui.Layers;
    using Mapsui.Nts;
    using Mapsui.Projections;
    using Mapsui.Styles;
    using NetTopologySuite.Geometries;
    using MapsuiColor = Mapsui.Styles.Color;

    /// <summary>The map page's project data: points, lines and polygons, and drawing new ones.</summary>
    public partial class MapPage
    {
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
    }
}
