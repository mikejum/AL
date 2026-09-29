using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace AL.Views;

/// <summary>
/// Логическое значение → Visibility: только явное true даёт Visible, всё остальное
/// (false, NULL, DBNull, не-булево) — Collapsed. Для значка «Авто» и подобных.
/// </summary>
public sealed class TrueToVisibleConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}
