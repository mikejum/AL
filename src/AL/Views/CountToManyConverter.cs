using System;
using System.Globalization;
using System.Windows.Data;

namespace AL.Views;

/// <summary>
/// true, если значение — целое больше 1 («объектов несколько»). Используется для подсветки
/// (мигания) счётчика объектов «Было-Станет»: одиночный объект подсвечивать незачем.
/// </summary>
public sealed class CountToManyConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is int n && n > 1;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
