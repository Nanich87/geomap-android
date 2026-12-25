namespace GeoMap.App.Views
{
    using GeoMap.Core.Gnss;
    using Microsoft.Maui.ApplicationModel;
    using Microsoft.Maui.Controls;
    using Microsoft.Maui.Graphics;

    /// <summary>
    /// The colours of the sky view. The four main systems stay apart for colour-blind people in both themes, and are not
    /// the colours of the fix; the letter in each satellite's name tells the system without colour.
    /// </summary>
    internal static class SkyColours
    {
        /// <summary>The text's colour.</summary>
        public static Color Ink => IsDark ? Color.FromArgb("#E8EAED") : Color.FromArgb("#202124");

        /// <summary>The colour of the secondary text.</summary>
        public static Color MutedInk => IsDark ? Color.FromArgb("#BDC1C6") : Color.FromArgb("#5F6368");

        /// <summary>The colour of the circles and the grid lines.</summary>
        public static Color Line => IsDark ? Color.FromArgb("#4A4D51") : Color.FromArgb("#C8CBCF");

        /// <summary>The colour behind the drawing.</summary>
        public static Color Surface => IsDark ? Color.FromArgb("#121212") : Colors.White;

        private static bool IsDark => Application.Current?.RequestedTheme == AppTheme.Dark;

        /// <summary>The colour of a system; grey for the less common ones.</summary>
        /// <param name="system">The system.</param>
        /// <returns>The colour for the current theme.</returns>
        public static Color For(GnssSystem system)
        {
            return system switch
            {
                GnssSystem.Gps => Color.FromArgb(IsDark ? "#338CED" : "#257DE0"),
                GnssSystem.Glonass => Color.FromArgb(IsDark ? "#E76624" : "#F47230"),
                GnssSystem.Galileo => Color.FromArgb(IsDark ? "#00A888" : "#00B894"),
                GnssSystem.BeiDou => Color.FromArgb(IsDark ? "#A8329A" : "#A0248C"),
                _ => Color.FromArgb("#80868B"),
            };
        }

        /// <summary>Black or white, whichever reads better on a system's colour.</summary>
        /// <param name="system">The system.</param>
        /// <returns>The colour of a text on it.</returns>
        public static Color InkOn(GnssSystem system)
        {
            return system == GnssSystem.BeiDou ? Colors.White : Colors.Black;
        }
    }
}
