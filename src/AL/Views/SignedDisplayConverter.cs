using System;
using System.Globalization;
using System.Windows.Data;

namespace AL.Views;

/// <summary>
/// Показ числа со знаком минуса по флагу, БЕЗ изменения самого значения. Вход:
/// [0] — текст значения (положительный), [1] — bool «показывать минус». Если флаг включён и
/// значение непустое и ещё без минуса — к показу добавляется «-». Обратно (при правке) знак
/// минуса отбрасывается: в источник (поле) уходит положительное значение — так «взятая часть»
/// в операциях считается верно.
///
/// Нужно окну «Удалить»: при плановом удалении (время операции больше регистрации) число
/// показывается отрицательным (создаётся отрицательный плановый объект — плановое выбытие).
/// </summary>
public sealed class SignedDisplayConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        var text = values.Length > 0 ? values[0]?.ToString() ?? string.Empty : string.Empty;
        var showNegative = values.Length > 1 && values[1] is bool b && b;

        var t = text.Trim();
        if (showNegative && t.Length > 0 && !t.StartsWith("-", StringComparison.Ordinal))
        {
            return "-" + t;
        }

        return text;
    }

    public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture)
    {
        var s = (value?.ToString() ?? string.Empty).Trim();
        if (s.StartsWith("-", StringComparison.Ordinal))
        {
            s = s.TrimStart('-').Trim();
        }

        // Второй источник (флаг) не трогаем.
        return new object[] { s, Binding.DoNothing };
    }
}
