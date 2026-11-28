using System.Globalization;
using System.Windows.Data;
using AL.ViewModels;

namespace AL.Views;

/// <summary>Коэффициент ярлыка пар – тем же показом, что в таблице названий (1/3 – дробью; FactorRule.Format, 13.10.2026).</summary>
public sealed class FactorTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object? parameter, CultureInfo culture)
        => value is double d ? FactorRule.Format(d) : string.Empty;

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
