using System.Globalization;
using System.Windows.Data;
using AL.Data;
using AL.Services;

namespace AL.Views;

/// <summary>Номера действий в словаре отчёта; сами значения фильтров остаются прежними.</summary>
public sealed class ActionDictionaryCaptionConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        var text = values.ElementAtOrDefault(0) as string ?? string.Empty;
        if (values.ElementAtOrDefault(2) is not true
            || !OperationAction.IsAction(values.ElementAtOrDefault(1) as string)) return text;
        var code = OperationAction.Current.FirstOrDefault(c => OperationAction.NameOf(c) == text);
        return code != 0 ? $"{code}. {Lang.T(text)}"
            : text == OperationAction.Undefined ? $"— {Lang.T(text)}" : text;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
