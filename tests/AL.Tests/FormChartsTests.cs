using System.Globalization;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 462 (решения пользователя, 23.10.2026; «5. Формы»):
/// а) ширины столбцов перетащенной таблицы ссылки меняются мышью на листе (граница столбцов тянется), сохраняются с формой, переживают
///    пересчёт и выгрузку в PDF; другой набор столбцов – снова поровну;
/// б) диаграмма отчёта половины окна вставляется на лист (значком либо перетаскиванием): живая – отчёт, ветвь, столбец, вид помнит,
///    пересчитывается при открытии листа; вид меняется на листе; пропавшая ветвь – пометка; выгрузка в PDF – картинкой;
/// в) на листе диаграмма рисуется (OxyPlot) и мышь не перехватывает.
/// </summary>
[Collection("Настройки программы")]
public sealed class FormChartsTests : IDisposable
{
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private static readonly DateTime M = new(2026, 1, 1, 10, 0, 0);

    private readonly TestBase _db = new();
    private readonly List<SavedReport> _reportsBefore;
    private readonly List<SavedForm> _formsBefore;
    private readonly int _chartShownBefore;
    private readonly MainHost.DialogStub _dialog = new();
    private readonly MainHost.ShellStub _shell = new();
    private readonly SavedReportsViewModel _saved;
    private readonly SavedReport _report;

    public FormChartsTests()
    {
        _reportsBefore = UserSettings.Current.SavedReports;
        _formsBefore = UserSettings.Current.SavedForms;
        _chartShownBefore = UserSettings.Current.GetViewMode(BalanceReportViewModel.ChartShownKey, 0);
        UserSettings.Current.SavedReports = new();
        UserSettings.Current.SavedForms = new();
        UserSettings.Current.SetViewMode(BalanceReportViewModel.ChartShownKey, 0);

        var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
        var setup = new BalanceReportSetupViewModel(_db.Repo, state, _dialog, _shell);
        _saved = new SavedReportsViewModel(_db.Repo, _shell, _dialog, state, setup);
        _report = new SavedReport
        {
            Name = "Склад",
            PeriodPreset = BalanceReportSetupViewModel.Custom,
            DateTo = new DateTime(2099, 1, 1).ToString(CultureInfo.CurrentCulture),
            UseQuantity = true,
            UseClosing = true,
            FilterPlanned = null,
            SubjectAuto = false,
            Hierarchy = new List<SavedChar> { new() { Category = "Объект", Name = "Название" } }
        };
        UserSettings.Current.SavedReports.Add(_report);

        Add("Стол", 3);
        Add("Стул", 5);
    }

    public void Dispose()
    {
        UserSettings.Current.SavedReports = _reportsBefore;
        UserSettings.Current.SavedForms = _formsBefore;
        UserSettings.Current.SetViewMode(BalanceReportViewModel.ChartShownKey, _chartShownBefore);
        _db.Dispose();
    }

