namespace GeoMap.App.Converters
{
    using System;
    using System.Globalization;
    using Microsoft.Maui.Controls;

    /// <summary>Turns true into false and back, e.g. to hide a control while another is visible.</summary>
    public sealed class InverseBoolConverter : IValueConverter
    {
        /// <summary>The opposite of the bound value.</summary>
        /// <param name="value">The bound value.</param>
        /// <param name="targetType">The type of the target property.</param>
        /// <param name="parameter">Not used.</param>
        /// <param name="culture">Not used.</param>
        /// <returns>False for true, and true for anything else.</returns>
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value is not true;
        }

        /// <summary>The opposite of the value, as in <see cref="Convert"/>.</summary>
        /// <param name="value">The target's value.</param>
        /// <param name="targetType">The type of the source property.</param>
        /// <param name="parameter">Not used.</param>
        /// <param name="culture">Not used.</param>
        /// <returns>False for true, and true for anything else.</returns>
        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value is not true;
        }
    }
}
