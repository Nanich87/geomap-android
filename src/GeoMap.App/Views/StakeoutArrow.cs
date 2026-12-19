namespace GeoMap.App.Views
{
    using System;
    using Microsoft.Maui.Graphics;

    /// <summary>
    /// Direction arrow for stakeout. <see cref="Angle"/> is where the target is, clockwise from the top of the screen:
    /// relative to the walking direction when a heading is known, otherwise relative to north.
    /// Inside the tolerance it draws a target circle instead.
    /// </summary>
    public sealed class StakeoutArrow : IDrawable
    {
        /// <summary>The direction to draw, degrees clockwise from up; null draws no arrow.</summary>
        public double? Angle { get; set; }

        /// <summary>Whether to draw the "on target" circle instead of the arrow.</summary>
        public bool OnTarget { get; set; }

        /// <summary>The arrow's colour.</summary>
        public Color Colour { get; set; } = Color.FromArgb("#1B5E20");

        /// <summary>Draws the arrow, or a circle on target.</summary>
        /// <param name="canvas">Where to draw.</param>
        /// <param name="rect">The area to draw in.</param>
        public void Draw(ICanvas canvas, RectF rect)
        {
            var cx = rect.Center.X;
            var cy = rect.Center.Y;
            var r = (Math.Min(rect.Width, rect.Height) / 2) - 6;

            canvas.StrokeColor = Color.FromArgb("#80868B");
            canvas.StrokeSize = 2;
            canvas.DrawCircle(cx, cy, r);

            if (OnTarget)
            {
                canvas.FillColor = Color.FromArgb("#2E7D32");
                canvas.FillCircle(cx, cy, r * 0.55f);
                canvas.FillColor = Colors.White;
                canvas.FillCircle(cx, cy, r * 0.3f);
                canvas.FillColor = Color.FromArgb("#2E7D32");
                canvas.FillCircle(cx, cy, r * 0.12f);
                return;
            }

            if (Angle is not double a)
            {
                return;
            }

            canvas.SaveState();
            canvas.Translate(cx, cy);
            canvas.Rotate((float)a);

            var path = new PathF();
            path.MoveTo(0, -r * 0.85f);
            path.LineTo(r * 0.42f, r * 0.45f);
            path.LineTo(0, r * 0.22f);
            path.LineTo(-r * 0.42f, r * 0.45f);
            path.Close();

            canvas.FillColor = Colour;
            canvas.FillPath(path);
            canvas.RestoreState();
        }
    }
}
