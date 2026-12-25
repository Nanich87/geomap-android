namespace GeoMap.App.Views
{
    using System;
    using System.Globalization;
    using GeoMap.Presentation.Resources;
    using Microsoft.Maui.Graphics;

    /// <summary>A compass rose that turns so that the direction the phone points to is at the top, under a fixed mark.</summary>
    public sealed class CompassRose : IDrawable
    {
        private static readonly Color North = Color.FromArgb("#DC3C3D");

        /// <summary>The heading from true north, degrees; null draws the rose with north up, without the mark.</summary>
        public double? Heading { get; set; }

        /// <summary>Draws the rose and the mark.</summary>
        /// <param name="canvas">Where to draw.</param>
        /// <param name="rect">The area to draw in.</param>
        public void Draw(ICanvas canvas, RectF rect)
        {
            var radius = (Math.Min(rect.Width, rect.Height) / 2) - 18;
            if (radius <= 40)
            {
                return;
            }

            canvas.Translate(rect.Center.X, rect.Center.Y);
            if (Heading is not null)
            {
                DrawMark(canvas, radius);
            }

            canvas.StrokeColor = SkyColours.Line;
            canvas.StrokeSize = 2;
            canvas.DrawCircle(0, 0, radius);

            canvas.Rotate(-(float)(Heading ?? 0));
            for (var degrees = 0; degrees < 360; degrees += 10)
            {
                DrawTick(canvas, radius, degrees);
                canvas.Rotate(10);
            }

            DrawNeedle(canvas, radius * 0.5f);
        }

        /// <summary>Draws the fixed mark above the rose.</summary>
        /// <param name="canvas">The canvas, centred on the rose.</param>
        /// <param name="radius">The rose's radius.</param>
        private static void DrawMark(ICanvas canvas, float radius)
        {
            var path = new PathF();
            path.MoveTo(0, -radius - 1);
            path.LineTo(-9, -radius - 16);
            path.LineTo(9, -radius - 16);
            path.Close();
            canvas.FillColor = SkyColours.Ink;
            canvas.FillPath(path);
        }

        /// <summary>Draws one tick at the top of the turned canvas, with a letter or the degrees every 30.</summary>
        /// <param name="canvas">The canvas, turned to the direction.</param>
        /// <param name="radius">The rose's radius.</param>
        /// <param name="degrees">The direction.</param>
        private static void DrawTick(ICanvas canvas, float radius, int degrees)
        {
            var isMain = degrees % 30 == 0;
            canvas.StrokeColor = degrees == 0 ? North : SkyColours.MutedInk;
            canvas.StrokeSize = isMain ? 3 : 1;
            canvas.DrawLine(0, -radius, 0, -radius + (isMain ? 14 : 8));
            if (!isMain)
            {
                return;
            }

            var letter = degrees switch
            {
                0 => Strings.CompassNorth,
                90 => Strings.CompassEast,
                180 => Strings.CompassSouth,
                270 => Strings.CompassWest,
                _ => null,
            };
            canvas.FontColor = degrees == 0 ? North : SkyColours.Ink;
            canvas.FontSize = letter is null ? 13 : 24;
            canvas.DrawString(
                letter ?? degrees.ToString(CultureInfo.InvariantCulture),
                -25,
                -radius + 16,
                50,
                30,
                HorizontalAlignment.Center,
                VerticalAlignment.Center);
        }

        /// <summary>Draws the needle: red to the north, grey to the south.</summary>
        /// <param name="canvas">The canvas, turned so that north is up.</param>
        /// <param name="length">The length of each half.</param>
        private static void DrawNeedle(ICanvas canvas, float length)
        {
            foreach (var (tip, colour) in new[] { (-length, North), (length, SkyColours.MutedInk) })
            {
                var path = new PathF();
                path.MoveTo(0, tip);
                path.LineTo(length * 0.16f, 0);
                path.LineTo(-length * 0.16f, 0);
                path.Close();
                canvas.FillColor = colour;
                canvas.FillPath(path);
            }

            canvas.FillColor = SkyColours.Surface;
            canvas.FillCircle(0, 0, length * 0.06f);
        }
    }
}
