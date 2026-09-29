using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace AL.Views;

/// <summary>
/// Показывает элемент, если вид ветви дерева навигации совпал с заданным
/// (<c>ConverterParameter</c>): 0 — справочник, 1 — свойство, 2 — свойство со своим
/// справочником. Так три значка живут в одной ячейке, и виден нужный.
/// </summary>
public sealed class NavKindToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var kind = value is int i ? i : 0;
        var want = parameter is string s && int.TryParse(s, out var p) ? p : 0;
        return kind == want ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
