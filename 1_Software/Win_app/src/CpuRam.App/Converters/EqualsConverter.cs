using System;
using System.Globalization;
using System.Windows.Data;

namespace CpuRam.App.Converters;

/// <summary>
/// Для RadioButton: IsChecked = (значение == параметр); при выборе возвращает параметр
/// в типе свойства (enum или int).
/// </summary>
public sealed class EqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.Ordinal);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not true || parameter == null)
            return Binding.DoNothing;

        string text = parameter.ToString()!;
        if (targetType.IsEnum)
            return Enum.Parse(targetType, text);
        if (targetType == typeof(int))
            return int.Parse(text, CultureInfo.InvariantCulture);
        return text;
    }
}
