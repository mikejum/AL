using System.Data;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 261 – СОСТАВНЫЕ ОТЧЁТЫ «ТРАССИРОВКИ» (решения пользователя, 14.10.2026). «Стол» собран из 2 досок (от АА) и 10 гвоздей.
/// а) окно «Вывод» снято: последнее окно настройки – 4-е, «Дальше» на нём нет; строки правил – «Разрезать/Разделить кучу из нескольких партий»;
/// б) «Объединить в составной отчёт»: выделенные отчёты – строками (показатель – название отчёта), ничего не выделено – пустой;
/// в) составной строится списком: верхний уровень – показатели, ниже – уровни входящих отчётов; измерители – все, заданные во входящих;
///    «Сеть» во входящем отчёте не мешает;
/// г) окно выбора («Добавить») – без составных; «Настроить» у составного – его окно; переименование входящего переносится в составной.
/// </summary>
[Collection("Настройки программы")]
public sealed class TraceCompositeTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;
    private static readonly DateTime T0 = new(2026, 5, 1, 10, 0, 0);
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public TraceCompositeTests(ITestOutputHelper output)
    {
        _out = output;
        AppClock.UseSystemTime = false;
        AppClock.Custom = T0.AddDays(10);
        UserSettings.Current.SavedTraceReports.Clear();
        UserSettings.Current.ChosenTraceReport = null;
        TraceReportStore.Reload();
    }

    public void Dispose()
    {
        UserSettings.Current.SavedTraceReports.Clear();
        UserSettings.Current.ChosenTraceReport = null;
        TraceReportStore.Reload();
        AppClock.UseSystemTime = true;
        _db.Dispose();
    }

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Live(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name && !i.Planned).Max(i => i.Id);

    private int Seed()
    {
        var aa = _db.AddSubject("АА");
        CatalogRef("Доска");
        CatalogRef("Гвоздь");
        var t1 = T0.AddHours(1);
        _db.Repo.ReceiveObjects(_db.Me, aa, new[] { new PlannedExchangeItem("Доска", 0, 2m) },
            new ExchangeSideInput(t1, t1, null, NoValues, NoValues, NoValues));
        _db.Repo.AddObjectsWithMerge(_db.Me, null, t1,
            new[] { new ObjectAddData(CatalogRef("Гвоздь"), t1, 10, null, null) }, NoValues, NoValues);
        var t2 = T0.AddHours(2);
        _db.Repo.MergeObjectParts(
            new[] { new MergePartInput(Live("Доска"), WholeObject: true, null, null, null),
                    new MergePartInput(Live("Гвоздь"), WholeObject: true, null, null, null) },
            t2, t2, "Стол", new Dictionary<string, object?>(), null,
            NoValues, NoValues, NoValues, mix: false, newSum: null, newQty: 1, newMass: null);
        return Live("Стол");
    }

    private TraceSetupViewModel Setup(MainHost.ShellStub shell, int root = 0, SavedTraceReport? saved = null)
        => new(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, root, root > 0 ? "Стол" : string.Empty, saved);

    /// <summary>Два настроенных отчёта: «Детали» (количество, уровень «Название», вид «Сеть») и «Труд деталей» (только труд, без уровней).</summary>
    private void SaveTwoReports(MainHost.ShellStub shell)
    {
        var a = Setup(shell);
        a.ApplySample("Составные части");
        a.HideZeros = a.HideEmptyBranches = false;   // проверка не о скрытии (умолчание «да» с 19.10.2026)
        a.UseQuantity = true;
        a.UseMass = false;
        // Единица массы у «Деталей» – не основная, у «Труда деталей» – основная: в составном разные – берётся основная (14.10.2026).
        Assert.True(a.MassUnit.Items.Count > 1);
        a.MassUnit.Selected = a.MassUnit.Items.First(i => !i.Unit.IsBase);
        a.ViewMode = 3;   // «Сеть» – составной строится списком всё равно
        a.Levels.Clear();
        a.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });
        a.DetailFields.Add(new TraceField("Название", false) { Section = "Объекты" });   // без полей «Детализация» притушена (19.10.2026)
        TraceReportStore.Save(a.BuildSaved("Детали"));

        var b = Setup(shell);
        b.ApplySample("Составные части");
        b.HideZeros = b.HideEmptyBranches = false;
        b.UseQuantity = false;
        b.UseMass = false;
        b.UseLabor = true;
        b.Levels.Clear();
        TraceReportStore.Save(b.BuildSaved("Труд деталей"));
    }

    [Fact]
    public void а_Окно_Вывод_снято_и_названия_правил()
        => UiThread.Run(() =>
        {
            var setup = Setup(new MainHost.ShellStub());
            setup.NextCommand.Execute(null);   // окна правил нет (18.10.2026): «Что ищем» – второе окно настройки
            Assert.True(setup.IsFindPage);
            Assert.False(setup.ShowsNextButton);
            setup.NextCommand.Execute(null);
            Assert.True(setup.IsFindPage);   // дальше идти некуда

            var captions = TraceOperations.All.Select(r => r.Caption).ToList();
            Assert.Contains("Разрезать кучу из нескольких партий", captions);
            Assert.Contains("Разделить кучу из нескольких партий", captions);
            Assert.DoesNotContain(captions, c => c.Contains("смешан", StringComparison.Ordinal));
        });

    [Fact]
    public void б_в_Объединить_построить_списком()
    {
        var table = Seed();
        UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            SaveTwoReports(shell);

            // б) «Объединить»: выделенные – строками; ничего не выделено – пустой.
            var list = new TraceReportsViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell);
            list.Reload();
            list.SelectedReports = list.Reports.ToList();
            list.CombineCommand.Execute(true);
            Assert.Empty(Assert.IsType<TraceCompositeViewModel>(shell.Contents.Last()).Rows);
            list.CombineCommand.Execute(null);
            var composite = Assert.IsType<TraceCompositeViewModel>(shell.Contents.Last());
            Assert.Equal(new[] { "Детали", "Труд деталей" }, composite.Rows.Select(r => r.Report));
            Assert.Equal(new[] { "Детали", "Труд деталей" }, composite.Rows.Select(r => r.Indicator));
            composite.Rows[0].Indicator = "Состав стола";
            // «Сохранить как трассировочный отчёт» – поле и значок; окно остаётся. Название обычного отчёта занять нельзя.
            composite.ReportName = "Детали";
            composite.SaveReportCommand.Execute(null);
            Assert.False(TraceReportStore.Find("Детали")!.Composite);   // обычный отчёт не перезаписан
            composite.ReportName = "Сводка";
            composite.SaveReportCommand.Execute(null);
            Assert.Same(composite, shell.Contents.Last());
            Assert.Contains("Сводка", composite.SavedReportNames);

            list.SelectedReports = Array.Empty<SavedTraceReport>();
            list.Selected = null;
            list.CombineCommand.Execute(null);
            Assert.Empty(Assert.IsType<TraceCompositeViewModel>(shell.Contents.Last()).Rows);

            // в) составной – списком: верхний уровень – показатели; измерители – К (из «Детали») и Труд (из «Труда деталей»).
            var saved = TraceReportStore.Find("Сводка")!;
            Assert.True(saved.Composite);
            var run = Setup(shell, table, saved);
            Assert.True(run.IsComposite);
            Assert.True(run.MassUnit.Selected!.Unit.IsBase);   // единицы входящих разные – основная
            run.ShowCommand.Execute(null);
            Assert.True(run.ShowsGroups);
            Assert.True(run.IsResultPage);
            var columns = run.ResultView!.Table!.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToList();
            var top = run.ResultView.Cast<DataRowView>().Select(r => $"{r[0]}|{r["К"]}").ToList();
            _out.WriteLine("верх: " + string.Join("; ", top) + " | столбцы: " + string.Join(", ", columns));
            Assert.Contains("К", columns);
            Assert.Contains("Труд", columns);
            Assert.Equal("Показатель", columns[0]);   // верхний уровень составного – показатели
            Assert.Contains("Состав стола|12", top);
            Assert.Contains(top, t => t.StartsWith("Труд деталей|", StringComparison.Ordinal));

            // Ниже показателя (ветвь дерева раскрыта, 15.10.2026) – уровни входящего отчёта.
            run.ResultSelected = run.ResultView.Cast<DataRowView>().First(r => (string)r[0] == "Состав стола");
            Assert.False(run.ShowDetailCommand.CanExecute(null));   // верхний уровень составного – «Детализация» притушена
            // итог открыт раскрытым (21.10.2026) – раскрывать ветвь не нужно
            run.ResultSelected = run.ResultView!.Cast<DataRowView>().First(r => (int)r["__indent"] > 0);
            Assert.True(run.ShowDetailCommand.CanExecute(null));
            var below = run.ResultView!.Cast<DataRowView>().Select(r => $"{r[0].ToString()!.Trim()}|{r["К"]}").ToList();
            _out.WriteLine("ниже: " + string.Join("; ", below));
            Assert.Contains("Доска|2", below);
            Assert.Contains("Гвоздь|10", below);
        });
    }

    [Fact]
    public void Удаление_спрашивает_по_каждому_составному_после_подтверждения()
    {
        TraceReportStore.Save(new SavedTraceReport { Name = "Детали" });
        TraceReportStore.Save(new SavedTraceReport { Name = "Труд" });
        foreach (var name in new[] { "Убрать", "Оставить" })
        {
            TraceReportStore.Save(new SavedTraceReport
            {
                Name = name, Composite = true,
                Parts = new() { new() { Report = "Детали" }, new() { Report = "Труд" } }
            });
        }

        var dialog = new MainHost.DialogStub { Answer = false };
        var list = new TraceReportsViewModel(_db.Repo, new MainHost.StateStub(), dialog, new MainHost.ShellStub());
        list.Reload();
        var details = list.Reports.Single(r => r.Name == "Детали");
        list.DeleteCommand.Execute(details);
        Assert.Single(dialog.Questions);
        Assert.NotNull(TraceReportStore.Find("Детали"));

        dialog.Questions.Clear();
        dialog.ConfirmAnswers.Enqueue(true);
        dialog.ConfirmAnswers.Enqueue(true);
        dialog.ConfirmAnswers.Enqueue(false);
        list.DeleteCommand.Execute(details);
        Assert.Equal(3, dialog.Questions.Count);
        Assert.Equal("Отчет, который вы удаляете, входит в составной: Убрать. Удалить составной отчет?", dialog.Questions[1]);
        Assert.Equal("Отчет, который вы удаляете, входит в составной: Оставить. Удалить составной отчет?", dialog.Questions[2]);
        Assert.Null(TraceReportStore.Find("Детали"));
        Assert.Null(TraceReportStore.Find("Убрать"));
        Assert.Equal("Труд", Assert.Single(TraceReportStore.Find("Оставить")!.Parts).Report);
    }

    [Fact]
    public void г_Выбор_составного_Настроить_и_переименование()
        => UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            SaveTwoReports(shell);
            TraceReportStore.Save(new SavedTraceReport
            {
                Name = "Сводка", Composite = true,
                Parts = new() { new SavedTracePart { Report = "Детали", Indicator = "Состав" } },
            });

            // Окно выбора – и с составными (14.10.2026); «Выбрать» добавляет строки.
            var dialog = new MainHost.DialogStub();
            var composite = new TraceCompositeViewModel(_db.Repo, new MainHost.StateStub(), dialog, shell,
                TraceReportStore.Find("Сводка"));
            composite.AddCommand.Execute(null);
            var picker = Assert.IsType<TraceReportsViewModel>(shell.Contents.Last());
            Assert.True(picker.IsPickMode);
            picker.Reload();
            Assert.Contains(picker.Reports, r => r.Composite);
            picker.SelectedReports = picker.Reports.Where(r => r.Name == "Труд деталей").ToList();
            // Разметка обоих окон строится (окно выбора – со своей шапкой, окно составного – таблица и кнопки).
            foreach (var content in new System.Windows.FrameworkElement[]
                     {
                         new AL.Views.TraceReportsView { DataContext = picker },
                         new AL.Views.TraceCompositeView { DataContext = composite },
                     })
            {
                var window = new System.Windows.Window { Content = content, Width = 900, Height = 600, ShowActivated = false,
                    WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -3000, Top = -3000 };
                window.Show();
                UiThread.DoEvents();
                if (content is AL.Views.TraceReportsView reportsView)
                {
                    // Первый столбец – «Тип» (простой либо составной отчёт), за ним – «Вид» (скрыт ли в «1. Объекты»); 14.10.2026.
                    var grid = (System.Windows.Controls.DataGrid)reportsView.FindName("Grid");
                    Assert.Equal(new[] { "Тип", "Вид", "№", "Название" }, grid.Columns.Select(c => c.Header?.ToString()).ToArray());
                }
                else
                {
                    var grid = (System.Windows.Controls.DataGrid)content.FindName("Grid");
                    Assert.Equal("Отчёт", Assert.Single(grid.Columns).Header);
                }

                window.Close();
            }

            picker.PickCommand.Execute(null);
            Assert.Equal(new[] { "Детали", "Труд деталей" }, composite.Rows.Select(r => r.Report));
            composite.Selected = composite.Rows[0];
            Assert.False(composite.MoveUpCommand.CanExecute(null));
            composite.MoveDownCommand.Execute(null);
            Assert.Equal(new[] { "Труд деталей", "Детали" }, composite.Rows.Select(r => r.Report));
            Assert.False(composite.MoveDownCommand.CanExecute(null));
            composite.MoveUpCommand.Execute(null);

            // Сам себя составной выбрать не может – сообщение, строк не прибавилось.
            composite.AddReports(new[] { TraceReportStore.Find("Сводка")! });
            Assert.Equal(2, composite.Rows.Count);
            Assert.Contains("Составной отчёт не может выбрать сам себя.", dialog.Messages);

            // Другой составной – копируется его набор (с показателями): изменить и сохранить под другим именем.
            var copy = new TraceCompositeViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, null,
                new[] { TraceReportStore.Find("Сводка")! });
            Assert.Equal(new[] { "Детали|Состав" }, copy.Rows.Select(r => r.Report + "|" + r.Indicator));
            copy.ReportName = "Сводка 2";
            copy.SaveReportCommand.Execute(null);
            Assert.True(TraceReportStore.Find("Сводка 2")!.Composite);

            // «Настроить» у составного – его окно, а не настройка.
            var list = new TraceReportsViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell);
            list.Reload();
            list.Selected = list.Reports.Single(r => r.Name == "Сводка");
            list.Configure(unbound: false);
            var opened = Assert.IsType<TraceCompositeViewModel>(shell.Contents.Last());
            Assert.Equal("Состав", Assert.Single(opened.Rows).Indicator);

            // Переименование входящего – в составном тоже.
            list.Selected = list.Reports.Single(r => r.Name == "Детали");
            Assert.True(list.ApplyRename(list.Selected!, "Детали стола"));
            Assert.Equal("Детали стола", TraceReportStore.Find("Сводка")!.Parts.Single().Report);
        });

    /// <summary>
    /// ТЕСТ 282 (решение пользователя, 15.10.2026): склеенные поля входящих отчётов – в «Детализации» составного ниже верхнего уровня
    /// (все находки строки – одной составляющей); у составляющей без склеенных полей их нет; своих у составного нет.
    /// </summary>
    [Fact]
    public void д_Тест282_склеенные_поля_составляющих()
    {
        var table = Seed();
        UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            SaveTwoReports(shell);
            var parts = TraceReportStore.Find("Детали")!;
            parts.DetailFields = new() { new SavedTraceField { Section = "Объекты", Field = "Название" } };
            TraceReportStore.Save(parts);
            TraceReportStore.Save(new SavedTraceReport
            {
                Name = "Сводка", Composite = true,
                Parts = new()
                {
                    new SavedTracePart { Report = "Детали", Indicator = "Состав" },
                    new SavedTracePart { Report = "Труд деталей", Indicator = "Труд" },
                },
            });

            var run = Setup(shell, table, TraceReportStore.Find("Сводка"));
            Assert.Empty(run.DetailFields);
            run.ShowCommand.Execute(null);

            run.ResultSelected = run.ResultView!.Cast<DataRowView>().First(r => (string)r[0] == "Состав");
            // итог открыт раскрытым (21.10.2026) – раскрывать ветвь не нужно
            run.ResultSelected = run.ResultView!.Cast<DataRowView>().First(r => r[0].ToString()!.Trim() == "Доска");
            run.ShowDetailCommand.Execute(null);
            var detail = Assert.IsType<TraceDetailViewModel>(shell.Contents.Last());
            var columns = detail.Rows.Table!.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToList();
            _out.WriteLine("282 «Состав»: " + string.Join(", ", columns));
            Assert.Equal(columns.IndexOf(TraceSetupViewModel.DetailNameColumn) + 1, columns.IndexOf("Название"));
            Assert.Equal("Доска", detail.Rows[0]["Название"]);
        });
    }
}
