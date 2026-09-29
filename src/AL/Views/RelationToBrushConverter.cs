using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace AL.Views;

/// <summary>
/// Родство строки развёрнутого отчёта → фон (те же цвета, что в дереве «Истории»): 1 — предок
/// (бледно-зелёный), 2 — потомок (бледно-розовый), иначе прозрачный. Братья и посторонние строки
/// не подсвечиваются (0).
/// </summary>
public sealed class RelationToBrushConverter : IValueConverter
{
    private static readonly Brush Ancestor = Freeze("#E6F4E6");   // предки — как в «Истории»
    private static readonly Brush Descendant = Freeze("#FBE9EF"); // потомки — как в «Истории»

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var rel = value is null or DBNull ? 0 : System.Convert.ToInt32(value, CultureInfo.InvariantCulture);
        return rel switch
        {
            1 => Ancestor,
            2 => Descendant,
            _ => Brushes.Transparent
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;

    private static Brush Freeze(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }
}
