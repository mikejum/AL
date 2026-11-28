using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace AL.Views;

/// <summary>Внешний периметр объединения среды и строки контрагента, без внутренних дуг и линий.</summary>
public sealed class ZeroSubjectOutlineConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length != 3 || values.Any(v => v is not double d || d <= 0))
            return Geometry.Empty;
        var width = (double)values[0];
        var height = (double)values[1];
        var rowHeight = (double)values[2];
        const double radius = 32;
        const double inset = 1.5;
        var circle = new EllipseGeometry(new Point(radius, height / 2), radius - inset, radius - inset);
        var row = new RectangleGeometry(new Rect(radius, (height - rowHeight) / 2 + inset,
            Math.Max(0, width - inset), Math.Max(0, rowHeight - 2 * inset)), 3, 3);
        return Geometry.Combine(circle, row, GeometryCombineMode.Union, null);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
