using System;
using System.Globalization;
using System.Windows.Data;

namespace AL.Views;

/// <summary>Инвертирует булево значение (для IsEnabled = НЕ активно окно).</summary>
public sealed class InverseBooleanConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is bool b ? !b : true;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is bool b ? !b : false;
}
