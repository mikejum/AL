using System;
using System.Globalization;
using System.Windows.Data;
using AL.Data;
using AL.Services;

namespace AL.Views;

/// <summary>
/// ЭТО ЗНАЧЕНИЕ — ОСНОВНАЯ ВАЛЮТА? Сравнивает строку словаря с основной валютой из параметров
/// системы. Второй привязки не нужно: основная валюта — общая настройка (<see cref="UserSettings"/>),
/// а не свойство окна, поэтому обычного IValueConverter достаточно.
///
/// Пустая основная валюта не совпадает ни с чем: иначе покрасились бы все пустые значения.
/// </summary>
public sealed class MainCurrencyConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var main = TextNorm.Normalize(UserSettings.Current.MainCurrency);
        if (main.Length == 0)
        {
            return false;
        }

        var text = TextNorm.Normalize(value?.ToString());
        return string.Equals(text, main, StringComparison.CurrentCultureIgnoreCase);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}
