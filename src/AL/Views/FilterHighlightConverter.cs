using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace AL.Views;

/// <summary>
/// Отбор задан (значение фильтра не пусто) → одна рамка вокруг элемента ТОГО ЖЕ ЦВЕТА,
/// что и подсветка строки поиска (#FFF4CE); отбор не задан (null) → прозрачная (рамки нет).
/// Значение фильтра — nullable (bool?/int?): null означает «без отбора».
/// </summary>
public sealed class FilterHighlightConverter : IValueConverter
{
    // Цвет подсветки строки поиска (заливка стиля SearchBox).
    private static readonly Brush Active = Make("#FFF4CE");

    private static Brush Make(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is null ? Brushes.Transparent : Active;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}
