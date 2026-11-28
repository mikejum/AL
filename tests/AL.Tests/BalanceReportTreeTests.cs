using System.Data.OleDb;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 285 (решение пользователя, 15.10.2026): «Остатки и обороты» – иерархия строк раскрывается и сворачивается, как дерево:
/// кружок с плюсом/минусом у строки с ветвями, «Развернуть/свернуть все ветви», двойной щелчок и Enter – тот же кружок; отчёт
/// открывается свёрнутым до верхнего уровня; поиск находит и в свёрнутых ветвях. Галочка «Развернуть отчётную иерархию» снята.
/// </summary>
public sealed class BalanceReportTreeTests : IDisposable
{
    private readonly TestBase _db;

    public BalanceReportTreeTests()
    {
        _db = new TestBase();
        AppClock.UseSystemTime = true;
    }

    public void Dispose() => _db.Dispose();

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

    private void Add(string name, string sort, string color)
    {
        var id = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
        Run("UPDATE [Справочник объектов] SET [Сорт] = ?, [Цвет] = ? WHERE [Название] = ?", sort, color, name);
        var moment = new DateTime(2025, 3, 1, 10, 0, 0);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment, new[] { new ObjectAddData(id, moment, 1, null, null) },
            NoValues, NoValues);
    }

    /// <summary>Сорт → Цвет: «Венгерка» (Синий, Жёлтый), «Ренклод» (Зелёный) – две верхние строки, пять всего.</summary>
    private BalanceReportViewModel Report()   // свёрнутым: отчёт по умолчанию раскрыт (21.10.2026), здесь проверяется сворачивание
    {
        Run("ALTER TABLE [Справочник объектов] ADD COLUMN [Сорт] TEXT(255)");
        Run("ALTER TABLE [Справочник объектов] ADD COLUMN [Цвет] TEXT(255)");
        Add("Слива", "Венгерка", "Синий");
        Add("Слива 2", "Венгерка", "Жёлтый");
        Add("Слива 3", "Ренклод", "Зелёный");
        return new BalanceReportViewModel(_db.Repo, new Shell(), new Dialog(),
            new BalanceReportParams(new List<int>(), new DateTime(2025, 1, 1), new DateTime(2025, 12, 31),
                UseQty: true, UseMass: false, UseSum: false,
                UseOpening: false, UseTurnover: false, UseClosing: true,
                TurnoverNet: true, ShowIncome: true, ShowExpense: true,
                new[] { new CharacteristicKey("Объект", "Сорт"), new CharacteristicKey("Объект", "Цвет") },
                HideZeroRows: true, FilterPlanned: CurrentObjectsViewModel.PlannedActual, TreeAllExpanded: false));
    }

    private static List<string> Labels(BalanceReportViewModel r) => r.Rows.Select(x => x.Label.Trim()).ToList();

    [Fact]
    public void а_Тест285_ветви_раскрываются_и_сворачиваются()
        => UiThread.Run(() =>
        {
            // ПО УМОЛЧАНИЮ ОТЧЁТ РАСКРЫТ (решение пользователя, 21.10.2026).
            Assert.True(new BalanceReportParams(new List<int>(), DateTime.Today, DateTime.Today, true, false, false, false, false, true,
                true, true, true, Array.Empty<CharacteristicKey>()).TreeAllExpanded);

            var report = Report();
            Assert.Equal(new[] { "Венгерка", "Ренклод" }, Labels(report));   // свёрнуто до верхнего уровня
            Assert.False(report.AllExpanded);

            // Кружок (и двойной щелчок/Enter – Down) раскрывает ветвь; выбранной остаётся она.
            var vengerka = report.Rows[0];
            report.ToggleNode(vengerka);
            Assert.Equal(new[] { "Венгерка", "Жёлтый", "Синий", "Ренклод" }, Labels(report));
            Assert.Same(vengerka, report.Selected);
            report.Selected = report.Rows[1];
            report.ToggleNode(report.Rows[1]);                                   // у листа ветвей нет – ничего
            Assert.Equal(4, report.Rows.Count);
            report.Selected = vengerka;
            report.DownCommand.Execute(null);
            Assert.Equal(new[] { "Венгерка", "Ренклод" }, Labels(report));

            // Развернуть/свернуть все ветви; выбранная строка из свёрнутой ветви – её верхний предок.
            report.AllExpanded = true;
            Assert.Equal(5, report.Rows.Count);
            Assert.True(report.AllExpanded);
            report.Selected = report.Rows.Last();                                // «Зелёный»
            report.AllExpanded = false;
            Assert.Equal(2, report.Rows.Count);
            Assert.Equal("Ренклод", report.Selected!.Label.Trim());

            // Поиск находит и в свёрнутых ветвях (с предком); очищен – снова свёрнуто.
            report.SearchText = "Зелён";
            Assert.Equal(new[] { "Ренклод", "Зелёный" }, Labels(report));
            report.SearchText = string.Empty;
            Assert.Equal(2, report.Rows.Count);

            // Раскрытое помнится при пересборке (Ctrl+0: нулевые строки показаны – под «Ренклодом» и прочие цвета).
            report.ToggleNode(report.Rows[1]);
            report.ToggleHideZeroRowsCommand.Execute(null);
            var labels = Labels(report);
            Assert.Equal("Ренклод", labels[1]);
            Assert.Contains("Зелёный", labels.Skip(2));
        });

    /// <summary>
    /// ТЕСТ 401 (замечание пользователя, 20.10.2026): в дереве строка пути показывает иерархию выбранной строки – «Всё» / предки / она сама;
    /// щелчок по звену выделяет этого предка. Прежде путь строился только провалом, и в дереве стояло одно «Всё».
    /// </summary>
    [Fact]
    public void в_Тест401_путь_по_выбранной_строке()
        => UiThread.Run(() =>
    {
        var report = Report();
        report.AllExpanded = true;
        var blue = report.Rows.First(r => r.Label.Trim() == "Синий");
        report.Selected = blue;
        Assert.Equal(new[] { "Всё", "Сорт = Венгерка", "Цвет = Синий" }, report.Path.Select(p => p.Label).ToArray());
        Assert.True(report.Path.Last().IsLast);

        report.GoToLevel(1);   // звено «Сорт = Венгерка»
        Assert.Equal("Венгерка", report.Selected!.Label.Trim());
        Assert.Equal(new[] { "Всё", "Сорт = Венгерка" }, report.Path.Select(p => p.Label).ToArray());
    });

    [Fact]
    public void б_Тест285_кружок_в_окне_и_кнопка()
        => UiThread.Run(() =>
        {
            var report = Report();
            var view = new AL.Views.BalanceReportView { DataContext = report };
            var win = new System.Windows.Window { Content = view, Width = 1200, Height = 800, ShowInTaskbar = false,
                WindowStyle = System.Windows.WindowStyle.None };
            win.Show();
            try
            {
                for (var i = 0; i < 4; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
                var grid = (System.Windows.Controls.DataGrid)view.FindName("Grid");
                Assert.IsType<System.Windows.Controls.DataGridTemplateColumn>(grid.Columns[0]);
                var toggles = UiThread.Find<System.Windows.Controls.Primitives.ToggleButton>(grid)
                    .Where(t => t.IsVisible).ToList();
                Assert.Equal(2, toggles.Count);                                 // у обеих верхних строк есть ветви
                Assert.All(toggles, t => Assert.False(t.IsChecked));
                toggles[0].RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                UiThread.DoEvents();
                Assert.Equal(4, report.Rows.Count);

                // «Развернуть/свернуть все ветви» – у нижней панели; ▼ ▲ и ◄ ► в дереве спрятаны.
                var all = UiThread.Find<System.Windows.Controls.Primitives.ToggleButton>(view)
                    .Single(t => Equals(t.ToolTip, Lang.T("Развернуть/свернуть все ветви")));
                Assert.True(all.IsVisible);
                all.IsChecked = true;
                UiThread.DoEvents();
                Assert.Equal(5, report.Rows.Count);

                // ТЕКСТ ОТ КРУЖКА – НА ОДНОМ РАССТОЯНИИ НА ВСЕХ СТУПЕНЯХ (замечание пользователя, 15.10.2026; образец – дерево
                // «Свойств»): отступ подписи набран неразрывными пробелами, и прежде у вложенных строк текст уезжал вправо.
                for (var i = 0; i < 4; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
                var gaps = new List<double>();
                foreach (var cell in UiThread.Find<System.Windows.Controls.DataGridCell>(grid).Where(c => c.Column == grid.Columns[0]))
                {
                    var slot = UiThread.Find<System.Windows.Controls.Grid>(cell).First(g => g.Width == 16);
                    var text = UiThread.Find<System.Windows.Controls.TextBlock>(cell).First(t => t.Text.Length > 0);
                    Assert.Equal(text.Text, text.Text.TrimStart());
                    gaps.Add(Math.Round(text.TranslatePoint(new System.Windows.Point(), slot).X, 1));
                }

                Assert.Equal(5, gaps.Count);
                Assert.Single(gaps.Distinct());                                  // 16 (ячейка кружка) + 5
                Assert.Equal(21, gaps[0]);
                Assert.False(UiThread.Find<System.Windows.Controls.Button>(view)
                    .Any(b => b.IsVisible && b.Command == report.DownCommand));
            }
            finally
            {
                win.Close();
            }
        });

    private static string Src()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !System.IO.File.Exists(System.IO.Path.Combine(dir, "src", "AL", "AL.csproj")))
        {
            dir = System.IO.Path.GetDirectoryName(dir);
        }

        Assert.NotNull(dir);
        return System.IO.Path.Combine(dir!, "src", "AL");
    }

    [Fact]
    public void в_Тест285_галочки_нет_отчёт_всегда_дерево()
    {
        var xaml = System.IO.File.ReadAllText(System.IO.Path.Combine(Src(), "Views", "BalanceReportSetupView.xaml"));
        Assert.DoesNotContain("Развернуть отчётную иерархию (строки)", xaml);   // галочка и режим провала сняты (20.10.2026)

        // Ярлык «Остатки и обороты»: заголовка «Какие обороты?» нет, «Свернутые/Развернутые» – под нарастающим итогом, до «на конец».
        Assert.DoesNotContain("Какие обороты?", xaml);
        var cumulative = xaml.IndexOf("Считать обороты нарастающим итогом", StringComparison.Ordinal);
        var kinds = xaml.IndexOf("x:Name=\"TurnoverKinds\"", StringComparison.Ordinal);
        var closing = xaml.IndexOf("Остатки (итоги) на конец периода", StringComparison.Ordinal);
        Assert.True(cumulative < kinds && kinds < closing);
        var setup = System.IO.File.ReadAllText(System.IO.Path.Combine(Src(), "ViewModels", "BalanceReportSetupViewModel.cs"));
        Assert.DoesNotContain("ExpandRows", setup);
    }

    /// <summary>
    /// ТЕСТ 402 (решение пользователя, 20.10.2026): отчёт «Остатки и обороты» и «Детализация» операций открываются, не блокируя меню (как
    /// смотровые окна): уход по меню их закрывает. Проверка по исходникам – окна показывает разметка (CurrentOperationsView), главное окно в
    /// тестах не строится.
    /// </summary>
    [Fact]
    public void г_Тест402_отчёт_и_детализация_не_блокируют_меню()
    {
        string Read(params string[] parts) => System.IO.File.ReadAllText(System.IO.Path.Combine(new[] { Src() }.Concat(parts).ToArray()));
        Assert.Contains("_shell.ShowModal(vm, blocksMenu: false);", Read("ViewModels", "SavedReportsViewModel.cs"));
        Assert.Contains("_shell.ShowModal(_lastReport, blocksMenu: false);", Read("ViewModels", "BalanceReportSetupViewModel.cs"));
        var operations = Read("Views", "CurrentOperationsView.xaml.cs");
        Assert.DoesNotContain("ShowModal(new CorrectionDetailView { DataContext = detail });", operations);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(operations,
            @"ShowModal\(new CorrectionDetailView \{ DataContext = detail \}, blocksMenu: false\)").Count);
    }
}