    private int Ref(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } f
            ? Convert.ToInt32(f)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private void Add(string name, int qty)
        => _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(Ref(name), M, qty, null, null) }, NoValues, NoValues);

    private FormEditorViewModel Editor(SavedForm form) => new(_dialog, _shell, form, null, _saved);

    private static ReportRow RowOf(BalanceReportViewModel report, string label) => report.Rows.Single(r => r.Label.Trim() == label);

    private static T? Find<T>(System.Windows.DependencyObject root) where T : System.Windows.DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T found)
            {
                return found;
            }

            if (Find<T>(child) is { } deeper)
            {
                return deeper;
            }
        }

        return null;
    }

    [Fact]
    public void а_Ширины_столбцов_таблицы_ссылки()
        => UiThread.Run(() =>
        {
            var form = new SavedForm { Name = "Справка" };
            FormStore.Save(form);
            var editor = Editor(form);
            editor.ShowReport(_report);
            var shown = (BalanceReportViewModel)editor.ReportPane!;
            var table = editor.AddLink(FormElement.RowKind, RowOf(shown, "Стол"), null, 40, 40)!;
            table.ResizeTo(600, 80);
            var cols = table.Grid.Cols;
            Assert.Equal(2, cols);
            Assert.Null(table.ColumnWidths);                                     // по умолчанию – поровну

            var view = new AL.Views.FormEditorView { DataContext = editor };
            var win = new System.Windows.Window { Content = view, Width = 1600, Height = 1000, ShowInTaskbar = false,
                WindowStyle = System.Windows.WindowStyle.None };
            win.Show();
            try
            {
                for (var i = 0; i < 4; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
                var sheet = (System.Windows.FrameworkElement)view.FindName("Sheet");
                var grid = Find<AL.Views.FormLinkTable>(sheet)!;
                var before = grid.ColumnDefinitions.Select(c => c.ActualWidth).ToList();
                Assert.All(before, w => Assert.Equal(before[0], w, 1));

                // Граница первого столбца – ручка; в правке видна, тянется на 60 точек.
                var grips = grid.Children.OfType<System.Windows.Controls.Primitives.Thumb>().ToList();
                Assert.Equal(cols - 1, grips.Count);
                Assert.All(grips, g => Assert.Equal(System.Windows.Visibility.Visible, g.Visibility));
                grips[0].RaiseEvent(new System.Windows.Controls.Primitives.DragDeltaEventArgs(60, 0));
                grips[0].RaiseEvent(new System.Windows.Controls.Primitives.DragCompletedEventArgs(60, 0, false));
                UiThread.DoEvents();
                win.UpdateLayout();
                var after = grid.ColumnDefinitions.Select(c => c.ActualWidth).ToList();
                Assert.Equal(before[0] + 60, after[0], 1);
                Assert.Equal(before[1] - 60, after[1], 1);
                Assert.Equal(before.Sum(), after.Sum(), 1);                    // ширина таблицы прежняя
                Assert.NotNull(table.ColumnWidths);
                Assert.Equal(cols, table.ColumnWidths!.Count);
                Assert.True(editor.IsDirty);

                // Просмотр – ручек нет.
                editor.IsEditMode = false;
                UiThread.DoEvents();
                Assert.All(grips, g => Assert.Equal(System.Windows.Visibility.Collapsed, g.Visibility));
                editor.IsEditMode = true;
            }
            finally
            {
                win.Close();
            }

            var widths = table.ColumnWidths!.ToList();
            Assert.True(editor.Save());
            var reopened = Editor(FormStore.Find("Справка")!);
            Assert.Equal(widths, reopened.Elements[0].ColumnWidths);

            // PDF – со своими ширинами (выгрузка проходит).
            var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AL-forms-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                Assert.True(reopened.ExportPdf(System.IO.Path.Combine(dir, "Справка.pdf")));
            }
            finally
            {
                System.IO.Directory.Delete(dir, true);
            }

            // Не то число долей – поровну.
            Assert.True(AL.Views.FormLinkTable.Fits(widths, cols));
            Assert.False(AL.Views.FormLinkTable.Fits(widths, cols + 1));
        });

    [Fact]
    public void б_Диаграмма_на_листе_живая()
        => UiThread.Run(() =>
        {
            var form = new SavedForm { Name = "Справка" };
            FormStore.Save(form);
            var editor = Editor(form);
            Assert.Null(editor.AddChart());                                     // отчёта нет – не из чего

            editor.ShowReport(_report);
            var shown = (BalanceReportViewModel)editor.ReportPane!;
            Assert.False(shown.ChartShown);
            var chart = editor.AddChart(50, 300)!;
            Assert.True(shown.ChartShown);                                       // показ включён: видно, что ляжет на лист
            Assert.True(chart.IsChart);
            Assert.False(chart.HasProblem);
            Assert.Equal((50d, 300d), (chart.X, chart.Y));
            Assert.Contains("Диаграмма", chart.Tip);
            var slices = chart.Chart!.Slices.ToDictionary(s => s.Label, s => s.Value);
            Assert.Equal(3, slices["Стол"]);
            Assert.Equal(5, slices["Стул"]);
            Assert.Equal(ChartKind.Pie, chart.Chart.Kind);

            // Вид – на листе.
            editor.Selected = chart;
            Assert.True(editor.SelectedIsChart);
            chart.ChartType = 2;
            Assert.Equal(ChartKind.Bars, chart.Chart!.Kind);
            Assert.True(editor.Save());

            // Живая: база изменилась – лист открыт заново, доли новые, вид прежний.
            Add("Стол", 4);
            var reopened = Editor(FormStore.Find("Справка")!);
            var again = reopened.Elements.Single(e => e.IsChart);
            Assert.Equal(7, again.Chart!.Slices.Single(s => s.Label == "Стол").Value);
            Assert.Equal(ChartKind.Bars, again.Chart.Kind);
            Assert.False(reopened.IsDirty);

            // PDF – диаграмма картинкой.
            var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AL-forms-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                var png = AL.Views.ReportChartView.Png(again.Chart, 380, 280, 11);
                var image = System.Windows.Media.Imaging.BitmapFrame.Create(new System.IO.MemoryStream(png));
                Assert.Equal(760, image.PixelWidth);                             // вдвое крупнее блока – чёткость при печати

                var path = System.IO.Path.Combine(dir, "Справка.pdf");
                Assert.True(reopened.ExportPdf(path));
                using var pdf = PdfSharp.Pdf.IO.PdfReader.Open(path, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import);
                var resources = pdf.Pages[0].Elements.GetDictionary("/Resources")!;
                Assert.NotNull(resources.Elements.GetDictionary("/XObject"));    // картинка на странице
            }
            finally
            {
                System.IO.Directory.Delete(dir, true);
            }

            // Пропавшая ветвь – пометка, данных нет.
            var broken = FormStore.Find("Справка")!;
            broken.Elements.Single(e => e.IsChart).ChartBranch = "Всё / Шкаф";
            var bad = Editor(broken).Elements.Single(e => e.IsChart);
            Assert.True(bad.HasProblem);
            Assert.Null(bad.Chart);
        });

    [Fact]
    public void в_Диаграмма_рисуется_на_листе()
        => UiThread.Run(() =>
        {
            var form = new SavedForm { Name = "Справка" };
            FormStore.Save(form);
            var editor = Editor(form);
            var view = new AL.Views.FormEditorView { DataContext = editor };
            var win = new System.Windows.Window { Content = view, Width = 1600, Height = 1000, ShowInTaskbar = false,
                WindowStyle = System.Windows.WindowStyle.None };
            win.Show();
            try
            {
                var button = (System.Windows.Controls.Button)view.FindName("ChartButton");
                UiThread.DoEvents();
                Assert.False(button.IsEnabled);                                   // без отчёта – притушено
                editor.ShowReport(_report);
                UiThread.DoEvents();
                Assert.True(button.IsEnabled);
                editor.AddChart(40, 40);
                for (var i = 0; i < 4; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
                var block = Find<AL.Views.FormChartBlock>((System.Windows.DependencyObject)view.FindName("Sheet"))!;
                Assert.Equal(System.Windows.Visibility.Visible, block.Visibility);
                Assert.False(block.IsHitTestVisible);
                Assert.NotNull(block.Plot);
                Assert.True(block.ActualWidth > 300);
            }
            finally
            {
                win.Close();
            }
        });
}
