using System;
using System.Globalization;
using System.Windows.Data;

namespace PowerMonitor.Converters;

/// <summary>
/// Convierte números decimales (float, double, etc.) tolerando tanto punto (.) como coma (,)
/// indistintamente de la cultura configurada en Windows o WPF, evitando que las ediciones
/// se pierdan o no se guarden.
/// </summary>
public class FlexibleFloatConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value == null) return "";
        string format = parameter as string ?? "";

        if (value is float f)
        {
            return string.IsNullOrEmpty(format) ? f.ToString(culture) : f.ToString(format, culture);
        }
        if (value is double d)
        {
            return string.IsNullOrEmpty(format) ? d.ToString(culture) : d.ToString(format, culture);
        }
        if (value is int i)
        {
            return i.ToString();
        }
        return value.ToString() ?? "";
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value == null)
            return targetType.IsGenericType && targetType.GetGenericTypeDefinition() == typeof(Nullable<>) ? null : 0f;

        string str = value.ToString()?.Trim() ?? "";
        if (string.IsNullOrEmpty(str))
        {
            if (targetType.IsGenericType && targetType.GetGenericTypeDefinition() == typeof(Nullable<>))
                return null;
            if (targetType == typeof(int) || targetType == typeof(int?)) return 0;
            if (targetType == typeof(double) || targetType == typeof(double?)) return 0.0;
            return 0f;
        }

        // Normalizar separador: aceptar tanto coma como punto
        string normalized = str.Replace(',', '.');

        if (targetType == typeof(int) || targetType == typeof(int?))
        {
            if (int.TryParse(normalized, NumberStyles.Any, CultureInfo.InvariantCulture, out int iVal))
                return iVal;
            if (float.TryParse(normalized, NumberStyles.Any, CultureInfo.InvariantCulture, out float fVal))
                return (int)Math.Round(fVal);
            return 0;
        }

        if (targetType == typeof(double) || targetType == typeof(double?))
        {
            if (double.TryParse(normalized, NumberStyles.Any, CultureInfo.InvariantCulture, out double dVal))
                return dVal;
            return 0.0;
        }

        // Default float / float?
        if (float.TryParse(normalized, NumberStyles.Any, CultureInfo.InvariantCulture, out float fltVal))
            return fltVal;

        return targetType.IsGenericType && targetType.GetGenericTypeDefinition() == typeof(Nullable<>) ? null : 0f;
    }
}
