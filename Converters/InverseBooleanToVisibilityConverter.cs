using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace PowerMonitor.Converters
{
    /// <summary>
    /// Convierte un booleano a Visibility, invirtiendo el resultado.
    /// True -> Collapsed, False -> Visible
    /// </summary>
    public class InverseBooleanToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is bool b)
            {
                return b ? Visibility.Collapsed : Visibility.Visible;
            }
            return Visibility.Visible; // Default a visible si el valor no es booleano
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is Visibility v)
            {
                return v == Visibility.Collapsed;
            }
            return false;
        }
    }
}