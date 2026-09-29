using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace AL.Views;

/// <summary>
/// Родство СТОЛБЦА формы отчёта с текущим → фон ячейки. Форма — повёрнутая таблица, поэтому
/// подсвечиваются столбцы, а не строки; цвета те же, что у строк таблицы (см.
/// <see cref="RelationToBrushConverter"/>): 1 — родитель (бледно-зелёный), 2 — прямой потомок
/// (бледно-розовый), 3 — сам текущий столбец (бледно-голубой), иначе прозрачный.
///
/// Значение привязки — список родства ВСЕХ столбцов (он заменяется целиком, и по смене ссылки
/// перерисовываются все ячейки), параметр — номер СВОЕГО столбца: он задаётся раз, при
/// построении столбца, и потому у каждого свой.
/// </summary>
public sealed class FormRelationBrushConverter : IValueConverter
{
    private static readonly Brush Ancestor = Freeze("#E6F4E6");   // родитель — как в таблице
    private static readonly Brush Descendant = Freeze("#FBE9EF"); // потомок — как в таблице
    private static readonly Brush Current = Freeze("#E4EEF9");    // сам текущий столбец

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not IReadOnlyList<int> relations || parameter is not int index
            || index < 0 || index >= relations.Count)
        {
            return Brushes.Transparent;
        }

        return relations[index] switch
        {
            1 => Ancestor,
            2 => Descendant,
            3 => Current,
            _ => Brushes.Transparent
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;

    private static Brush Freeze(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }
}
