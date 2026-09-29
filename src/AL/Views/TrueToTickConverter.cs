using System;
using System.Globalization;
using System.Windows.Data;

namespace AL.Views;

/// <summary>
/// Логическое значение → ГАЛОЧКА или пусто.
///
/// Нужно столбцам-признакам таблиц справочников («Свои» у субъектов). Разметка WPF строит по
/// логическому столбцу свой флажок — квадратик с обводкой, — и в таблице только для просмотра
/// обводка эта лишняя: правит её всё равно нельзя, а пустые квадратики стоя́т в каждой строке и
/// зря притягивают взгляд (решение пользователя). Остаётся один знак: есть признак – галочка,
/// нет – пусто.
///
/// Только показ: обратного преобразования нет (Binding.DoNothing), и правка через такой столбец
/// невозможна по существу.
/// </summary>
public sealed class TrueToTickConverter : IValueConverter
{
    /// <summary>Сам знак. Отдельной постоянной: тем же знаком показывается признак и в форме.</summary>
    public const string Tick = "✓";

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true ? Tick : string.Empty;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}
