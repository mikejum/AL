using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace AL.Views;

/// <summary>
/// Показывает элемент (Visible), если числовое значение равно параметру
/// (ConverterParameter, например "1" или "2"); иначе Collapsed. Для выбора
/// значка по коду поля «Создание».
/// </summary>
public sealed class IntToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null or DBNull)
        {
            return Visibility.Collapsed;
        }

        int actual;
        try
        {
            actual = System.Convert.ToInt32(value, CultureInfo.InvariantCulture);
        }
        catch
        {
            return Visibility.Collapsed;
        }

        return int.TryParse(parameter as string, NumberStyles.Integer, CultureInfo.InvariantCulture, out var expected)
               && actual == expected
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}
