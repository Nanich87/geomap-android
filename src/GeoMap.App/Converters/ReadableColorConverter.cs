namespace GeoMap.App.Converters
{
    using System;
    using System.Globalization;
    using Microsoft.Maui.ApplicationModel;
    using Microsoft.Maui.Controls;
    using Microsoft.Maui.Graphics;

    /// <summary>
    /// Adjusts the state colors for text and icons: amber and gray can hardly be read on white, least of all in the
    /// sun, and the dark green not on black. Filled dots keep the original colors.
    /// </summary>
    public sealed class ReadableColorConverter : IValueConverter
    {
        private static readonly Color Amber = Color.FromArgb("#F9A825");
        private static readonly Color DarkAmber = Color.FromArgb("#9A5B00");
        private static readonly Color Green = Color.FromArgb("#2E7D32");
        private static readonly Color LightGreen = Color.FromArgb("#81C784");
        private static readonly Color DarkGray = Color.FromArgb("#5F6368");

        /// <summary>The color to draw text, icons and shapes with in the current theme.</summary>
        /// <param name="color">The state color.</param>
        /// <returns>Darker amber and gray in the light theme, lighter green in the dark one; otherwise the same color.</returns>
        public static Color Adjust(Color color)
        {
            if (Application.Current?.RequestedTheme == AppTheme.Dark)
            {
                return color.Equals(Green) ? LightGreen : color;
            }

            return color.Equals(Amber) ? DarkAmber : color.Equals(Colors.Gray) ? DarkGray : color;
        }

        /// <summary>The color to draw with in the current theme.</summary>
        /// <param name="value">The state color.</param>
        /// <param name="targetType">The type of the target property.</param>
        /// <param name="parameter">Not used.</param>
        /// <param name="culture">Not used.</param>
        /// <returns>Darker amber and gray in the light theme, lighter green in the dark one; otherwise the same color.</returns>
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value is Color color ? Adjust(color) : value;
        }

        /// <summary>Not supported: the conversion is one-way.</summary>
        /// <param name="value">The target's value.</param>
        /// <param name="targetType">The type of the source property.</param>
        /// <param name="parameter">Not used.</param>
        /// <param name="culture">Not used.</param>
        /// <returns>Never returns: throws <see cref="System.NotSupportedException"/>.</returns>
        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
