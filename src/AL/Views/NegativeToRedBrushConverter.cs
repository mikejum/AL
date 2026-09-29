using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace AL.Views;

/// <summary>
/// Отображаемая строка числа → цвет текста. Отрицательное значение выводится ярко-красным
/// (тот же цвет, что у значка просроченного планового объекта, #FF1744) — так знак минус
/// у планового расхода (удаления) виден сразу. Неотрицательное — <see cref="DependencyProperty.UnsetValue"/>:
/// цвет СБРАСЫВАЕТСЯ к значению по умолчанию (цвет темы).
///
/// Важно: именно СБРОС, а не <see cref="Binding.DoNothing"/>. DataGrid переиспользует ячейки
/// при прокрутке; при <c>DoNothing</c> положительное значение, попавшее в ячейку, где раньше
/// было отрицательное, оставалось бы КРАСНЫМ (цвет не менялся). <c>UnsetValue</c> возвращает
/// свойству унаследованный (темовый) цвет.
///
/// Вход — уже отформатированная строка (после ZeroToBlankConverter): решаем по ведущему знаку
/// минуса (учитываем и знак минуса текущей культуры, и обычный «-»), чтобы не зависеть от
/// формата (разделители тысяч и т.п.).
/// </summary>
public sealed class NegativeToRedBrushConverter : IValueConverter
{
    private static readonly Brush Red = CreateRed();

    private static Brush CreateRed()
    {
        var brush = new SolidColorBrush(Color.FromRgb(0xFF, 0x17, 0x44));
        brush.Freeze();
        return brush;
    }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var text = value?.ToString();
        if (!string.IsNullOrWhiteSpace(text))
        {
            var t = text.TrimStart();
            var neg = culture.NumberFormat.NegativeSign;
            if ((neg.Length > 0 && t.StartsWith(neg, StringComparison.Ordinal))
                || t.StartsWith("-", StringComparison.Ordinal))
            {
                return Red;
            }
        }

        // НЕ Binding.DoNothing: для переиспользуемых ячеек DataGrid нужен именно СБРОС к
        // цвету по умолчанию, иначе красный «залипает» на положительных значениях.
        return DependencyProperty.UnsetValue;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}
