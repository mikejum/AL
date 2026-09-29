using System;
using System.Globalization;
using System.Windows.Data;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// ЯЧЕЙКА КОЭФФИЦИЕНТА ПЕРЕВОДА в таблице «Справочника объектов»: невозможный для записи
/// коэффициент («М→К» у штучного, «К→М» у весового) показывается крестиком «×» – как невозможные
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
        if (ObjectsRefViewModel.FactorImpossible(measure, parameter as string))
        {
            return "×";
        }

        return values.Length > 0 && values[0] is double d
            ? d.ToString("0.####", CultureInfo.CurrentCulture)
            : string.Empty;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
