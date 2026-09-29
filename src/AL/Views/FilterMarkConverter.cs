using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace AL.Views;

/// <summary>
/// РАМКА ОТБОРА — по двум признакам сразу: ЗАДАН ЛИ КРИТЕРИЙ и МОЖЕТ ЛИ пользователь его снять.
///
/// Правило (решение пользователя):
/// • критерий не задан — рамки нет вовсе; выбранный значок пользователь и так видит;
/// • критерий задан, отбор СВОБОДЕН — ЖЁЛТАЯ рамка: список показан не целиком, и об этом надо
///   помнить, разглядывая его;
/// • критерий задан, отбор ЗАБЛОКИРОВАН (навязан операцией) — РОЗОВАЯ: снять его нельзя, и это
///   другой разговор, чем собственный отбор пользователя.
///
/// Прежде рамка была одна на оба случая и доставалась ТОЛЬКО заблокированным: свой отбор,
/// сколько бы он ни прятал строк, не отмечался ничем.
///
/// На вход два значения: [0] — сам критерий (null — не задан), [1] — «отбор доступен».
/// </summary>
public sealed class FilterMarkConverter : IMultiValueConverter
{
    /// <summary>Свой отбор с заданным критерием.</summary>
    internal static readonly SolidColorBrush Chosen = Freeze(0xFF, 0xF4, 0xCE);

    /// <summary>Отбор, навязанный операцией: снять нельзя.</summary>
    internal static readonly SolidColorBrush Locked = Freeze(0xF6, 0xC6, 0xDE);

    private static SolidColorBrush Freeze(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        // Привязка может отдать UnsetValue (путь ещё не разрешился) — считаем «не задано»
        // и «доступно»: рамки не будет, и это безобиднее ложной пометки.
        var value = values.Length > 0 && values[0] != System.Windows.DependencyProperty.UnsetValue
            ? values[0]
            : null;

        var enabled = values.Length < 2
                      || values[1] == System.Windows.DependencyProperty.UnsetValue
                      || values[1] is not bool e
                      || e;

        if (!enabled)
        {
            return Locked;
        }

        return value is null ? Brushes.Transparent : Chosen;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// РАМКА «ЗНАЧЕНИЕ ИЗМЕНЕНО»: true — жёлтая, как у отбора с заданным критерием, false — нет
/// рамки. Нужна там, где отбор не значок, а поле (дата-время): пользователь, сдвинув момент
/// отбора, потом подолгу гадал, отчего список неполон, — сам сдвиг ничем не отмечался.
/// </summary>
public sealed class ChangedMarkConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is bool changed && changed ? FilterMarkConverter.Chosen : Brushes.Transparent;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}
