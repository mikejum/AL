using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace AL.Views;

/// <summary>
/// Логическое значение → Visibility: только явное false даёт Visible, всё остальное
/// (true, NULL, DBNull) — Collapsed. Пара к <see cref="TrueToVisibleConverter"/>
/// для выбора одной из двух иконок по логическому полю.
/// </summary>
public sealed class FalseToVisibleConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is false ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}
