using System;
using System.Globalization;
using Microsoft.Maui.Controls;

namespace GeoMap.App.Converters
{
    /// <summary>Turns true into false and back, e.g. to hide a control while another is visible.</summary>
    public sealed class InverseBoolConverter : IValueConverter
    {
        /// <summary>The opposite of the bound value.</summary>
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value is not true;
        }

        /// <summary>The opposite of the value, as in <see cref="Convert"/>.</summary>
        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value is not true;
        }
    }
}
