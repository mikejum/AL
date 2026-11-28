using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AL.ViewModels;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Series;
using OxyPlot.Wpf;

namespace AL.Views;

/// <summary>
/// ДИАГРАММА ОТЧЁТА – РИСУЕТ OxyPlot (решение пользователя, 23.10.2026; MIT, версия закреплена в AL.csproj). Библиотека – только
/// в этом файле: её имена (VerticalAlignment, FontWeights…) совпадают с именами WPF. Данные и правила – ReportChartModel.
/// </summary>
public partial class ReportChartView : UserControl
{
    /// <summary>
    /// Палитра долей – проверенная на различимость при дальтонизме (восемь цветов, порядок постоянный); «Прочие» – серые.
    /// Цвет закреплён за местом доли в порядке отчёта, а не за её величиной.
    /// </summary>
    private static readonly string[] Palette = { "#2A78D6", "#EB6834", "#1BAF7A", "#EDA100", "#E87BA4", "#008300", "#6250D6", "#E34948" };

    private const string OtherColor = "#B0B0B0";

    /// <summary>Столбец с минусом – красным, как минус в таблицах отчётов.</summary>
    private const string NegativeColor = "#E34948";

    private readonly PlotView _plot;

    public ReportChartView()
    {
        InitializeComponent();
        // Подсказка – под мышью, без нажатия; сдвига и масштаба колёсиком нет (диаграмма отчёта не карта).
        var controller = new PlotController();
        controller.UnbindAll();
        controller.BindMouseEnter(OxyPlot.PlotCommands.HoverSnapTrack);
        _plot = new PlotView { Controller = controller, Background = System.Windows.Media.Brushes.White };
        PlotHost.Content = _plot;
        Loaded += (_, _) => { FitWidths(); QueueRedraw(); };
        Unloaded += (_, _) => _plot.Model = null;
        IsVisibleChanged += (_, _) =>
        {
            _plot.Model = null;
            if (IsVisible) QueueRedraw();
        };
        DataContextChanged += (_, e) =>
        {
            _plot.Model = null; // Старый рисунок не должен переживать смену отчёта.
            if (e.OldValue is ReportChartModel old)
            {
                old.DataChanged -= OnDataChanged;
                old.BranchFollowed -= OnBranchFollowed;
            }

            if (e.NewValue is ReportChartModel vm)
            {
                vm.DataChanged += OnDataChanged;
                vm.BranchFollowed += OnBranchFollowed;
            }

            QueueRedraw();
        };
    }

    /// <summary>Нарисованная модель (тесты и выгрузка).</summary>
    public PlotModel? Plot => _plot.Model;

    private bool _redrawQueued;

    private void OnDataChanged(object? sender, EventArgs e) => QueueRedraw();

