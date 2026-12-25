namespace GeoMap.App.Views
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using GeoMap.Core.Gnss;
    using GeoMap.Presentation.ViewModels;
    using Mapsui;
    using Mapsui.Layers;
    using Mapsui.Projections;
    using Mapsui.Styles;
    using Microsoft.Maui.ApplicationModel;
    using Microsoft.Maui.Controls;
    using Microsoft.Maui.Graphics;
    using MapsuiColor = Mapsui.Styles.Color;

    /// <summary>The map page's receiver position and following it.</summary>
    public partial class MapPage
    {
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

            // The first time zoom in to the receiver, unless the map is already closer.
            if (hasCentredOnce || mapControl.Map.Navigator.Viewport.Resolution <= FollowResolution)
            {
                mapControl.Map.Navigator.CenterOn(x, y);
            }
            else
            {
                mapControl.Map.Navigator.CenterOnAndZoomTo(new MPoint(x, y), FollowResolution);
            }

            hasCentredOnce = true;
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

        /// <summary>Shows whether following is on, and remembers it.</summary>
        private void UpdateFollowButton()
        {
            ScheduleViewSave();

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
    }
}
