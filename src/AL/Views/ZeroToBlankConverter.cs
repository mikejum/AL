using System.Globalization;
using System.Windows.Data;

namespace AL.Views;

/// <summary>
/// Числовое значение → строка для показа. Ноль (и пустое/NULL) отображается как
/// пустая строка. Необязательный параметр — формат числа (например, "N2").
/// В базе значение хранится как есть — конвертер только для отображения.
/// </summary>
public sealed class ZeroToBlankConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null or DBNull)
        {
            return string.Empty;
        }

        double number;
        try
        {
            number = System.Convert.ToDouble(value, culture);
        }
        catch
        {
            return value.ToString() ?? string.Empty;
        }

        if (number == 0)
        {
            return string.Empty;
        }

        var format = parameter as string;
        return string.IsNullOrEmpty(format)
            ? value.ToString() ?? string.Empty
            // КУЛЬТУРА ПРОГРАММЫ, а не разметки: у разметки по умолчанию английская, и разделитель тысяч
            // выходил запятой (замечено пользователем, 02.10.2026) – в отчётах он пробел.
            : number.ToString(format, CultureInfo.CurrentCulture);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}
