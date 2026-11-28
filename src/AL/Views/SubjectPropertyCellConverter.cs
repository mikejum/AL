using System.Globalization;
using System.Windows.Data;
using AL.Data;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// ЯЧЕЙКА ПОЛЬЗОВАТЕЛЬСКОГО СВОЙСТВА в таблице «Свойств объектов»: у объекта-субъекта свойств объекта нет – крестик «×», как
/// невозможные значения в отчётах (решение пользователя, 09.10.2026; правило – ObjectsRefViewModel.UserPropertyImpossible).
/// Значения: [0] – свойство, [1] – формат названия (служебный «__Тип»).
/// </summary>
public sealed class SubjectPropertyCellConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Length > 1 && values[1] is not (null or DBNull)
            && int.TryParse(values[1].ToString(), out var code) && code == Measures.SubjectCode)
        {
            return FactorRule.Cross;
        }

        return values.Length > 0 && values[0] is string s ? s : string.Empty;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
