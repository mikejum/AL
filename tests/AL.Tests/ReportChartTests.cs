using System.Data.OleDb;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 461 (решения пользователя, 23.10.2026): диаграмма рядом с таблицей «Остатков и оборотов» (и итога «Трассировки» – в
/// TracePropertiesTests). Ветвь и столбец – по текущей ячейке (строка без ветвей – её родитель); круговая – только при значениях
/// одного знака, иначе столбчатая с пояснением; «?» и «×» не входят и считаются; больше восьми долей – «Прочие». В сохранённом
/// отчёте ничего не запоминается.
/// </summary>
[Collection("Настройки программы")]
public sealed class ReportChartTests : IDisposable
{
    private readonly TestBase _db;

    public ReportChartTests()
    {
        _db = new TestBase();
        AppClock.UseSystemTime = true;
    }

    public void Dispose()
    {
        UserSettings.Current.SetViewMode(BalanceReportViewModel.ChartShownKey, 0);
        _db.Dispose();
    }

    private static ChartRow Row(int depth, string label, string value) => new(depth, label, _ => ChartCell.Parse(value));

    [Fact]
    public void Первая_диаграмма_сразу_учитывает_выбранную_ветвь()
    {
        var chart = new ReportChartModel();
        var seen = new List<ChartKind>();
        chart.DataChanged += (_, _) => { if (chart.Data is { } data) seen.Add(data.Kind); };
        chart.Load(new[] { new ChartColumn("v", "Значение") }, new[] {
            new ChartRow(0, "Ветвь", _ => ChartCell.Parse("3")),
            new ChartRow(1, "Приход", _ => ChartCell.Parse("5")),
            new ChartRow(1, "Расход", _ => ChartCell.Parse("-2"))
        }, followRow: 1);
        Assert.NotEmpty(seen);
        Assert.All(seen, kind => Assert.Equal(ChartKind.Bars, kind));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void Сохранённый_столбчатый_вид_применяется_до_первого_события_прорисовки(int kind)
    {
        var key = "test:chart-kind:" + Guid.NewGuid().ToString("N");
        UserSettings.Current.SetViewMode(key, kind);
        try
        {
            for (var reopening = 0; reopening < 2; reopening++)
            {
                var chart = new ReportChartModel();
                var drawn = new List<ChartKind>();
                chart.DataChanged += (_, _) => { if (chart.Data is { } data) drawn.Add(data.Kind); };
                chart.RememberAs(key);
                chart.Load(new[] { new ChartColumn("v", "К") }, new[] { Row(0, "А", "2"), Row(0, "Б", "3") });
                Assert.NotEmpty(drawn);
                Assert.All(drawn, actual => Assert.Equal((ChartKind)kind, actual));
            }
        }
        finally { UserSettings.Current.ViewModeByReport.Remove(key); }
    }

    [Fact]
    public void а_Тест461_разбор_ячеек()
    {
        Assert.Equal(1240.5m, ChartCell.Parse("1 240,5").Value);
        Assert.Equal(12m, ChartCell.Parse("~ 12").Value);
        Assert.Equal(-3m, ChartCell.Parse("-3").Value);
        Assert.Equal(ChartCellKind.Number, ChartCell.Parse("").Kind);
        Assert.Equal(0m, ChartCell.Parse("").Value);
        Assert.Equal(ChartCellKind.Unknown, ChartCell.Parse("5 ?").Kind);
        Assert.Equal(ChartCellKind.NotApplicable, ChartCell.Parse("×").Kind);
        Assert.Equal(7.25m, ChartCell.Parse("7", 7.25m).Value);   // точное число отчёта сильнее округлённого текста
    }

    [Fact]
    public void б_Тест461_ветвь_по_строке_и_правила_круговой()
    {
        var chart = new ReportChartModel();
        chart.Load(new[] { new ChartColumn("v", "Остаток: К") }, new[]
        {
            Row(0, "А", "10"), Row(1, "А1", "4"), Row(1, "А2", "6"),
            Row(0, "Б", "5"), Row(1, "Б1", "-2"), Row(1, "Б2", "7"),
            Row(0, "В", "?"), Row(0, "Г", "×")
        });

        // «Всё»: верхний уровень; «?» и «×» не вошли и названы.
        Assert.Equal(new[] { "Всё", "А", "Б" }, chart.Branches.Select(b => b.Caption));
        Assert.Equal(ChartKind.Pie, chart.Data!.Kind);
        Assert.Equal(new[] { "А", "Б" }, chart.Data.Slices.Select(s => s.Label));
        Assert.Contains("«?»", chart.Data.Note);
        Assert.Contains("«×»", chart.Data.Note);

        // Лист – ветвью становится его родитель; строка с ветвями – она сама.
        chart.Follow(2, null);
        Assert.Equal("Всё / А", chart.Branch!.Path);
        Assert.Equal(new[] { 4d, 6d }, chart.Data!.Slices.Select(s => s.Value));
        chart.Follow(3, "нет такого столбца");
        Assert.Equal("Б", chart.Branch!.Caption);
        Assert.Equal("v", chart.Column!.Key);

        // Разные знаки – круговая и кольцевая притушены, выбранная круговая показана столбчатой, список стоит на ней; пояснения нет
        // (решение пользователя, 23.10.2026).
        Assert.Equal(ChartKind.Bars, chart.Data!.Kind);
        Assert.Equal((int)ChartKind.Bars, chart.KindIndex);
        Assert.False(chart.Kinds[0].IsEnabled);
        Assert.False(chart.Kinds[1].IsEnabled);
        Assert.DoesNotContain("невозможна", chart.Data.Note);
        Assert.Equal(new[] { -2d, 7d }, chart.Data!.Slices.Select(s => s.Value));

        // На ветви, где круговая снова возможна, – она же: выбор пользователя помнится.
        chart.Follow(0, null);
        Assert.True(chart.Kinds[0].IsEnabled);
        Assert.Equal(ChartKind.Pie, chart.Data!.Kind);
        Assert.Equal((int)ChartKind.Pie, chart.KindIndex);

        // Кольцевая – правила круговой; горизонтальная – столбцы с минусом (23.10.2026).
        chart.KindIndex = (int)ChartKind.Donut;
        Assert.Equal(ChartKind.Donut, chart.Data!.Kind);
        Assert.Equal(new[] { 4d, 6d }, chart.Data.Slices.Select(s => s.Value));
        chart.Follow(3, null);
        Assert.Equal(ChartKind.Bars, chart.Data!.Kind);
        chart.KindIndex = (int)ChartKind.HorizontalBars;
        Assert.Equal(ChartKind.HorizontalBars, chart.Data!.Kind);
        Assert.Equal(new[] { -2d, 7d }, chart.Data.Slices.Select(s => s.Value));

        // Ноль на экране – ноль и в диаграмме, даже если точное число – остаток вычислений (ошибка пользователя, 23.10.2026).
        var zero = new ReportChartModel();
        zero.Load(new[] { new ChartColumn("v", "М") }, new[]
        {
            new ChartRow(0, "Мазь 1", _ => ChartCell.Parse("0,1", 0.1m)),
            new ChartRow(0, "Нитки", _ => ChartCell.Parse("0", -0.0000000001m)),
            new ChartRow(0, "Скипидар", _ => ChartCell.Parse("3", 3m))
        });
        Assert.Equal(ChartKind.Pie, zero.Data!.Kind);
        Assert.Equal(new[] { "Мазь 1", "Скипидар" }, zero.Data.Slices.Select(s => s.Label));

        // Новый отчёт – выбор сохраняется, если ветвь есть.
        chart.Load(chart.Columns.ToList(), new[] { Row(0, "Б", "1"), Row(1, "Б1", "1"), Row(1, "Б2", "2") });
        Assert.Equal("Всё / Б", chart.Branch!.Path);
    }

    [Fact]
    public void в_Тест461_больше_восьми_долей_Прочие()
    {
        var chart = new ReportChartModel();
        chart.Load(new[] { new ChartColumn("v", "К") },
            Enumerable.Range(1, 11).Select(i => Row(0, "Д" + i, i.ToString())).ToList());
        var slices = chart.Data!.Slices;
        Assert.Equal(ReportChartModel.PieMax, slices.Count);
        Assert.Equal(ReportChartModel.OtherLabel, slices[^1].Label);
        Assert.Equal(1d + 2 + 3 + 4, slices[^1].Value);   // самые мелкие
        Assert.Equal(-1, slices[^1].Slot);
        Assert.Equal(Enumerable.Range(0, 7), slices.Take(7).Select(s => s.Slot));
        Assert.Equal(66d, slices.Sum(s => s.Value));
    }

    // ---------- «Остатки и обороты» на настоящей базе ----------

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private sealed class Dialog : IDialogService
    {
        public void ShowMessage(string message, string title = "AL") { }
        public void ShowError(string message, string title = "Ошибка") { }
        public bool Confirm(string message, string title = "Подтверждение") => true;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private sealed class Shell : IShellHost
    {
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) => true;
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    private void Run(string sql, params object?[] args)
    {
        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        using var cmd = new OleDbCommand(sql, conn);
        foreach (var a in args)
        {
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = a ?? DBNull.Value;
        }

        cmd.ExecuteNonQuery();
    }

    private void Add(string name, string sort, string color, int qty)
    {
        var id = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
        Run("UPDATE [Справочник объектов] SET [Сорт] = ?, [Цвет] = ? WHERE [Название] = ?", sort, color, name);
        var moment = new DateTime(2025, 3, 1, 10, 0, 0);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment, new[] { new ObjectAddData(id, moment, qty, null, null) }, NoValues, NoValues);
    }

    /// <summary>Сорт → Цвет: «Венгерка» (Синий 3, Жёлтый 5), «Ренклод» (Зелёный 4).</summary>
    private BalanceReportViewModel Report(bool turnover = false)
    {
        Run("ALTER TABLE [Справочник объектов] ADD COLUMN [Сорт] TEXT(255)");
        Run("ALTER TABLE [Справочник объектов] ADD COLUMN [Цвет] TEXT(255)");
        Add("Слива", "Венгерка", "Синий", 3);
        Add("Слива 2", "Венгерка", "Жёлтый", 5);
        Add("Слива 3", "Ренклод", "Зелёный", 4);
        return new BalanceReportViewModel(_db.Repo, new Shell(), new Dialog(),
            new BalanceReportParams(new List<int>(), new DateTime(2025, 1, 1), new DateTime(2025, 12, 31),
                UseQty: true, UseMass: false, UseSum: false,
                UseOpening: false, UseTurnover: turnover, UseClosing: true,
                TurnoverNet: true, ShowIncome: true, ShowExpense: true,
                new[] { new CharacteristicKey("Объект", "Сорт"), new CharacteristicKey("Объект", "Цвет") },
                HideZeroRows: true, FilterPlanned: CurrentObjectsViewModel.PlannedActual));
    }

    [Fact]
    public void г_Тест461_Остатки_и_обороты_ветвь_и_столбец_по_ячейке()
        => UiThread.Run(() =>
        {
            var report = Report();
            report.ChartShown = true;
            var chart = report.Chart;
            Assert.Single(chart.Columns);
            Assert.Contains("←Остаток", chart.Column!.Caption);
            // Показ – сразу по выбранной строке: первая строка «Венгерка» с ветвями – её цвета; «Всё» – выбором в списке.
            Assert.Equal("Всё / Венгерка", chart.Branch!.Path);
            chart.Branch = chart.Branches[0];
            Assert.Equal(new[] { ("Венгерка", 8d), ("Ренклод", 4d) }, chart.Data!.Slices.Select(s => (s.Label, s.Value)));

            // Выбранный лист «Синий» – ветвь «Венгерка», её цвета.
            report.Selected = report.Rows.First(r => r.Label.Trim() == "Синий");
            report.FollowChart(chart.Column.Key);
            Assert.Equal("Всё / Венгерка", chart.Branch!.Path);
            Assert.Equal(new[] { ("Жёлтый", 5d), ("Синий", 3d) }, chart.Data!.Slices.Select(s => (s.Label, s.Value)).OrderBy(x => x.Label));

            // Скрытая диаграмма за выбором не следует; показ помнится в параметрах программы, а не в отчёте.
            report.ChartShown = false;
            report.Selected = report.Rows.First(r => r.Label.Trim() == "Ренклод");
            report.FollowChart(null);
            Assert.Equal("Всё / Венгерка", chart.Branch!.Path);
            Assert.Equal(0, UserSettings.Current.GetViewMode(BalanceReportViewModel.ChartShownKey, 0));
        });

    /// <summary>
    /// ТЕСТ 477 (решение пользователя, 25.10.2026): «ОСТАТКИ И ОБОРОТЫ» – столбец диаграммы только из списка «Столбец», как в «Трассировке» (тест 476):
    /// текущая ячейка таблицы его не меняет; ветвь по-прежнему следует за строкой.
    /// </summary>
    [Fact]
    public void е_Тест477_столбец_диаграммы_не_следует_за_ячейкой()
    {
        UiThread.Run(() =>
        {
            var report = Report(turnover: true);
            var view = new AL.Views.BalanceReportView { DataContext = report };
            var window = new System.Windows.Window { Content = view, Width = 1400, Height = 700, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -3000, Top = -3000 };
            window.Show();
            try
            {
                report.ChartShown = true;
                for (var i = 0; i < 4; i++) { UiThread.DoEvents(); window.UpdateLayout(); }
                var chart = report.Chart;
                Assert.True(chart.Columns.Count >= 2);
                var chosen = chart.Columns[0];
                chart.Column = chosen;

                var grid = (System.Windows.Controls.DataGrid)view.FindName("Grid");
                var other = grid.Columns.First(c => c.SortMemberPath == chart.Columns[1].Key);
                var row = grid.Items.Cast<object>().First();
                grid.CurrentCell = new System.Windows.Controls.DataGridCellInfo(row, other);
                UiThread.DoEvents();
                Assert.Same(chosen, chart.Column);

                // ТЕСТ 479 (решение пользователя, 25.10.2026): столбцов два – список «Столбец» виден.
                var chartView = (AL.Views.ReportChartView)view.FindName("ChartView");
                Assert.Equal(System.Windows.Visibility.Visible, ((System.Windows.FrameworkElement)chartView.FindName("ColumnPanel")).Visibility);

                // ТЕСТ 479: выбор ветви в списке – без мигания; ветвь сменилась вслед за строкой – мигает рамка списка «Ветвь».
                var flash = (System.Windows.Controls.Border)chartView.FindName("BranchFlash");
                var follows = 0;
                chart.BranchFollowed += (_, _) => follows++;
                // Мигание от прежних переходов (показ диаграммы, текущая ячейка) – погасить.
                flash.BeginAnimation(System.Windows.UIElement.OpacityProperty, null);
                flash.BeginAnimation(System.Windows.Controls.Border.BorderThicknessProperty, null);
                chart.Branch = chart.Branches[0];
                UiThread.DoEvents();
                Assert.Equal(0, follows);
                Assert.False(flash.HasAnimatedProperties);

                // Ветвь следует за строкой: лист «Синий» – ветвь «Венгерка».
                report.Selected = report.Rows.First(r => r.Label.Trim() == "Синий");
                UiThread.DoEvents();
                Assert.Equal("Всё / Венгерка", chart.Branch!.Path);
                Assert.Same(chosen, chart.Column);
                Assert.Equal(1, follows);
                Assert.True(flash.HasAnimatedProperties);

                // Строка той же ветви – ветвь не сменилась, мигания нет.
                report.Selected = report.Rows.First(r => r.Label.Trim() == "Жёлтый");
                UiThread.DoEvents();
                Assert.Equal(1, follows);
            }
            finally
            {
                report.ChartShown = false;
                window.Close();
            }
        });
    }

    [Fact]
    public void д_Тест461_окно_рядом_с_таблицей()
    {
        UiThread.Run(() =>
        {
            var report = Report();
            var view = new AL.Views.BalanceReportView { DataContext = report };
            var window = new System.Windows.Window { Content = view, Width = 1400, Height = 700, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -3000, Top = -3000 };
            window.Show();
            try
            {
                var chartView = (AL.Views.ReportChartView)view.FindName("ChartView");
                for (var i = 0; i < 3; i++) { UiThread.DoEvents(); window.UpdateLayout(); }
                Assert.False(chartView.IsVisible);

                var toggle = UiThread.Find<System.Windows.Controls.Primitives.ToggleButton>(view)
                    .Single(t => Equals(t.ToolTip, Lang.T("Показать/скрыть диаграмму")));
                toggle.IsChecked = true;
                for (var i = 0; i < 4; i++) { UiThread.DoEvents(); window.UpdateLayout(); }
                Assert.True(report.ChartShown);
                Assert.True(chartView.IsVisible);
                Assert.True(chartView.ActualWidth > 280);
                // ТЕСТ 479 (решение пользователя, 25.10.2026): числовое поле одно – списка «Столбец» нет.
                Assert.Single(report.Chart.Columns);
                Assert.Equal(System.Windows.Visibility.Collapsed, ((System.Windows.FrameworkElement)chartView.FindName("ColumnPanel")).Visibility);
                var pie = Assert.IsAssignableFrom<OxyPlot.Series.PieSeries>(chartView.Plot!.Series.Single());
                Assert.Equal(2, pie.Slices.Count);

                // Снимок – для глаз (в %TEMP%).
                var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)view.ActualWidth, (int)view.ActualHeight, 96, 96,
                    System.Windows.Media.PixelFormats.Pbgra32);
                bmp.Render(view);
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                using (var f = System.IO.File.Create(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AL-report-chart.png")))
                {
                    enc.Save(f);
                }

                // ШИРИНА СПИСКОВ – ПО СОДЕРЖИМОМУ (23.10.2026): длинный столбец шире короткого вида, подпись помещается.
                var branchBox = (System.Windows.Controls.ComboBox)chartView.FindName("BranchBox");
                var columnBox = (System.Windows.Controls.ComboBox)chartView.FindName("ColumnBox");
                var kindBox = (System.Windows.Controls.ComboBox)chartView.FindName("KindBox");
                Assert.True(columnBox.Width > kindBox.Width);
                Assert.True(columnBox.Width >= 46 + new System.Windows.Media.FormattedText(report.Chart.Column!.Caption,
                    System.Globalization.CultureInfo.CurrentCulture, System.Windows.FlowDirection.LeftToRight,
                    new System.Windows.Media.Typeface(columnBox.FontFamily, columnBox.FontStyle, columnBox.FontWeight, columnBox.FontStretch),
                    columnBox.FontSize, System.Windows.Media.Brushes.Black, 1).WidthIncludingTrailingWhitespace - 1);
                Assert.True(branchBox.Width >= 80);

                // Кольцевая и горизонтальная (23.10.2026).
                void Snap(string file)
                {
                    for (var i = 0; i < 3; i++) { UiThread.DoEvents(); window.UpdateLayout(); }
                    var b = new System.Windows.Media.Imaging.RenderTargetBitmap((int)view.ActualWidth, (int)view.ActualHeight, 96, 96,
                        System.Windows.Media.PixelFormats.Pbgra32);
                    b.Render(view);
                    var e = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    e.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(b));
                    using var s = System.IO.File.Create(System.IO.Path.Combine(System.IO.Path.GetTempPath(), file));
                    e.Save(s);
                }

                report.Chart.KindIndex = (int)ChartKind.Donut;
                Snap("AL-report-chart-donut.png");
                Assert.True(Assert.IsAssignableFrom<OxyPlot.Series.PieSeries>(chartView.Plot!.Series.Single()).InnerDiameter > 0);
                report.Chart.KindIndex = (int)ChartKind.HorizontalBars;
                Snap("AL-report-chart-hbars.png");
                Assert.Contains(chartView.Plot!.Axes, a => a is OxyPlot.Axes.CategoryAxis { Position: OxyPlot.Axes.AxisPosition.Left });
                // У нулевого столбца подписи нет (замечание пользователя, 23.10.2026).
                var barFormat = ((OxyPlot.Series.BarSeries)chartView.Plot!.Series.Single()).LabelFormatString;
                var ru = System.Globalization.CultureInfo.GetCultureInfo("ru-RU");
                Assert.Equal(string.Empty, string.Format(ru, barFormat, 0.0));
                Assert.Equal("4", string.Format(ru, barFormat, 4.0));
                Assert.Equal("-2,5", string.Format(ru, barFormat, -2.5));
                report.Chart.KindIndex = (int)ChartKind.Pie;

                // Щелчок по строке-листу – диаграмма её ветви.
                var grid = (System.Windows.Controls.DataGrid)view.FindName("Grid");
                report.Selected = report.Rows.First(r => r.Label.Trim() == "Зелёный");
                for (var i = 0; i < 3; i++) { UiThread.DoEvents(); window.UpdateLayout(); }
                Assert.Equal("Всё / Ренклод", report.Chart.Branch!.Path);
                Assert.Single(((OxyPlot.Series.PieSeries)chartView.Plot!.Series.Single()).Slices);
                Assert.NotNull(grid);

                toggle.IsChecked = false;
                for (var i = 0; i < 3; i++) { UiThread.DoEvents(); window.UpdateLayout(); }
                Assert.False(chartView.IsVisible);
            }
            finally
            {
                window.Close();
            }
        });
    }
}