    private void QueueRedraw()
    {
        if (_redrawQueued) return;
        _redrawQueued = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
        {
            _redrawQueued = false;
            FitWidths();
            Redraw();
        }));
    }

    /// <summary>Ветвь сменилась вслед за строкой таблицы – мигнуть списком «Ветвь» (решение пользователя, 25.10.2026).</summary>
    private void OnBranchFollowed(object? sender, EventArgs e)
    {
        if (IsVisible)
        {
            FlashEffects.PulseBorder(BranchFlash);
        }
    }

    /// <summary>
    /// ШИРИНА СПИСКОВ – ПО СОДЕРЖИМОМУ (решение пользователя, 23.10.2026): самый длинный пункт плюс поле и стрелка; длинная подпись
    /// ветви или столбца не обрезается, полоса над диаграммой переносится в узком окне.
    /// </summary>
    private void FitWidths()
    {
        foreach (var box in new[] { BranchBox, ColumnBox, KindBox })
        {
            box.Width = Math.Clamp(WidestItem(box) + 46, 80, 520);
        }

        // Числовое поле в отчёте одно – выбирать нечего, списка «Столбец» нет (решение пользователя, 25.10.2026).
        ColumnPanel.Visibility = (DataContext as ReportChartModel)?.Columns.Count > 1 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
    }

    private static double WidestItem(ComboBox box)
    {
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(box).PixelsPerDip;
        var face = new System.Windows.Media.Typeface(box.FontFamily, box.FontStyle, box.FontWeight, box.FontStretch);
        var widest = 0d;
        foreach (var item in box.Items)
        {
            var text = new System.Windows.Media.FormattedText(item?.ToString() ?? string.Empty, CultureInfo.CurrentCulture,
                System.Windows.FlowDirection.LeftToRight, face, box.FontSize, System.Windows.Media.Brushes.Black, dpi);
            widest = Math.Max(widest, text.WidthIncludingTrailingWhitespace);
        }

        return widest;
    }

    private void Redraw()
    {
        var data = (DataContext as ReportChartModel)?.Data;
        NoteText.Text = data?.Note ?? string.Empty;
        NoteText.Visibility = NoteText.Text.Length > 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        var empty = data is null || data.Slices.Count == 0;
        EmptyText.Visibility = empty ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        _plot.Model = empty ? null : Build(data!);
    }

    /// <summary>Модель OxyPlot по данным – и для экрана, и для выгрузки в картинку.</summary>
    /// <param name="fontSize">Размер шрифта подписей (диаграмма листа «Формы» – шрифт блока); заголовок – на 2 крупнее.</param>
    public static PlotModel Build(ChartData data, double fontSize = 13)
    {
        var model = new PlotModel
        {
            Culture = CultureInfo.GetCultureInfo("ru-RU"),
            Background = OxyColors.White,
            TextColor = OxyColor.Parse("#0B0B0B"),
            PlotAreaBorderThickness = new OxyThickness(0),
            DefaultFont = "Segoe UI",
            DefaultFontSize = fontSize,
            Title = data.Title,
            TitleFontSize = fontSize + 2,
            TitleFontWeight = 600,
            Subtitle = data.Subtitle,
            SubtitleFontSize = fontSize,
            SubtitleColor = OxyColor.Parse("#52514E"),
            TitleHorizontalAlignment = TitleHorizontalAlignment.CenteredWithinView
        };

        if (ReportChartModel.IsRound(data.Kind))
        {
            // Доля – в подписи снаружи («Анна: 1 240 (38%)»): внутри мелкого сектора процент не помещался.
            var pie = new WrappingPieSeries
            {
                StartAngle = -90,
                AngleSpan = 360,
                Diameter = 0.72,
                // КОЛЬЦЕВАЯ – та же круговая с отверстием (23.10.2026).
                InnerDiameter = data.Kind == ChartKind.Donut ? 0.55 : 0,
                Stroke = OxyColors.White,
                StrokeThickness = data.Slices.Count > 1 ? 2 : 0,   // у единственного сектора черта стыка не нужна
                InsideLabelFormat = string.Empty,
                OutsideLabelFormat = "{1}",   // подписи с долей рисует WrappingPieSeries
                TickHorizontalLength = 6,
                TickRadialLength = 8,
                TextColor = OxyColor.Parse("#0B0B0B"),
                TrackerFormatString = "{1} ({3:P0})"
            };
            foreach (var s in data.Slices)
            {
                pie.Slices.Add(new PieSlice($"{s.Label}: {s.ValueText}", s.Value) { Fill = ColorOf(s.Slot) });
            }

            model.Series.Add(pie);
            return model;
        }

        var labels = data.Slices.Select(s => s.Label).ToArray();
        // ГОРИЗОНТАЛЬНАЯ – столбцы лёжа (23.10.2026): длинные названия читаются без наклона; первая строка отчёта – сверху.
        var horizontal = data.Kind == ChartKind.HorizontalBars;
        var category = new CategoryAxis
        {
            Position = horizontal ? AxisPosition.Left : AxisPosition.Bottom,
            Key = "c",
            StartPosition = horizontal ? 1 : 0,
            EndPosition = horizontal ? 0 : 1,
            ItemsSource = labels,
            AxislineStyle = LineStyle.Solid,
            AxislineColor = OxyColor.Parse("#C0C0C0"),
            TicklineColor = OxyColor.Parse("#C0C0C0"),
            GapWidth = 0.6,
            // Много либо длинных подписей – наклонно, иначе налезают друг на друга.
            Angle = !horizontal && (labels.Length > 6 || labels.Any(l => l.Length > 12)) ? -35 : 0
        };
        var value = new LinearAxis
        {
            Position = horizontal ? AxisPosition.Bottom : AxisPosition.Left,
            Key = "v",
            MajorGridlineStyle = LineStyle.Solid,
            MajorGridlineColor = OxyColor.Parse("#E0E0E0"),
            AxislineStyle = LineStyle.None,
            TicklineColor = OxyColors.Transparent,
            StringFormat = "#,##0.##",
            // ПОЛЕ ДЛЯ ПОДПИСЕЙ ЧИСЕЛ – В ТОЧКАХ, А НЕ ДОЛЕЙ ДИАПАЗОНА (замечание пользователя, 23.10.2026): прежде при отрицательных
            // значениях подпись минуса обрезалась краем, а расстояние от подписей категорий до столбцов зависело от данных.
            MinimumPadding = 0,
            MaximumPadding = 0,
            ExtraGridlines = new[] { 0.0 },
            ExtraGridlineColor = OxyColor.Parse("#888888")
        };
        if (data.Slices.All(s => s.Value >= 0))
        {
            value.Minimum = 0;
        }

        // Подпись числа стоит за концом столбца: у горизонтальной нужна ширина самой длинной, у столбчатой – высота строки.
        var room = horizontal
            ? data.Slices.Select(s => s.Value.ToString("#,##0.##", model.Culture).Length).DefaultIfEmpty(1).Max() * fontSize * 0.62 + 12
            : fontSize * 1.9;
        value.MinimumDataMargin = data.Slices.Any(s => s.Value < 0) ? room : 0;
        value.MaximumDataMargin = data.Slices.Any(s => s.Value > 0) ? room : 0;

        model.Axes.Add(category);
        model.Axes.Add(value);
        var bars = new BarSeries
        {
            XAxisKey = "v",
            YAxisKey = "c",
            FillColor = OxyColor.Parse(Palette[0]),
            NegativeFillColor = OxyColor.Parse(NegativeColor),
            StrokeThickness = 0,
            // У нулевого столбца подписи нет: «0» ложился на ось и обрезался (замечание пользователя, 23.10.2026).
            LabelFormatString = "{0:#,##0.##;-#,##0.##;''}",
            LabelPlacement = LabelPlacement.Outside,
            TextColor = OxyColor.Parse("#0B0B0B"),
            TrackerFormatString = "{1}: {2:#,##0.####}"
        };
        foreach (var s in data.Slices)
        {
            bars.Items.Add(s.Slot < 0 ? new BarItem(s.Value) { Color = OxyColor.Parse(OtherColor) } : new BarItem(s.Value));
        }

        model.Series.Add(bars);
        return model;
    }

    /// <summary>
    /// Диаграмма картинкой PNG для PDF формы (23.10.2026): размер блока в точках листа, разрешение вдвое (192 точки на дюйм) – чёткость
    /// при печати.
    /// </summary>
    public static byte[] Png(ChartData data, double width, double height, double fontSize)
    {
        var exporter = new PngExporter
        {
            Width = Math.Max(16, (int)Math.Round(width * 2)),
            Height = Math.Max(16, (int)Math.Round(height * 2)),
            Resolution = 192
        };
        using var stream = new System.IO.MemoryStream();
        exporter.Export(Build(data, fontSize > 0 ? fontSize : 11), stream);
        return stream.ToArray();
    }

    private static OxyColor ColorOf(int slot)
        => OxyColor.Parse(slot < 0 ? OtherColor : Palette[slot % Palette.Length]);
}

