namespace GeoMap.App.Views
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using GeoMap.Core.Gnss;
    using Microsoft.Maui.Graphics;

    /// <summary>The signal of each satellite as a bar with its value; filled for the used ones, as in the sky plot.</summary>
    public sealed class SignalBars : IDrawable
    {
        /// <summary>The width one satellite takes.</summary>
        public const double ColumnWidth = 28;

        private const float BarWidth = 16;
        private const float TextHeight = 16;

        // Strong signals are around 50 dB-Hz.
        private const float FullScale = 55;

        /// <summary>The satellites to draw, left to right.</summary>
        public IReadOnlyList<SkySatellite> Satellites { get; set; } = [];

        /// <summary>Draws the bars with their values above and the satellites' names below.</summary>
        /// <param name="canvas">Where to draw.</param>
        /// <param name="rect">The area to draw in.</param>
        public void Draw(ICanvas canvas, RectF rect)
        {
            var baseline = rect.Bottom - TextHeight;
            var height = baseline - rect.Top - TextHeight;
            if (height <= 0)
            {
                return;
            }

            canvas.StrokeColor = SkyColours.Line;
            canvas.StrokeSize = 1;
            canvas.DrawLine(rect.Left, baseline, rect.Right, baseline);

            canvas.FontSize = 10;
            var x = rect.Left;
            foreach (var s in Satellites)
            {
                canvas.FontColor = SkyColours.Ink;
                canvas.DrawString(s.Label, x, baseline, (float)ColumnWidth, TextHeight, HorizontalAlignment.Center, VerticalAlignment.Center);
                if (s.Snr is int snr and > 0)
                {
                    DrawBar(canvas, x, baseline, height * Math.Min(snr, FullScale) / FullScale, s);
                    canvas.DrawString(
                        snr.ToString(CultureInfo.InvariantCulture),
                        x,
                        baseline - (height * Math.Min(snr, FullScale) / FullScale) - TextHeight,
                        (float)ColumnWidth,
                        TextHeight,
                        HorizontalAlignment.Center,
                        VerticalAlignment.Center);
                }

                x += (float)ColumnWidth;
            }
        }

        /// <summary>Draws one bar, rounded at the top.</summary>
        /// <param name="canvas">Where to draw.</param>
        /// <param name="x">The left edge of the satellite's column.</param>
        /// <param name="baseline">The bottom of the bar.</param>
        /// <param name="height">The bar's height.</param>
        /// <param name="s">The satellite.</param>
        private static void DrawBar(ICanvas canvas, float x, float baseline, float height, SkySatellite s)
        {
            var left = x + (((float)ColumnWidth - BarWidth) / 2);
            var corner = Math.Min(4, height / 2);
            if (s.IsUsed == true)
            {
                canvas.FillColor = SkyColours.For(s.System);
                canvas.FillRoundedRectangle(left, baseline - height, BarWidth, height, corner, corner, 0, 0);
                return;
            }

            // The outline is drawn inside the same size.
            canvas.StrokeColor = SkyColours.For(s.System);
            canvas.StrokeSize = 2;
            canvas.DrawRoundedRectangle(left + 1, baseline - height + 1, BarWidth - 2, Math.Max(1, height - 2), corner, corner, 0, 0);
        }
    }
}
