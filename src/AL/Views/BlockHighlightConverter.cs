using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace AL.Views;

/// <summary>
/// Подсветка операций одного блока: сравнивает «Блок» строки с блоком выделенной
/// операции. Если совпадают (и блок задан) — возвращает слабый жёлтый фон, иначе —
/// <see cref="DependencyProperty.UnsetValue"/> (обычный фон, включая цвет выделения).
/// values[0] — «Блок» строки, values[1] — блок выделенной операции.
/// </summary>
public sealed class BlockHighlightConverter : IMultiValueConverter
{
    private static readonly Brush Highlight = CreateBrush();

    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values is null || values.Length < 2)
        {
            return DependencyProperty.UnsetValue;
        }

        var rowBlock = ToInt(values[0]);
        var selectedBlock = ToInt(values[1]);

        return selectedBlock != 0 && rowBlock == selectedBlock
            ? Highlight
            : DependencyProperty.UnsetValue;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();

    private static int ToInt(object? v)
    {
        if (v is null or DBNull)
        {
            return 0;
        }

        try { return System.Convert.ToInt32(v); }
        catch { return 0; }
    }

    private static Brush CreateBrush()
    {
        var brush = new SolidColorBrush(Color.FromArgb(0x77, 0xFF, 0xF1, 0x76)); // слабый жёлтый
        brush.Freeze();
        return brush;
    }
}
