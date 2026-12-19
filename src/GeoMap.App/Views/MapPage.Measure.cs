namespace GeoMap.App.Views
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Mapsui;
    using Mapsui.Layers;
    using Mapsui.Nts;
    using Mapsui.Projections;
    using Mapsui.Styles;
    using NetTopologySuite.Geometries;
    using MapsuiColor = Mapsui.Styles.Color;

    /// <summary>The map page's measuring tool.</summary>
    public partial class MapPage
    {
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
    }
}
