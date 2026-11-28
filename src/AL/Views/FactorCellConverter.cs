using System.Globalization;
using System.Windows.Data;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// ЯЧЕЙКА КОЭФФИЦИЕНТА ПЕРЕВОДА в таблице «Справочника объектов»: невозможный для записи
/// коэффициент (пара без собственного измерителя названия; у денежного – любой) показывается крестиком «×» – как невозможные
/// значения в «Остатках и оборотах» (решение пользователя, 25.09.2026). Правило – то же, что
/// запирает ячейку (ObjectsRefViewModel.FactorImpossible). Значения: [0] – коэффициент,
/// [1] – измеритель названия (служебный «__Тип»); параметр – имя столбца.
/// </summary>
public sealed class FactorCellConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        var measure = values.Length > 1 && values[1] is not (null or DBNull)
                      && int.TryParse(values[1].ToString(), out var m) ? m : -1;
        if (AL.Data.PriceCatalog.IsCurrency(parameter as string))
            return measure != AL.Data.Measures.Sum.Code ? FactorRule.Cross
                : values.Length > 0 && values[0] is string currency ? currency : string.Empty;
        if (ObjectsRefViewModel.FactorImpossible(measure, parameter as string))
        {
            return FactorRule.Cross;
        }

        return values.Length > 0 && values[0] is double d
            ? FactorRule.Format(d)   // 1/3 – дробью (13.10.2026)
            : string.Empty;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
