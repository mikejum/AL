using System.Data;
using System.Globalization;
using System.Windows.Data;

namespace AL.Views;

/// <summary>Код «Фт» для шаблона значка <c>ObjectTypeIcon</c> (он читает свойство <c>ObjectType</c>).</summary>
public sealed record ObjectTypeHolder(int ObjectType);

/// <summary>
/// Строка списка объектов → её «Фт» для значка в круге режима «Иконки» (решение пользователя, 06.10.2026):
/// строка – DataRowView, а шаблон значка ждёт свойство <c>ObjectType</c>.
/// </summary>
public sealed class RowObjectTypeConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not DataRowView row || !row.Row.Table.Columns.Contains("ТипОбъекта"))
        {
            return null;
        }

        var v = row["ТипОбъекта"];
        return new ObjectTypeHolder(v is null or DBNull ? 0 : System.Convert.ToInt32(v, CultureInfo.InvariantCulture));
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>Строка списка объектов – выбывший объект (есть «Дата выбытия»): плитка «Иконок» рисует его бледнее.</summary>
public sealed class RowDepartedConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is DataRowView row && row.Row.Table.Columns.Contains("Дата выбытия") && row["Дата выбытия"] is DateTime;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// ВИД ИКОНКИ ПО СТРОКЕ – ПРЯМОЙ ПРИВЯЗКОЙ (решение пользователя, 10.10.2026; тест 211): прежде круг и название красили стили с
/// триггерами (выбывший – круг бледнее, название серое; отрицательный – название красное), три триггера на иконку; замер: без
/// них постройка 91 иконки дешевле на 30–70 мс. Параметр «opacity» – прозрачность круга, «foreground» – цвет названия.
/// Правила прежние: красное сильнее серого (у выбывшего отрицательного – красное), сам текст не полупрозрачен (ClearType).
/// </summary>
public sealed class RowIconLookConverter : IValueConverter
{
    internal const double DepartedIconOpacity = 0.45;

    private static readonly RowDepartedConverter IsDeparted = new();
    private static readonly RowNegativeConverter IsNegative = new();
    private static readonly System.Windows.Media.Brush Normal = Frozen(System.Windows.Media.Colors.Black);
    private static readonly System.Windows.Media.Brush Departed = Frozen(System.Windows.Media.Color.FromRgb(0x70, 0x70, 0x70));
    private static readonly System.Windows.Media.Brush Negative = Frozen(System.Windows.Media.Color.FromRgb(0xC6, 0x28, 0x28));

    private static System.Windows.Media.Brush Frozen(System.Windows.Media.Color color)
    {
        var brush = new System.Windows.Media.SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var departed = (bool)IsDeparted.Convert(value, typeof(bool), null, culture);
        if (parameter as string == "opacity")
        {
            return departed ? DepartedIconOpacity : 1.0;
        }

        return (bool)IsNegative.Convert(value, typeof(bool), null, culture) ? Negative
            : departed ? Departed : Normal;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// Строка списка объектов – ОТРИЦАТЕЛЬНЫЙ объект (хоть одна величина меньше нуля – обязательство отдать, плановое
/// выбытие): название в плитке «Иконок» – красным (решение пользователя, 07.10.2026). Правило то же, что у окон
/// (CurrentObjectsViewModel.IsRowNegative).
/// </summary>
public sealed class RowNegativeConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is DataRowView row && AL.Data.Measures.All.Any(m => Below(row, m.Column));

    private static bool Below(DataRowView row, string column)
    {
        try
        {
            return row.Row.Table.Columns.Contains(column) && row[column] is not (null or DBNull)
                   && System.Convert.ToDouble(row[column], CultureInfo.InvariantCulture) < 0;
        }
        catch
        {
            return false;
        }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
