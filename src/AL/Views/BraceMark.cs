using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace AL.Views;

/// <summary>
/// Фигурная скобка «}» во всю свою высоту – знак склейки, как в «Остатках и оборотах» (BalanceReportSetupView.BraceGeometry).
/// «Трассировка» помечает ею условия одной группы «и» (решение пользователя, 13.10.2026: вместо слова «и»). Рисуется по
/// настоящей высоте, а не растягиванием готового рисунка, – толщина линии не плывёт.
/// </summary>
public sealed class BraceMark : FrameworkElement
{
    private static readonly Pen BracePen = MakePen();

    private static Pen MakePen()
    {
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(0xC7, 0x15, 0x85)), 1.4)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        pen.Freeze();
        return pen;
    }

    protected override Size MeasureOverride(Size availableSize) => new(12, 0);

    protected override void OnRender(DrawingContext dc)
    {
        var h = ActualHeight;
        if (h < 6)
        {
            return;
        }

        const double x = 5;      // стойка скобки
        const double tip = 11;   // носик посредине
        var mid = h / 2;
        var hook = Math.Min(5, Math.Max(2, h / 6));

        var figure = new PathFigure { StartPoint = new Point(1, 1), IsClosed = false, IsFilled = false };
        figure.Segments.Add(new QuadraticBezierSegment(new Point(x, 1), new Point(x, 1 + hook), true));
        figure.Segments.Add(new LineSegment(new Point(x, mid - hook), true));
        figure.Segments.Add(new QuadraticBezierSegment(new Point(x, mid), new Point(tip, mid), true));
        figure.Segments.Add(new QuadraticBezierSegment(new Point(x, mid), new Point(x, mid + hook), true));
        figure.Segments.Add(new LineSegment(new Point(x, h - 1 - hook), true));
        figure.Segments.Add(new QuadraticBezierSegment(new Point(x, h - 1), new Point(1, h - 1), true));

        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        dc.DrawGeometry(null, BracePen, geometry);
    }
}

/// <summary>
/// Номер строки списка (ItemsControl.AlternationIndex при большом AlternationCount) → отступ ступени, как у отчётной иерархии
/// «Остатков и оборотов» (CharacteristicItem.Indent: 20 на уровень). Номер пересчитывается при вставке и перестановке строк.
/// </summary>
public sealed class StepIndentConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => new Thickness((value is int i ? i : 0) * 20, 0, 0, 0);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}
