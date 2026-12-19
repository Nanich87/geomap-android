namespace GeoMap.App.Converters
{
    using System;
    using System.Globalization;
    using Microsoft.Maui.Controls;

    /// <summary>True for a non-empty string, e.g. to show a label only when it has text.</summary>
    public sealed class NotEmptyConverter : IValueConverter
    {
        /// <summary>Whether the bound value is a non-empty string.</summary>
        /// <param name="value">The bound value.</param>
        /// <param name="targetType">The type of the target property.</param>
        /// <param name="parameter">Not used.</param>
        /// <param name="culture">Not used.</param>
        /// <returns>True for a string with text.</returns>
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value is string s && s.Length > 0;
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
