using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace AL.Views;

/// <summary>
/// Видимость значка «значения по умолчанию» (элементарный, простой, неплановый,
/// операция пользователя). Значок показывается ТОЛЬКО когда одновременно:
/// значение поля совпадает с «умолчанием» И включена соответствующая настройка
/// «Параметры системы». Иначе значок скрыт — по умолчанию такие значки не выводятся.
///
/// values[0] — значение поля строки; values[1] — булев признак настройки
/// («показывать значок по умолчанию»). Параметр (<paramref name="parameter"/>) задаёт,
/// какое именно значение поля считается «умолчанием»:
/// «false» — явное False; «true» — явное True; «notrue» — всё, кроме True
/// (False или пусто); число — целое поле равно этому числу (например «0»).
/// </summary>
public sealed class DefaultIconVisibilityConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values is null || values.Length < 2)
        {
            return Visibility.Collapsed;
        }

        // Настройка выключена — значок по умолчанию не показываем.
        if (values[1] is not true)
        {
            return Visibility.Collapsed;
        }

        var value = values[0];
        var token = parameter as string ?? string.Empty;

        var match = token switch
        {
            "false" => value is false,
            "true" => value is true,
            "notrue" => value is not true, // False или пусто (для «неплановой» операции)
            _ => IsInt(value, out var actual)
                 && int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var expected)
                 && actual == expected
        };

        return match ? Visibility.Visible : Visibility.Collapsed;
    }

    private static bool IsInt(object? value, out int result)
    {
        result = 0;
        if (value is null or DBNull)
        {
            return false;
        }

        try
        {
            result = System.Convert.ToInt32(value, CultureInfo.InvariantCulture);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
