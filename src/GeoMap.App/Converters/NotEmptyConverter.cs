using System;
using System.Globalization;
using Microsoft.Maui.Controls;

namespace GeoMap.App.Converters
{
    /// <summary>True for a non-empty string, e.g. to show a label only when it has text.</summary>
    public sealed class NotEmptyConverter : IValueConverter
    {
        /// <summary>Whether the bound value is a non-empty string.</summary>
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value is string s && s.Length > 0;
        }

        /// <summary>Not supported: the conversion is one-way.</summary>
        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
