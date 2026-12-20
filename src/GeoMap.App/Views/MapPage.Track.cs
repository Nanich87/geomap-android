namespace GeoMap.App.Views
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using GeoMap.Core.Tracks;
    using Mapsui;
    using Mapsui.Layers;
    using Mapsui.Nts;
    using Mapsui.Projections;
    using Mapsui.Styles;
    using Microsoft.Maui.ApplicationModel;
    using Microsoft.Maui.Controls;
    using Microsoft.Maui.Graphics;
    using NetTopologySuite.Geometries;
    using MapsuiColor = Mapsui.Styles.Color;

    /// <summary>The map page's GPX track: the line being recorded or a saved one, and the track button.</summary>
    public partial class MapPage
    {
        private static readonly MapsuiColor RecordingTrackColour = new(211, 47, 47);
        private static readonly MapsuiColor SavedTrackColour = new(0, 131, 143);

        /// <summary>Opens the track menu.</summary>
        /// <param name="sender">The button.</param>
        /// <param name="e">Not used.</param>
        private void OnTrackClicked(object? sender, EventArgs e)
        {
            track.MenuCommand.Execute(null);
        }

        /// <summary>Draws the track's line, and its start when it has one point.</summary>
        private void UpdateTrack()
        {
            var colour = track.IsRecording ? RecordingTrackColour : SavedTrackColour;
            var coords = track.Line
                .Select(p => SphericalMercator.FromLonLat(p.Longitude, p.Latitude))
                .Select(m => new Coordinate(m.x, m.y))
                .ToList();
            var features = new List<IFeature>();
            if (coords.Count >= 2)
            {
                features.Add(Styled(new GeometryFeature(new LineString([.. coords])), new VectorStyle { Line = new Mapsui.Styles.Pen(colour, 4) }));
            }

            if (coords.Count >= 1)
            {
                var start = Styled(new PointFeature(coords[0].X, coords[0].Y), new SymbolStyle
                {
                    SymbolType = SymbolType.Ellipse,
                    SymbolScale = 0.35,
                    Fill = new Mapsui.Styles.Brush(MapsuiColor.White),
                    Outline = new Mapsui.Styles.Pen(colour, 3),
                });
                features.Add(start);
            }

            trackLayer.Features = features;
            trackLayer.DataHasChanged();
            UpdateTrackButton();
        }

        /// <summary>Zooms to a saved track that was just shown.</summary>
        /// <param name="sender">The track view model.</param>
        /// <param name="points">The track's points.</param>
        private void OnTrackZoomRequested(object? sender, IReadOnlyList<TrackPoint> points)
        {
            // Stop following, otherwise the next epoch pulls the view back.
            follow = false;
            UpdateFollowButton();

            var mercator = points.Select(p => SphericalMercator.FromLonLat(p.Longitude, p.Latitude)).ToList();
            var minX = mercator.Min(m => m.x);
            var maxX = mercator.Max(m => m.x);
            var minY = mercator.Min(m => m.y);
            var maxY = mercator.Max(m => m.y);
            var size = Math.Max(Math.Max(maxX - minX, maxY - minY), 50) * 0.3;
            mapControl.Map.Navigator.ZoomToBox(new MRect(minX - size, minY - size, maxX + size, maxY + size), MBoxFit.Fit);
        }

        /// <summary>Shows whether a track is being recorded: the button turns red.</summary>
        private void UpdateTrackButton()
        {
            var dark = Application.Current?.RequestedTheme == AppTheme.Dark;
            TrackButton.BackgroundColor = track.IsRecording ? Microsoft.Maui.Graphics.Color.FromArgb("#C62828") : (dark ? Microsoft.Maui.Graphics.Color.FromArgb("#303134") : Colors.White);
            TrackButton.TextColor = track.IsRecording ? Colors.White : (dark ? Microsoft.Maui.Graphics.Color.FromArgb("#E8EAED") : Microsoft.Maui.Graphics.Color.FromArgb("#202124"));
        }
    }
}