/// <summary>
/// ДИАГРАММА НА ЛИСТЕ «ФОРМЫ» (решение пользователя, 23.10.2026): та же картинка, что рядом с отчётом (ReportChartView.Build), без
/// подсказок и мыши – блок листа двигают и растягивают; шрифт подписей – шрифт блока. Данных нет – надпись «Нет данных для диаграммы.».
/// </summary>
public sealed class FormChartBlock : ContentControl
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(
        nameof(Data), typeof(ChartData), typeof(FormChartBlock), new PropertyMetadata(null, (d, _) => ((FormChartBlock)d).Redraw()));

    public ChartData? Data
    {
        get => (ChartData?)GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    public static readonly DependencyProperty ChartFontSizeProperty = DependencyProperty.Register(
        nameof(ChartFontSize), typeof(double), typeof(FormChartBlock), new PropertyMetadata(11d, (d, _) => ((FormChartBlock)d).Redraw()));

    public double ChartFontSize
    {
        get => (double)GetValue(ChartFontSizeProperty);
        set => SetValue(ChartFontSizeProperty, value);
    }

    private readonly PlotView _plot;

    public FormChartBlock()
    {
        var controller = new PlotController();
        controller.UnbindAll();
        _plot = new PlotView { Controller = controller, Background = System.Windows.Media.Brushes.White, IsHitTestVisible = false };
        Focusable = false;
        Redraw();
    }

    /// <summary>Нарисованная модель (тесты).</summary>
    public PlotModel? Plot => _plot.Model;

    private void Redraw()
    {
        if (Data is not { Slices.Count: > 0 } data)
        {
            _plot.Model = null;
            Content = new TextBlock
            {
                Text = AL.Services.Lang.T("Нет данных для диаграммы."),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = System.Windows.VerticalAlignment.Center,
                Foreground = System.Windows.Media.Brushes.Gray,
                IsHitTestVisible = false
            };
            return;
        }

        _plot.Model = ReportChartView.Build(data, ChartFontSize > 0 ? ChartFontSize : 11);
        Content = _plot;
    }
}

