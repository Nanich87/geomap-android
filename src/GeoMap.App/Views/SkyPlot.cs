namespace GeoMap.App.Views
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using GeoMap.Core.Gnss;
    using GeoMap.Presentation.Resources;
    using Microsoft.Maui.Graphics;

    /// <summary>
    /// The sky seen from the receiver, north up: the zenith in the middle, the horizon on the outer circle. A used
    /// satellite is filled, one only in view is an outline.
    /// </summary>
    public sealed class SkyPlot : IDrawable
    {
        private const float SmallestMarker = 10;
        private const float LargestMarker = 13;
        private const float EdgeMargin = 24;

        /// <summary>The satellites to draw; those without a direction are left out.</summary>
        public IReadOnlyList<SkySatellite> Satellites { get; set; } = [];

        /// <summary>Draws the circles, the directions and the satellites.</summary>
        /// <param name="canvas">Where to draw.</param>
        /// <param name="rect">The area to draw in.</param>
        public void Draw(ICanvas canvas, RectF rect)
        {
            var radius = (Math.Min(rect.Width, rect.Height) / 2) - EdgeMargin;
            if (radius <= LargestMarker)
            {
                return;
            }

            DrawGrid(canvas, rect.Center, radius);

            // Smaller on a small plot (landscape), so fewer of them overlap.
            var marker = Math.Clamp(radius * 0.075f, SmallestMarker, LargestMarker);

            // The used ones last, so they stay on top.
            foreach (var s in Satellites.OrderBy(s => s.IsUsed == true))
            {
                if (s.Elevation is int elevation && s.Azimuth is int azimuth)
                {
                    DrawSatellite(canvas, Place(rect.Center, radius, elevation, azimuth), marker, s);
                }
            }
        }

        /// <summary>Where a direction falls on the plot.</summary>
        /// <param name="centre">The zenith.</param>
        /// <param name="radius">The horizon's radius.</param>
        /// <param name="elevation">The elevation, degrees.</param>
        /// <param name="azimuth">The azimuth, degrees.</param>
        /// <returns>The point.</returns>
        private static PointF Place(PointF centre, float radius, int elevation, int azimuth)
        {
            var distance = radius * (90 - Math.Clamp(elevation, 0, 90)) / 90;
            var (sin, cos) = Math.SinCos(azimuth * Math.PI / 180);
            return new PointF(centre.X + (float)(distance * sin), centre.Y - (float)(distance * cos));
        }

        /// <summary>Draws the circles at 0, 30 and 60 degrees, the north-south and east-west lines and their names.</summary>
        /// <param name="canvas">Where to draw.</param>
        /// <param name="centre">The zenith.</param>
        /// <param name="radius">The horizon's radius.</param>
        private static void DrawGrid(ICanvas canvas, PointF centre, float radius)
        {
            canvas.StrokeColor = SkyColours.Line;
            canvas.StrokeSize = 1;
            canvas.DrawLine(centre.X - radius, centre.Y, centre.X + radius, centre.Y);
            canvas.DrawLine(centre.X, centre.Y - radius, centre.X, centre.Y + radius);
            canvas.FontColor = SkyColours.MutedInk;
            canvas.FontSize = 10;
            foreach (var elevation in new[] { 0, 30, 60 })
            {
                var r = radius * (90 - elevation) / 90;
                canvas.DrawCircle(centre, r);

                // Just inside the circle, beside the north line.
                canvas.DrawString($"{elevation}°", centre.X + 3, centre.Y - r + 1, 30, 14, HorizontalAlignment.Left, VerticalAlignment.Top);
            }

            canvas.FontColor = SkyColours.Ink;
            canvas.FontSize = 13;
            var d = radius + (EdgeMargin / 2);
            DrawCentred(canvas, Strings.CompassNorth, centre.X, centre.Y - d);
            DrawCentred(canvas, Strings.CompassEast, centre.X + d, centre.Y);
            DrawCentred(canvas, Strings.CompassSouth, centre.X, centre.Y + d);
            DrawCentred(canvas, Strings.CompassWest, centre.X - d, centre.Y);
        }

        /// <summary>Draws one satellite with its name.</summary>
        /// <param name="canvas">Where to draw.</param>
        /// <param name="at">The satellite's place.</param>
        /// <param name="radius">The marker's radius.</param>
        /// <param name="s">The satellite.</param>
        private static void DrawSatellite(ICanvas canvas, PointF at, float radius, SkySatellite s)
        {
            var isUsed = s.IsUsed == true;

            // A ring in the background's colour keeps overlapping satellites apart.
            canvas.FillColor = SkyColours.Surface;
            canvas.FillCircle(at, radius + 2);
            if (isUsed)
            {
                canvas.FillColor = SkyColours.For(s.System);
                canvas.FillCircle(at, radius);
            }
            else
            {
                canvas.StrokeColor = SkyColours.For(s.System);
                canvas.StrokeSize = 2;
                canvas.DrawCircle(at, radius - 1);
            }

            canvas.FontColor = isUsed ? SkyColours.InkOn(s.System) : SkyColours.Ink;
            canvas.FontSize = radius * 0.8f;
            DrawCentred(canvas, s.Label, at.X, at.Y);
        }

        /// <summary>Draws a short text around a point.</summary>
        /// <param name="canvas">Where to draw.</param>
        /// <param name="text">The text.</param>
        /// <param name="x">The middle, across.</param>
        /// <param name="y">The middle, down.</param>
        private static void DrawCentred(ICanvas canvas, string text, float x, float y)
        {
            canvas.DrawString(text, x - 20, y - 10, 40, 20, HorizontalAlignment.Center, VerticalAlignment.Center);
        }
    }
}
