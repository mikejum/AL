using System;
using System.Globalization;
using System.Windows.Data;
using AL.Services;

namespace AL.Views;

/// <summary>
/// Номер операции → её ДЕЙСТВИЕ для всплывающей подсказки: «добавить», «удалить»
/// и так далее (глагол, а не «операция удаления»). Используется одинаково в списке
/// операций, в детализации и в истории объекта, чтобы подсказки везде читались одинаково.
/// </summary>
public sealed class OperationNameConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is null || value == System.DBNull.Value)
        {
            return string.Empty;
        }

        int number;
        try
        {
            number = System.Convert.ToInt32(value, CultureInfo.InvariantCulture);
        }
        catch
        {
            return string.Empty;
        }

        // ПОДСКАЗКА — С ЗАГЛАВНОЙ (общее правило Системы): преобразователь используется только
        // в подсказках (столбец «№» в таблицах и в шапках деревьев «История», «Составные части»,
        // «Вещественный состав»).
        return OperationVerbs.Title(number);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}