/// <summary>
/// КРУГОВАЯ С ПОДПИСЯМИ, НЕ ВЫХОДЯЩИМИ ЗА КРАЙ (замечание пользователя, 23.10.2026: длинные подписи справа и слева обрезались
/// краем области диаграммы). Подписи долей («Анна: 1 240 (38%)») рисует сам ряд: круг сжимается (до 0,3 от прежних 0,72), пока
/// самое длинное слово каждой подписи не уместится от выноски до края, а подписи каждой стороны – по высоте области; подпись переносится по словам (слово длиннее места – по
/// буквам); подписи одной стороны раздвигаются по высоте, чтобы не наезжать друг на друга, выноска доходит до своей подписи.
/// </summary>
public sealed class WrappingPieSeries : PieSeries
{
    private const double MinDiameter = 0.3;

    private sealed class Label
    {
        public double Cos, Sin, Y, Height;
        public string Text = string.Empty;
    }

    public override void Render(IRenderContext rc)
    {
        var area = PlotModel.PlotArea;
        var total = Slices.Sum(s => s.Value);
        var format = OutsideLabelFormat;
        if (total <= 0 || area.Width <= 0 || area.Height <= 0 || string.IsNullOrEmpty(format))
        {
            base.Render(rc);
            return;
        }

        double Width(string t) => rc.MeasureText(t, ActualFont, ActualFontSize, ActualFontWeight).Width;
        var culture = PlotModel.ActualCulture;
        var texts = Slices.Select(s => s.Label + " (" + (s.Value / total * 100).ToString("0", culture) + "%)").ToList();
        var longestWord = texts.Select(t => t.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Width).DefaultIfEmpty(0).Max()).ToList();

        var center = new ScreenPoint((area.Left + area.Right) / 2, (area.Top + area.Bottom) / 2);
        var radius = Math.Min(area.Width, area.Height) / 2;
        var labels = new List<Label>();
        var diameter = Diameter;
        for (; ; diameter -= 0.03)
        {
            labels.Clear();
            var fits = true;
            var angle = StartAngle;
            for (var i = 0; i < Slices.Count; i++)
            {
                var span = Slices[i].Value / total * AngleSpan;
                var mid = (angle + span / 2) * Math.PI / 180;
                angle += span;
                var l = new Label { Cos = Math.Cos(mid), Sin = Math.Sin(mid) };
                var room = Room(area, center, radius * diameter, l.Cos);
                fits &= longestWord[i] <= room;
                l.Text = Wrap(texts[i], Math.Max(room, 20), Width);
                l.Height = rc.MeasureText(l.Text, ActualFont, ActualFontSize, ActualFontWeight).Height;
                labels.Add(l);
            }

            fits &= labels.Where(l => l.Cos >= 0).Sum(l => l.Height + 2) <= area.Height
                && labels.Where(l => l.Cos < 0).Sum(l => l.Height + 2) <= area.Height;

            if (fits || diameter - 0.03 < MinDiameter) break;
        }

        var outer = radius * diameter;
        var saved = Diameter;
        try
        {
            // Сам круг – библиотекой, без её подписей и выносок.
            Diameter = diameter;
            OutsideLabelFormat = null;
            base.Render(rc);
        }
        finally
        {
            Diameter = saved;
            OutsideLabelFormat = format;
        }

        foreach (var l in labels)
        {
            l.Y = center.Y + (outer + TickRadialLength) * l.Sin;
        }

        Spread(labels.Where(l => l.Cos >= 0).ToList(), area);
        Spread(labels.Where(l => l.Cos < 0).ToList(), area);

        var color = ActualTextColor;
        foreach (var l in labels)
        {
            var side = l.Cos >= 0 ? 1 : -1;
            var p0 = new ScreenPoint(center.X + outer * l.Cos, center.Y + outer * l.Sin);
            var p1 = new ScreenPoint(center.X + (outer + TickRadialLength) * l.Cos, l.Y);
            var p2 = new ScreenPoint(p1.X + side * TickHorizontalLength, l.Y);
            rc.DrawLine(new[] { p0, p1, p2 }, color, 1, EdgeRenderingMode.Automatic, null, LineJoin.Bevel);
            rc.DrawText(new ScreenPoint(p2.X + side * TickLabelDistance, l.Y), l.Text, color, ActualFont, ActualFontSize, ActualFontWeight, 0,
                side > 0 ? OxyPlot.HorizontalAlignment.Left : OxyPlot.HorizontalAlignment.Right, OxyPlot.VerticalAlignment.Middle);
        }
    }

    /// <summary>Место под подпись: от конца выноски до края области (запас 4 точки).</summary>
    private double Room(OxyRect area, ScreenPoint center, double outer, double cos)
    {
        var tick = center.X + (outer + TickRadialLength) * cos;
        var start = tick + (cos >= 0 ? 1 : -1) * (TickHorizontalLength + TickLabelDistance);
        return (cos >= 0 ? area.Right - start : start - area.Left) - 4;
    }

    /// <summary>Подписи одной стороны – сверху вниз без наложения; не помещаются ниже края – сдвигаются вверх.</summary>
    private static void Spread(List<Label> side, OxyRect area)
    {
        const double gap = 2;
        side.Sort((a, b) => a.Y.CompareTo(b.Y));
        var bottom = double.NegativeInfinity;
        foreach (var l in side)
        {
            l.Y = Math.Max(l.Y, Math.Max(bottom, area.Top) + l.Height / 2);
            bottom = l.Y + l.Height / 2 + gap;
        }

        var top = area.Bottom;
        for (var i = side.Count - 1; i >= 0; i--)
        {
            var l = side[i];
            l.Y = Math.Min(l.Y, top - l.Height / 2);
            top = l.Y - l.Height / 2 - gap;
        }
    }

    /// <summary>Перенос по словам под ширину room (width – ширина строки в точках); слово длиннее места – по буквам.</summary>
    public static string Wrap(string text, double room, Func<string, double> width)
    {
        double Width(string t) => width(t);
        if (Width(text) <= room) return text;

        var lines = new List<string>();
        var line = string.Empty;
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var next = line.Length == 0 ? word : line + " " + word;
            if (Width(next) <= room)
            {
                line = next;
                continue;
            }

            if (line.Length > 0) lines.Add(line);
            line = word;
            // Слово не помещается и одно – по буквам.
            while (line.Length > 1 && Width(line) > room)
            {
                var cut = line.Length - 1;
                while (cut > 1 && Width(line[..cut]) > room) cut--;
                lines.Add(line[..cut]);
                line = line[cut..];
            }
        }

        if (line.Length > 0) lines.Add(line);
        return string.Join("\n", lines);
    }
}
