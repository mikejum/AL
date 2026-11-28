using System.Data;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 248 – «ТРАССИРОВКА» ПО ЛЮБОМУ СВОЙСТВУ ДЕРЕВА (решения пользователя, 13.10.2026): значение свойства у узла считает
/// общий кусок с «Остатками и оборотами» (CharacteristicFiller); слова – те же, что в словарях отчёта.
/// «Стол» собран из «Доски» (получена от АА) и «Гвоздя» (добавлен). У названий – свойство «Сорт» (Сосна, Сталь), у сорта –
/// зависимый справочник с полем «Порода» (Сосна – Хвойная, Сталь – Металл).
/// а) уровень «Порода» (зависимый справочник): строки «Хвойная» 2, «Металл» 10;
/// б) условие «Сорт = Сосна»: только доска;
/// в) уровень «Пл» – «Фактический», как в отчёте (прежде «Трассировка» писала «фактический»);
/// г) ключи свойств по разделам дерева – как в «Остатках и оборотах».
/// </summary>
[Collection("Настройки программы")]
public sealed class TracePropertiesTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;
    private readonly Dictionary<string, int> _viewModesBefore = UserSettings.Current.ViewModeByReport;
    private static readonly DateTime T0 = new(2026, 5, 1, 10, 0, 0);
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public TracePropertiesTests(ITestOutputHelper output)
    {
        _out = output;
        UserSettings.Current.ViewModeByReport = new(_viewModesBefore);
        AppClock.UseSystemTime = false;
        AppClock.Custom = T0.AddDays(10);
    }

    public void Dispose()
    {
        AppClock.UseSystemTime = true;
        UserSettings.Current.ViewModeByReport = _viewModesBefore;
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
        _db.Repo.AddTextColumn(new ReferenceTableOptions { TableName = "Справочник объектов", IdColumn = "ID", UniqueColumn = "Сорт" }, "Сорт");
        _db.Repo.UpdateRow("Справочник объектов", CatalogRef("Доска"), new Dictionary<string, object?> { ["Сорт"] = "Сосна" });
        _db.Repo.UpdateRow("Справочник объектов", CatalogRef("Гвоздь"), new Dictionary<string, object?> { ["Сорт"] = "Сталь" });
        var sort = _db.Repo.CreateExtraReference("Справочник объектов", "Сорт");
        _db.Repo.AddTextColumn(new ReferenceTableOptions { TableName = sort.TableName, IdColumn = "ID", UniqueColumn = "Порода" }, "Порода");
        _db.Repo.InsertReturningId(sort.TableName, new Dictionary<string, object?> { ["Сорт"] = "Сосна", ["Порода"] = "Хвойная" });
        _db.Repo.InsertReturningId(sort.TableName, new Dictionary<string, object?> { ["Сорт"] = "Сталь", ["Порода"] = "Металл" });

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

    /// <summary>
    /// Д) ИТОГ (решения пользователя, 13.10.2026): пустое значение уровня – «(н/з)»; столбца «Находок» нет; таблица – оформлением
    /// «Остатков и оборотов», ширины запоминаются (ключ «Трассировка: итог»); «Детализация» – отдельным окном по кнопке.
    /// </summary>
    [Fact]
    public void Итог_нз_без_Находок_детализация_окном()
    {
        var table = Seed();
        UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, table, "Стол");
            vm.HideZeros = vm.HideEmptyBranches = false;   // проверка не о скрытии (умолчание «да» с 19.10.2026)
            vm.Levels.Add(new TraceField("Имя", false) { Section = "Отправители (приход)" });
            // Стол в итог не берётся: забор – условиями (с 17.10.2026 «Пройти» забирает по условиям и корень).
            vm.Conditions.Add(new AL.ViewModels.TraceCondition(new TraceField("Название", false) { Section = "Объекты" }, new[] { "Доска", "Гвоздь" }));
            var view = new AL.Views.TraceSetupView { DataContext = vm };
            var window = new System.Windows.Window { Content = view, Width = 1400, Height = 800, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -3000, Top = -3000 };
            window.Show();
            try
            {
                vm.ShowCommand.Execute(null);
                UiThread.DoEvents();
                var rows = Rows(vm.ResultView);
                _out.WriteLine("д) " + string.Join("; ", rows));
                Assert.Contains("АА|2", rows);
                Assert.Contains("[Пусто]|10", rows);
                Assert.False(vm.ResultView!.Table!.Columns.Contains("Находок"));

                // Таблица на экране: служебного «__row» нет, числа – вправо, столбцы с ключами ширин.
                var grid = (System.Windows.Controls.DataGrid)view.FindName("GroupsGrid");
                Assert.DoesNotContain(grid.Columns, c => c.SortMemberPath.StartsWith("__", StringComparison.Ordinal));
                Assert.Contains(grid.Columns, c => c.SortMemberPath == "К");

                // Детализация – по кнопке, отдельным окном.
                vm.ResultSelected = vm.ResultView.Cast<DataRowView>().First(r => r[0].ToString() == "АА");
                vm.ShowDetailCommand.Execute(null);
                var detail = Assert.IsType<TraceDetailViewModel>(shell.Contents.Last());
                Assert.Contains("АА", detail.HeaderText);
                // ТЕСТ 435 (решение пользователя, 22.10.2026): «Итого» в отчёте – и в «Детализации», последней строкой, без ключа объекта.
                Assert.True(vm.ShowTotal);
                Assert.Equal(2, detail.Rows.Count);
                var totalRow = detail.Rows[1];
                Assert.Equal("Итого", totalRow["Поступил"]);
                Assert.Equal(1, totalRow["__total"]);
                Assert.Equal(detail.Rows[0]["К"], totalRow["К"]);
                Assert.Equal(DBNull.Value, totalRow[TraceSetupViewModel.DetailIdColumn]);
                var detailView = new AL.Views.TraceDetailView { DataContext = detail };
                window.Content = detailView;
                UiThread.DoEvents();
                var detailGrid = (System.Windows.Controls.DataGrid)detailView.FindName("DetailGrid");

                // ТЕСТ 257 (решения пользователя, 14.10.2026) – детализация: «№ объекта» и «Доля корня» не выводятся; путь от корня – строкой
                // состояния (столбец служебный); дата поступления, значки «Фт», «Сч», «Вщ», «Пл», «Рз», «Труд»; операция – «N. Глагол».
                var shownColumns = detailGrid.Columns.Select(c => c.SortMemberPath).ToList();
                _out.WriteLine("257 детализация: " + string.Join(", ", shownColumns));
                Assert.DoesNotContain("№ объекта", shownColumns);
                Assert.DoesNotContain("Доля корня", shownColumns);
                Assert.DoesNotContain(TraceSetupViewModel.DetailPathColumn, shownColumns);
                foreach (var icon in new[] { "ТипОбъекта", "Составной", "Сложный", "ПлановыйСтатус", "Резерв" })
                {
                    Assert.IsType<System.Windows.Controls.DataGridTemplateColumn>(detailGrid.Columns.Single(c => c.SortMemberPath == icon));
                }

                Assert.Contains("Поступил", shownColumns);
                Assert.DoesNotContain("Труд", shownColumns);   // поля труда – только выбранные в окне «Данные» (17.10.2026)
                Assert.DoesNotContain("Получен операцией", shownColumns);   // снят (решение пользователя, 18.10.2026)
                Assert.Equal("Стол", detail.PathItems.First().Name);
                Assert.True(detail.PathItems.Last().IsLast);

                // Шапка числа – как в «Остатках и оборотах»: «Остатки» над полем, единица под ним.
                static IEnumerable<System.Windows.Controls.TextBlock> Texts(object? header)
                    => header is System.Windows.Controls.Panel p
                        ? p.Children.OfType<System.Windows.FrameworkElement>().SelectMany(e => e switch
                        {
                            System.Windows.Controls.TextBlock t => new[] { t },
                            System.Windows.Controls.Border { Child: System.Windows.Controls.TextBlock t } => new[] { t },
                            System.Windows.Controls.Panel inner => Texts(inner),
                            _ => Array.Empty<System.Windows.Controls.TextBlock>(),
                        })
                        : Array.Empty<System.Windows.Controls.TextBlock>();
                var qtyHeader = Texts(detailGrid.Columns.Single(c => c.SortMemberPath == "К").Header).Select(t => t.Text).ToList();
                _out.WriteLine("257 шапка К: " + string.Join(" | ", qtyHeader));
                Assert.Equal("Остатки", qtyHeader[0]);
                Assert.Contains("К", qtyHeader);
                Assert.Equal(3, qtyHeader.Count);   // «Остатки», поле, единица

                // ЧЕРТЫ ШАПКИ – ОТ КРАЯ ДО КРАЯ СТОЛБЦА, как в «Остатках и оборотах» (замечание пользователя, 14.10.2026): содержимое шапки
                // во всю ширину столбца.
                foreach (var c in detailGrid.Columns.Where(c => c.Header is System.Windows.Controls.Grid))
                {
                    var h = (System.Windows.Controls.Grid)c.Header;
                    _out.WriteLine($"шапка {c.SortMemberPath}: {h.ActualWidth:0.#} из {c.ActualWidth:0.#}");
                    Assert.True(Math.Abs(h.ActualWidth - c.ActualWidth) < 2, $"{c.SortMemberPath}: {h.ActualWidth} из {c.ActualWidth}");
                }

                // Итог: первый столбец – имя поля без раздела, шапка числа та же, «Итого» – с признаком жирного.
                window.Content = view;
                UiThread.DoEvents();
                Assert.Equal("Имя", grid.Columns[0].SortMemberPath);
                Assert.Equal("Остатки", Texts(grid.Columns.Single(c => c.SortMemberPath == "К").Header).First().Text);
                Assert.Equal(1, (int)vm.ResultView!.Cast<DataRowView>().Single(r => r[0].ToString() == "Итого")["__total"]);
                // Путь в дереве – по выбранной строке (20.10.2026, тест 401): «Всё» и звено выбранной строки, если она не «Итого».
                Assert.Equal("Всё", vm.Path.First().Label);
                Assert.Equal(vm.ResultSelected is { } sel && (int)sel["__row"] >= 0 ? 2 : 1, vm.Path.Count);

            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>
    /// Е) ПОЛЬЗОВАТЕЛЬСКИЕ ИЗМЕРИТЕЛИ (решение пользователя, 14.10.2026; прежде общая галочка без действия): каждое числовое поле объектов –
    /// своя галочка, как в «Остатках и оборотах»; число находки – записанное у объекта в доле узла. «Калории» у названия: доска 5, гвоздь 3 –
    /// у стола доска 2 шт. (10), гвозди 10 шт. (30). Глубина обхода – параметр системы (MaxDepth в окне нет).
    /// </summary>
    [Fact]
    public void Пользовательские_измерители_по_полям()
    {
        var link = _db.Repo.CreateExtraReference("Справочник объектов", "Название");
        _db.Repo.AddNumericColumn(link.TableName, "Калории");
        using (var conn = new System.Data.OleDb.OleDbConnection(_db.ConnectionString))
        {
            conn.Open();
            foreach (var (name, value) in new[] { ("Доска", 5d), ("Гвоздь", 3d) })
            {
                using var cmd = new OleDbCommand($"INSERT INTO [{link.TableName}] ([Название], [Калории]) VALUES (?, ?)", conn);
                cmd.Parameters.AddWithValue("?", name);
                cmd.Parameters.AddWithValue("?", value);
                cmd.ExecuteNonQuery();
            }
        }

        var table = Seed();
        UiThread.Run(() =>
        {
            var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(),
                table, "Стол");
            vm.ApplySample("Составные части");
            vm.Levels.Clear();
            vm.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });
            var calories = Assert.Single(vm.UserMeasureChoices, c => c.Name == "Калории");
            calories.IsChecked = true;
            vm.ShowCommand.Execute(null);
            var rows = vm.ResultView!.Cast<DataRowView>().Select(r => $"{r[0]}|{r["Калории"]}").ToList();
            _out.WriteLine("е) " + string.Join("; ", rows));
            Assert.Contains("Доска|10", rows);
            Assert.Contains("Гвоздь|30", rows);

            // Сохраняется отмеченным.
            var again = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(),
                table, "Стол", vm.BuildSaved("к"));
            Assert.True(Assert.Single(again.UserMeasureChoices, c => c.Name == "Калории").IsChecked);
        });
    }

    /// <summary>
    /// ТЕСТ 346 (замечание пользователя, 17.10.2026): ширины столбцов итоговой таблицы запоминаются – после повторного построения и в новом
    /// окне (стандарт: все таблицы, кроме окон действий).
    /// </summary>
    [Fact]
    public void Тест346_ширины_итога_запоминаются()
    {
        var table = Seed();
        UiThread.Run(() =>
        {
            System.Windows.Controls.DataGrid Build(out System.Windows.Window window)
            {
                var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(), table, "Стол");
                vm.StopAfterTake = false;   // проверка не об останове (умолчание «да» с 18.10.2026)
                vm.Levels.Add(new TraceField("Имя", false) { Section = "Отправители (приход)" });
                var view = new AL.Views.TraceSetupView { DataContext = vm };
                window = new System.Windows.Window { Content = view, Width = 1400, Height = 800, ShowActivated = false,
                    WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -3000, Top = -3000 };
                window.Show();
                vm.ShowCommand.Execute(null);
                for (var i = 0; i < 4; i++) { UiThread.DoEvents(); window.UpdateLayout(); }
                return (System.Windows.Controls.DataGrid)view.FindName("GroupsGrid");
            }

            var grid = Build(out var first);
            try
            {
                foreach (var c in grid.Columns.Take(2))
                {
                    c.Width = new System.Windows.Controls.DataGridLength(237);   // как растянул пользователь
                }

                for (var i = 0; i < 4; i++) { UiThread.DoEvents(); first.UpdateLayout(); }
            }
            finally
            {
                first.Close();
            }

            var again = Build(out var second);
            try
            {
                _out.WriteLine("346: " + string.Join(", ", again.Columns.Select(c => c.SortMemberPath + "=" + c.ActualWidth)));
                Assert.All(again.Columns.Take(2), c => Assert.Equal(237d, c.ActualWidth, 0));

                // Форма итога: столбцы – строки отчёта; ширина растянутого запоминается по подписи строки.
                var vm = (TraceSetupViewModel)again.DataContext;
                var view = (AL.Views.TraceSetupView)second.Content;
                vm.ResultMode = 1;
                for (var i = 0; i < 4; i++) { UiThread.DoEvents(); second.UpdateLayout(); }
                var form = (System.Windows.Controls.DataGrid)view.FindName("FormGrid");
                var row = form.Columns.First(c => c.SortMemberPath == "строка: АА");
                row.Width = new System.Windows.Controls.DataGridLength(211);
                vm.ResultMode = 0;
                UiThread.DoEvents();
                vm.ResultMode = 1;
                for (var i = 0; i < 4; i++) { UiThread.DoEvents(); second.UpdateLayout(); }
                Assert.Equal(211d, form.Columns.First(c => c.SortMemberPath == "строка: АА").ActualWidth, 0);

                // Четвёртое окно: доли панелей пишутся по отпусканию разделителя и ставятся при загрузке.
                vm.ResultMode = 0;
                vm.BackCommand.Execute(null);
                vm.Page = TraceSetupViewModel.FindPage;
                for (var i = 0; i < 4; i++) { UiThread.DoEvents(); second.UpdateLayout(); }
                var stop = (System.Windows.Controls.RowDefinition)view.FindName("FindRow0");
                stop.Height = new System.Windows.GridLength(3, System.Windows.GridUnitType.Star);
                second.UpdateLayout();
                typeof(AL.Views.TraceSetupView).GetMethod("OnFindSplitterDone", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .Invoke(view, new object?[] { null, null });
                var saved = UserSettings.Current.GetColumnWidth(AL.Views.TraceSetupView.FindPanelsKey, "stop");
                Assert.True(saved > 0);
            }
            finally
            {
                second.Close();
            }

            Build(out var third);
            try
            {
                var view = (AL.Views.TraceSetupView)third.Content;
                var stop = (System.Windows.Controls.RowDefinition)view.FindName("FindRow0");
                Assert.True(stop.Height.IsStar);
                Assert.Equal(UserSettings.Current.GetColumnWidth(AL.Views.TraceSetupView.FindPanelsKey, "stop")!.Value, stop.Height.Value, 3);
            }
            finally
            {
                third.Close();
            }
        });
    }

    /// <summary>
    /// ТЕСТ 347 (замечание пользователя, 17.10.2026): отчёт, запущенный из «1. Объекты», строится ДО окна (RunSaved), а окно, вставая в стопку
    /// встроенных, выгружается и загружается – ширины столбцов итога всё равно запоминаются.
    /// </summary>
    [Fact]
    public void Тест347_ширины_итога_отчёта_из_Объектов()
    {
        var table = Seed();
        UiThread.Run(() =>
        {
            System.Windows.Controls.DataGrid Open(out System.Windows.Window window)
            {
                var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(), table, "Стол");
                vm.Levels.Add(new TraceField("Имя", false) { Section = "Отправители (приход)" });
                vm.ShowCommand.Execute(null);   // как RunSaved: итог готов раньше окна
                var view = new AL.Views.TraceSetupView { DataContext = vm };
                window = new System.Windows.Window { Content = view, Width = 1400, Height = 800, ShowActivated = false,
                    WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -3000, Top = -3000 };
                window.Show();
                UiThread.DoEvents();
                // Перестановка в стопке встроенных окон: выгрузка и загрузка.
                window.Content = null;
                UiThread.DoEvents();
                window.Content = view;
                for (var i = 0; i < 4; i++) { UiThread.DoEvents(); window.UpdateLayout(); }
                return (System.Windows.Controls.DataGrid)view.FindName("GroupsGrid");
            }

            var grid = Open(out var first);
            try
            {
                grid.Columns[0].Width = new System.Windows.Controls.DataGridLength(263);
                UiThread.DoEvents();
            }
            finally
            {
                first.Close();
            }

            var again = Open(out var second);
            try
            {
                Assert.Equal(263d, again.Columns[0].ActualWidth, 0);
            }
            finally
            {
                second.Close();
            }
        });
    }

    private static List<string> Rows(DataView? view)
        => view is null ? new List<string>() : view.Cast<DataRowView>().Select(r => $"{r[0]}|{r["К"]}").ToList();

    [Fact]
    public void Свойства_дерева_в_условиях_и_уровнях()
    {
        var table = Seed();
        UiThread.Run(() =>
        {
            var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(),
                table, "Стол");

            // г) ключи – как в «Остатках и оборотах».
            Assert.Equal(new CharacteristicKey("Объект", "Сорт"), vm.KeyOf(new TraceField("Сорт", false) { Section = "Объекты" }));
            Assert.Equal(new CharacteristicKey("Объект: Сорт", "Порода"), vm.KeyOf(new TraceField("Порода", false) { Section = "Объекты" }));
            Assert.Equal(new CharacteristicKey("Объект", "Пл"), vm.KeyOf(new TraceField("Пл", false) { Section = "Служебные" }));
            Assert.Equal(new CharacteristicKey(CharacteristicKey.SenderCategory, "Имя"),
                vm.KeyOf(new TraceField("Имя", false) { Section = "Отправители (приход)" }));
            Assert.Null(vm.KeyOf(new TraceField("Тип связи", false)));

            // а) уровень зависимого справочника.
            vm.ApplySample("Составные части");
            vm.Levels.Clear();
            vm.Levels.Add(new TraceField("Порода", false) { Section = "Объекты" });
            vm.ShowCommand.Execute(null);
            var rows = Rows(vm.ResultView);
            _out.WriteLine("а) " + string.Join("; ", rows));
            Assert.Contains("Хвойная|2", rows);
            Assert.Contains("Металл|10", rows);

            // б) условие по свойству справочника.
            vm.BackCommand.Execute(null);
            vm.BackCommand.Execute(null);
            vm.Conditions.Add(new AL.ViewModels.TraceCondition(new TraceField("Сорт", false) { Section = "Объекты" }, new[] { "Сосна" }));
            vm.ShowCommand.Execute(null);
            rows = Rows(vm.ResultView);
            _out.WriteLine("б) " + string.Join("; ", rows));
            Assert.Contains("Хвойная|2", rows);
            Assert.DoesNotContain(rows, r => r.StartsWith("Металл", StringComparison.Ordinal));

            // в) «Пл» – словами отчёта.
            vm.BackCommand.Execute(null);
            vm.BackCommand.Execute(null);
            vm.Levels.Clear();
            vm.Levels.Add(new TraceField("Пл", false) { Section = "Служебные" });
            vm.ShowCommand.Execute(null);
            rows = Rows(vm.ResultView);
            _out.WriteLine("в) " + string.Join("; ", rows));
            Assert.Contains("Фактический|2", rows);
        });
    }

    /// <summary>
    /// ТЕСТ 368 (ошибки пользователя, 18.10.2026): склеенное поле «Детализации» – значения у узлов читаются (поле было пустым); шапки Ов и Пв в
    /// режиме «прирост в операции» – «Ов (прирост)», «Пв (прирост)». С 19.10.2026 «Отчётная иерархия» обязательна – проверка на итоге уровнями.
    /// </summary>
    [Fact]
    public void Тест368_склейка_в_списке_и_шапки_прироста()
    {
        var table = Seed();
        _db.Repo.SetNamePrice(CatalogRef("Доска"), 100m, T0);
        UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var name = new TraceField("Название", false) { Section = "Объекты" };
            var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, table, "Стол");
            vm.Conditions.Add(new AL.ViewModels.TraceCondition(name, new[] { "Доска", "Гвоздь" }));
            vm.Levels.Add(name);
            vm.DetailFields.Add(new TraceField("Цена", false) { Section = "Коэффициенты" });
            vm.UseQuantity = true;
            vm.UseMass = false;
            vm.UseSpent = true;
            vm.SpentMode = 1;
            vm.ShowCommand.Execute(null);
            var result = vm.ResultView!.Table!;
            var heads = (IReadOnlyList<TraceColumnHead>)result.ExtendedProperties[TraceColumnHead.TableKey]!;
            _out.WriteLine("368 шапки: " + string.Join(", ", heads.Select(h => h.Field)));
            Assert.Contains(heads, h => h.Field == "Ов (прирост)");
            Assert.False(result.Columns.Contains("Цена"));   // склеенное поле – только в «Детализации»

            vm.ResultSelected = vm.ResultView.Cast<DataRowView>().First(r => r[0].ToString()!.Trim() == "Доска");
            vm.ShowDetailCommand.Execute(null);
            var detail = Assert.IsType<TraceDetailViewModel>(shell.Contents.Last());
            var columns = detail.Rows.Table!.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToList();
            _out.WriteLine("368 детализация: " + string.Join(", ", columns));
            Assert.Equal(columns.IndexOf(TraceSetupViewModel.DetailNameColumn) + 1, columns.IndexOf("Цена"));
            Assert.Equal("100,00", detail.Rows[0]["Цена"]?.ToString());
        });
    }

    /// <summary>
    /// ТЕСТ 478 (ошибка пользователя, 25.10.2026): в отчёте только «Стоимость» – «Детализация» отвечала «Выберите строку отчёта (кроме «Итого»)»:
    /// стоимости в ней не было, числовых столбцов не оставалось, и «Не показывать строки и столбцы с нулевыми значениями» удаляло все строки.
    /// Теперь «Детализация» выводит «Стоимость» строки отчёта; её «Итого» равно ячейке отчёта.
    /// </summary>
    [Fact]
    public void Тест478_детализация_отчёта_только_со_стоимостью()
    {
        var table = Seed();
        _db.Repo.SetNamePrice(CatalogRef("Доска"), 100m, T0);
        UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var name = new TraceField("Название", false) { Section = "Объекты" };
            var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, table, "Стол");
            vm.Conditions.Add(new AL.ViewModels.TraceCondition(name, new[] { "Доска" }));
            vm.Levels.Add(name);
            vm.DetailFields.Add(name);
            vm.UseQuantity = vm.UseMass = vm.UseSum = vm.UseVolume = vm.UseLength = vm.UseArea = false;
            vm.UseLabor = vm.UseSpent = vm.UseConsumed = false;
            vm.UseCost = true;
            vm.HideZeros = true;
            vm.ShowCommand.Execute(null);

            var row = vm.ResultView!.Cast<DataRowView>().First(r => r[0].ToString()!.Trim() == "Доска");
            var cell = row[TraceColumns.SumColumn]?.ToString();
            _out.WriteLine("478 отчёт: Доска – " + cell);
            Assert.False(string.IsNullOrEmpty(cell));

            vm.ResultSelected = row;
            Assert.True(vm.CanShowDetail);
            vm.ShowDetailCommand.Execute(null);
            var detail = Assert.IsType<TraceDetailViewModel>(shell.Contents.Last());
            Assert.True(detail.Rows.Table!.Columns.Contains(TraceColumns.SumColumn));
            var objects = detail.Rows.Cast<DataRowView>().Where(r => r["__total"] is not int).ToList();
            Assert.NotEmpty(objects);
            var total = detail.Rows.Cast<DataRowView>().Single(r => r["__total"] is int);
            Assert.Equal(cell, total[TraceColumns.SumColumn]?.ToString());
        });
    }

    /// <summary>
    /// ТЕСТ 281 (решение пользователя, 15.10.2026): «Склеенные поля в Детализации» – поле, перенесённое в нижнее окно правой панели,
    /// выводится столбцом «Детализации» сразу после «Объекта»; отчёт хранит поле и восстанавливает его.
    /// </summary>
    [Fact]
    public void Тест281_склеенные_поля_в_Детализации()
    {
        var table = Seed();
        UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, table, "Стол");
            vm.StopAfterTake = false;   // проверка не об останове (умолчание «да» с 18.10.2026)
            vm.Levels.Add(new TraceField("Имя", false) { Section = "Отправители (приход)" });
            vm.Rules.First(r => r.IsRoot).Choice = TraceOpRule.Pass;   // стол – корень, в итог не берётся (строка «Корень», 17.10.2026)
            vm.DetailFields.Add(new TraceField("Сорт", false) { Section = "Объекты" });
            vm.ShowCommand.Execute(null);
            vm.ResultSelected = vm.ResultView!.Cast<DataRowView>().First(r => r[0].ToString() == "АА");
            vm.ShowDetailCommand.Execute(null);
            var detail = Assert.IsType<TraceDetailViewModel>(shell.Contents.Last());
            var columns = detail.Rows.Table!.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToList();
            _out.WriteLine("281: " + string.Join(", ", columns));
            Assert.Equal(columns.IndexOf(TraceSetupViewModel.DetailNameColumn) + 1, columns.IndexOf("Сорт"));
            Assert.Equal("Сосна", detail.Rows[0]["Сорт"]);
            // ТЕСТ 385 (решение пользователя, 19.10.2026): окно «Детализация» (прежде «Склеенные поля в Детализации») – поля вместо столбца «Объект»;
            // полей нет – кнопка «Детализация» итога притушена.
            Assert.DoesNotContain("Объект", columns);
            vm.DetailFields.Clear();
            vm.ResultSelected = null;
            vm.ResultSelected = vm.ResultView!.Cast<DataRowView>().First(r => r[0].ToString() == "АА");
            Assert.False(vm.ShowDetailCommand.CanExecute(null));
            vm.DetailFields.Add(new TraceField("Сорт", false) { Section = "Объекты" });

            var saved = vm.BuildSaved("Склейка");
            Assert.Equal("Сорт", Assert.Single(saved.DetailFields).Field);
            var back = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, 0, string.Empty, saved);
            Assert.Equal("Сорт", Assert.Single(back.DetailFields).Name);
        });
    }

    /// <summary>
    /// ТЕСТ 356 (решения пользователя, 18.10.2026): а) условие «не» (стрелка «не») – значение узла не среди выбранных; б) «Останавливать
    /// обход после забора данных» – забранный узел и останов (окно «Условия останова» недоступно); оба признака сохраняются в отчёте.
    /// </summary>
    [Fact]
    public void Тест356_условие_не_и_останов_после_забора()
    {
        var table = Seed();
        UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var name = new TraceField("Название", false) { Section = "Объекты" };
            var planned = new TraceField("Пл", false) { Section = "Служебные" };

            // а) Фактический и НЕ «Доска»: стол и гвоздь.
            var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, table, "Стол");
            vm.StopAfterTake = false;   // проверка не об останове (умолчание «да» с 18.10.2026)
            vm.Levels.Add(name);
            vm.Conditions.Add(new AL.ViewModels.TraceCondition(planned, new[] { "Фактический" }));
            vm.Conditions.Add(new AL.ViewModels.TraceCondition(name, new[] { "Доска" }) { Negated = true });
            Assert.Equal(" ≠ ", vm.Conditions[1].EqualsText);
            vm.ShowCommand.Execute(null);
            var rows = vm.ResultView!.Cast<DataRowView>().Select(r => r[0].ToString()).ToList();
            _out.WriteLine("356а: " + string.Join("; ", rows));
            Assert.Contains("Гвоздь", rows);
            Assert.Contains("Стол", rows);
            Assert.DoesNotContain("Доска", rows);

            // б) Фактический – все трое; с остановом после забора – только стол (корень забран, дальше не идём).
            var all = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, table, "Стол");
            all.StopAfterTake = false;   // проверка не об останове (умолчание «да» с 18.10.2026)
            all.Levels.Add(name);
            all.Conditions.Add(new AL.ViewModels.TraceCondition(planned, new[] { "Фактический" }));
            all.ShowCommand.Execute(null);
            Assert.Contains("Доска", all.ResultView!.Cast<DataRowView>().Select(r => r[0].ToString()));
            all.BackCommand.Execute(null);
            Assert.True(all.StopConditionsEnabled);
            all.StopAfterTake = true;
            Assert.False(all.StopConditionsEnabled);
            all.ShowCommand.Execute(null);
            var stopped = all.ResultView!.Cast<DataRowView>().Select(r => r[0].ToString()).Where(n => n is "Стол" or "Доска" or "Гвоздь").ToList();
            _out.WriteLine("356б: " + string.Join("; ", stopped));
            Assert.Equal(new[] { "Стол" }, stopped);

            // в) сохранение и чтение.
            vm.StopAfterTake = true;
            var saved = vm.BuildSaved("Не и останов");
            Assert.True(saved.StopAfterTake);
            Assert.Contains(saved.Rows[0].Conditions, c => c.Negated && c.Field == "Название");
            var back = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, 0, string.Empty, saved);
            Assert.True(back.StopAfterTake);
            Assert.Contains(back.Conditions, c => c.Negated);
        });
    }

    /// <summary>
    /// ТЕСТ 358 (решения пользователя, 18.10.2026): а) формула условий – «(1 или 2) и не 3», номера условий, разбор и ошибки; б) значение «[пусто]»
    /// в условии – поле не заполнено; формула сохраняется в отчёте.
    /// </summary>
    [Fact]
    public void Тест358_формула_условий_и_пусто()
    {
        Assert.NotNull(AL.Data.TraceFormula.Parse("(1 или 2) и не 3", 3, out var ok));
        Assert.Null(ok);
        Assert.True(AL.Data.TraceFormula.Parse("(1 или 2) и не 3", 3, out _)!.Eval(n => n == 2));
        Assert.False(AL.Data.TraceFormula.Parse("(1 или 2) и не 3", 3, out _)!.Eval(n => n is 2 or 3));
        Assert.True(AL.Data.TraceFormula.Parse("1 or 2 and not 2", 2, out _)!.Eval(n => n == 1));   // «и» сильнее «или»
        AL.Data.TraceFormula.Parse("(1 или 2", 2, out var e1);
        Assert.Contains("скобка", e1);
        AL.Data.TraceFormula.Parse("1 и 4", 4, out var e2);
        Assert.Contains("Условие 2", e2);
        AL.Data.TraceFormula.Parse("1 2", 2, out var e3);
        Assert.NotNull(e3);
        Assert.Equal("(1 и 2) или 3", AL.Data.TraceFormula.FromGroups(new[] { 0, 0, 1 }));

        var table = Seed();
        UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var name = new TraceField("Название", false) { Section = "Объекты" };
            var sort = new TraceField("Сорт", false) { Section = "Объекты" };
            var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, table, "Стол");
            vm.Levels.Add(name);
            vm.Conditions.Add(new AL.ViewModels.TraceCondition(name, new[] { "Доска" }));
            vm.Conditions.Add(new AL.ViewModels.TraceCondition(name, new[] { "Гвоздь" }));
            vm.SelectedReportRow!.FormulaOn = true;
            Assert.Equal("1 и 2", vm.SelectedReportRow.Formula);   // формула нынешних групп (одна группа «и»)
            Assert.True(vm.Conditions.All(c => c.ShowNumber));
            vm.ActivePane = 1;
            Assert.False(vm.PaneHasLogic);   // «или», «не» притушены
            vm.Conditions.Add(new AL.ViewModels.TraceCondition(name, new[] { "Гвоздь" }));
            Assert.Equal("1 и 2 и 3", vm.SelectedReportRow.Formula);   // новое условие – «и» в конец
            vm.SelectedReportRow.Formula = "(1 или 2) и не 3";
            vm.ShowCommand.Execute(null);
            var rows = vm.ResultView!.Cast<DataRowView>().Select(r => r[0].ToString()).ToList();
            _out.WriteLine("358а: " + string.Join("; ", rows));
            Assert.Contains("Доска", rows);
            Assert.DoesNotContain("Гвоздь", rows);

            var saved = vm.BuildSaved("Формула");
            Assert.Equal("(1 или 2) и не 3", saved.Rows[0].Formula);
            var back = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, 0, string.Empty, saved);
            Assert.True(back.SelectedReportRow!.FormulaOn);
            Assert.Equal("(1 или 2) и не 3", back.SelectedReportRow.Formula);

            // Ошибка формулы – сообщение, отчёт не строится.
            var dialog = new MainHost.DialogStub();
            var bad = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), dialog, shell, table, "Стол");
            bad.Conditions.Add(new AL.ViewModels.TraceCondition(name, new[] { "Доска" }));
            bad.SelectedReportRow!.FormulaOn = true;
            bad.SelectedReportRow.Formula = "1 и (";
            bad.ShowCommand.Execute(null);
            Assert.False(bad.IsResultPage);

            // б) «[пусто]»: у гвоздя сорт есть («Сталь»), стираем – находится условием «Сорт = [пусто]».
            _db.Repo.UpdateRow("Справочник объектов", CatalogRef("Гвоздь"), new Dictionary<string, object?> { ["Сорт"] = null });
            var empty = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, table, "Стол");
            empty.StopAfterTake = false;   // проверка не об останове (умолчание «да» с 18.10.2026)
            empty.Levels.Add(name);
            empty.Conditions.Add(new AL.ViewModels.TraceCondition(sort, new[] { AL.Data.CharacteristicKey.EmptyToken }));
            empty.ShowCommand.Execute(null);
            var found = empty.ResultView!.Cast<DataRowView>().Select(r => r[0].ToString()).ToList();
            _out.WriteLine("358б: " + string.Join("; ", found));
            Assert.Contains("Гвоздь", found);
            Assert.DoesNotContain("Доска", found);
        });
    }

    /// <summary>
    /// ТЕСТ 378 (решения пользователя, 18.10.2026): а) ошибка формулы – при СОХРАНЕНИИ отчёта (сообщение, отчёт не сохранён); б) «Не показывать
    /// строки и столбцы с нулевыми значениями» – пустой во всех строках столбец измерителя («О») не показывается; в) «Не показывать ветви с
    /// пустым значением» – ветвь «[Пусто]» уровня «Сорт» прячется, «Итого» прежнее.
    /// </summary>
    [Fact]
    public void Тест378_формула_при_сохранении_нули_и_пустые_ветви()
    {
        var table = Seed();
        _db.Repo.UpdateRow("Справочник объектов", CatalogRef("Гвоздь"), new Dictionary<string, object?> { ["Сорт"] = null });
        UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var name = new TraceField("Название", false) { Section = "Объекты" };
            var sort = new TraceField("Сорт", false) { Section = "Объекты" };

            var dialog = new MainHost.DialogStub();
            var bad = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), dialog, shell, table, "Стол");
            bad.Conditions.Add(new AL.ViewModels.TraceCondition(name, new[] { "Доска" }));
            // «Отчётная иерархия» обязательна (19.10.2026): пустая – сообщение, отчёт не сохранён.
            bad.ReportName = "Ф378";
            bad.SaveReportCommand.Execute(null);
            Assert.Contains(TraceSetupViewModel.LevelsRequiredMessage, dialog.Messages);
            bad.Levels.Add(name);
            bad.SelectedReportRow!.FormulaOn = true;
            bad.SelectedReportRow.Formula = "1 и (";
            bad.ReportName = "Ф378";
            bad.SaveReportCommand.Execute(null);
            Assert.Contains(dialog.Messages, m => m.StartsWith("Формула условий забора данных", StringComparison.Ordinal));
            Assert.DoesNotContain(AL.Services.TraceReportStore.Loaded(), r => r.Name == "Ф378");

            List<string> Run(bool hideZeros, bool hideEmpty, out DataTable result)
            {
                var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, table, "Стол");
                vm.StopAfterTake = false;
                vm.UseQuantity = true;
                vm.UseVolume = true;   // объёма нет ни у кого – «?» (решение пользователя, 22.10.2026; прежде столбец был пуст)
                vm.UseFactors = true;
                vm.HideZeros = hideZeros;
                vm.HideEmptyBranches = hideEmpty;
                vm.Levels.Add(sort);
                vm.ShowCommand.Execute(null);
                result = vm.ResultView!.Table!;
                return vm.ResultView.Cast<DataRowView>().Select(r => r[0].ToString()!.Trim()).ToList();
            }

            var all = Run(false, false, out var t1);
            _out.WriteLine("378: " + string.Join("; ", all));
            Assert.Contains(AL.Services.Lang.T("[Пусто]"), all);
            Assert.True(t1.Columns.Contains(Measures.Volume.Short));
            Run(true, false, out var t2);
            // «?» – не ноль: столбец остаётся и при «Не показывать строки и столбцы с нулевыми значениями» (22.10.2026).
            Assert.True(t2.Columns.Contains(Measures.Volume.Short));
            Assert.All(t2.Rows.Cast<DataRow>(), r => Assert.Equal("?", r[Measures.Volume.Short].ToString()));
            Assert.True(t2.Columns.Contains(Measures.Qty.Short));
            var noEmpty = Run(false, true, out var t3);
            Assert.DoesNotContain(AL.Services.Lang.T("[Пусто]"), noEmpty);
            string Total(DataTable t) => t.Rows.Cast<DataRow>().Single(r => r[0].ToString() == "Итого")[Measures.Qty.Short].ToString()!;
            Assert.Equal(Total(t1), Total(t3));

            // г) Пустой итог – сообщение «Ничего не найдено.» (18.10.2026).
            var emptyDialog = new MainHost.DialogStub();
            var none = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), emptyDialog, shell, table, "Стол");
            UserSettings.Current.SetViewMode(ReportViewMemory.Key(ReportViewMemory.TraceMode, none.ReportName), 0);
            UserSettings.Current.SetViewMode(ReportViewMemory.Key(ReportViewMemory.TraceMode, "Ф381"), 0);
            none.Conditions.Add(new AL.ViewModels.TraceCondition(name, new[] { "Нет такого" }));
            none.Levels.Add(name);
            none.ShowCommand.Execute(null);
            Assert.Contains(TraceSetupViewModel.NothingFoundMessage, emptyDialog.Messages);

            // ТЕСТ 381 (ошибка пользователя, 19.10.2026): после «Ничего не найдено.» окно итога не открывается – пустой таблицы нет, окно
            // выбора возвращается на «Текущие объекты» (RunSaved отдаёт true).
            Assert.NotEqual(TraceSetupViewModel.ResultPage, none.Page);
            none.ReportName = "Ф381";
            none.SaveReportCommand.Execute(null);
            var saved381 = AL.Services.TraceReportStore.Loaded().Single(r => r.Name == "Ф381");
            var shown = shell.Shown;
            var runDialog = new MainHost.DialogStub();
            Assert.True(new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), runDialog, shell, table, "Стол", saved381, new[] { table }).RunSaved());
            Assert.Contains(TraceSetupViewModel.NothingFoundMessage, runDialog.Messages);
            Assert.Equal(shown, shell.Shown);
        });
    }

    /// <summary>ТЕСТ 360 (замечание пользователя, 18.10.2026): условие убрали – его номер уходит из формулы, номера выше сдвигаются.</summary>
    [Fact]
    public void Тест360_формула_при_удалении_условия()
    {
        Assert.Equal("1", AL.Data.TraceFormula.RemoveNumber("1 или 2", 2));
        Assert.Equal("1", AL.Data.TraceFormula.RemoveNumber("2 или 1", 1));   // номер выше сдвигается
        Assert.Equal("1 и не 2", AL.Data.TraceFormula.RemoveNumber("(1 или 2) и не 3", 2));
        Assert.Equal("(1 или 2)", AL.Data.TraceFormula.RemoveNumber("(1 или 2) и не 3", 3));
        Assert.Equal("1", AL.Data.TraceFormula.RemoveNumber("1 и (2)", 2));
        Assert.Equal("1 или 2", AL.Data.TraceFormula.RemoveNumber("1 или (2 и 3)", 2));
        Assert.Equal(string.Empty, AL.Data.TraceFormula.RemoveNumber("1", 1));

        UiThread.Run(() =>
        {
            var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(), 0, string.Empty);
            var name = new TraceField("Название", false) { Section = "Объекты" };
            foreach (var v in new[] { "Доска", "Гвоздь", "Стол" })
            {
                vm.Conditions.Add(new AL.ViewModels.TraceCondition(name, new[] { v }));
            }

            vm.SelectedReportRow!.FormulaOn = true;
            vm.SelectedReportRow.Formula = "(1 или 2) и не 3";
            vm.Conditions.RemoveAt(1);
            Assert.Equal("1 и не 2", vm.SelectedReportRow.Formula);
            Assert.NotNull(vm.SelectedReportRow.ParsedFormula(stop: false, out var err));
            Assert.Null(err);
            vm.SelectedReportRow.FormulaOn = false;
            vm.Conditions.RemoveAt(0);
            Assert.Equal("1 и не 2", vm.SelectedReportRow.Formula);   // галочка снята – формула не трогается
        });
    }

    /// <summary>
    /// ТЕСТ 367 (решения и ошибка пользователя, 18.10.2026): «Останавливать обход после забора данных» по умолчанию – да; плоский список итога –
    /// числовые столбцы по окну «Данные» (прежде «Число» и «Ед.»); «Очистить текущее окно».
    /// </summary>
    [Fact]
    public void Тест367_список_по_окну_Данные_очистка_окна_останов_по_умолчанию()
        => Тест367();

    /// <summary>ТЕСТ 370 (решение пользователя, 18.10.2026): выделено «Итого» – «Детализация» притушена.</summary>
    [Fact]
    public void Тест370_Детализация_у_Итого_притушена()
    {
        var table = Seed();
        UiThread.Run(() =>
        {
            var name = new TraceField("Название", false) { Section = "Объекты" };
            var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(), table, "Стол");
            vm.HideZeros = vm.HideEmptyBranches = false;   // проверка не о скрытии (умолчание «да» с 19.10.2026)
            vm.Levels.Add(name);
            vm.Conditions.Add(new AL.ViewModels.TraceCondition(name, new[] { "Доска", "Гвоздь" }));
            vm.DetailFields.Add(name);   // без полей «Детализация» притушена (19.10.2026)
            vm.ShowCommand.Execute(null);
            var rows = vm.ResultView!.Cast<DataRowView>().ToList();
            vm.ResultSelected = rows.Single(r => r[0].ToString() == "Итого");
            Assert.False(vm.CanShowDetail);
            Assert.False(vm.ShowDetailCommand.CanExecute(null));
            vm.ResultSelected = rows.First(r => r[0].ToString()!.Trim() == "Доска");
            Assert.True(vm.ShowDetailCommand.CanExecute(null));
        });
    }

    private void Тест367()
    {
        // а) «Останавливать обход после забора данных» – по умолчанию да (и у нового сохранённого отчёта).
        Assert.True(new SavedTraceReport().StopAfterTake);
        var table = Seed();
        UiThread.Run(() =>
        {
            var name = new TraceField("Название", false) { Section = "Объекты" };
            var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(), table, "Стол");
            vm.HideZeros = vm.HideEmptyBranches = false;   // проверка не о скрытии (умолчание «да» с 19.10.2026): Ов здесь нулевой, столбец нужен
            Assert.True(vm.StopAfterTake);
            Assert.False(vm.StopConditionsEnabled);

            // б) числа – по окну «Данные» (ошибка пользователя: был «Число» в штуках, Ов не было); с 19.10.2026 «Отчётная иерархия» обязательна –
            // проверяется на итоге уровнями (плоского списка из окна больше нет).
            vm.Conditions.Add(new AL.ViewModels.TraceCondition(name, new[] { "Доска", "Гвоздь" }));
            vm.Levels.Add(name);
            vm.UseQuantity = true;
            vm.UseMass = false;
            vm.UseSpent = true;
            vm.ShowCommand.Execute(null);
            Assert.True(vm.ShowsGroups);
            var result = vm.ResultView!.Table!;
            Assert.True(result.Columns.Contains("К"));
            Assert.True(result.Columns.Contains("Ов"));
            string Cell(string row, string column) => result.Rows.Cast<DataRow>().Single(r => r[0].ToString()!.Trim() == row)[column].ToString()!;
            Assert.Equal("2", Cell("Доска", "К"));
            Assert.Equal("10", Cell("Гвоздь", "К"));

            // в) «Очистить текущее окно» – всё из текущего подокна.
            vm.ActivePane = 1;
            vm.PaneClearCommand.Execute(null);
            Assert.Empty(vm.Conditions);
            Assert.Single(vm.Levels);
            vm.ActivePane = 2;
            vm.PaneClearCommand.Execute(null);
            Assert.Empty(vm.Levels);
        });
    }

    /// <summary>
    /// ТЕСТ 361 (решения пользователя, 18.10.2026): сравнения в формуле – «"Имя" знак число»; имя – измеритель (полным именем либо сокращением,
    /// с параметром «Ст1», «Ов2») или числовое поле дерева («Цена», пользовательские); величины нет («[пусто]») – сравнение не выполнено;
    /// числа сравнений не перенумеровываются при удалении условия.
    /// </summary>
    [Fact]
    public void Тест361_сравнения_в_формуле()
    {
        var price = new[] { new AL.Data.CharacteristicKey("Объект", "Цена") };
        var f = AL.Data.TraceFormula.Parse("1 и (\"М\" >= 2,5 или «Цена» ≠ 0) и 10 < \"Ст1\"", 1, out var ok, price);
        Assert.Null(ok);
        Assert.Equal(3, f!.Operands.Count);
        Assert.Equal(AL.Data.TraceOperandKind.Measure, f.Operands[0].Kind);
        Assert.Equal(AL.Data.TraceOperandKind.Field, f.Operands[1].Kind);
        Assert.Equal((AL.Data.TraceOperandKind.Cost, 1), (f.Operands[2].Kind, f.Operands[2].Param));
        double? Value(AL.Data.TraceOperand o, double? mass, double? priceValue, double? cost)
            => o.Kind switch { AL.Data.TraceOperandKind.Measure => mass, AL.Data.TraceOperandKind.Field => priceValue, _ => cost };
        Assert.True(f.Eval(_ => true, o => Value(o, 3, null, 11)));
        Assert.False(f.Eval(_ => true, o => Value(o, 3, null, 10)));      // 10 < 10 – нет
        Assert.False(f.Eval(_ => true, o => Value(o, null, null, 11)));   // «[пусто]» – и «≠» не выполнено
        Assert.True(f.Eval(_ => true, o => Value(o, null, 5, 11)));
        Assert.Equal(AL.Data.TraceOperandKind.Spent, AL.Data.TraceFormula.Parse("\"Отработанное время2\" > 0", 0, out _)!.Operands[0].Kind);
        AL.Data.TraceFormula.Parse("\"Вес\" > 1", 0, out var e1, price);
        Assert.Contains("неизвестное имя «Вес»", e1);
        AL.Data.TraceFormula.Parse("\"М\" >", 0, out var e2);
        Assert.Contains("нужно число", e2);
        AL.Data.TraceFormula.Parse("\"М", 0, out var e3);
        Assert.Contains("кавычка", e3);
        Assert.Equal("\"К\" > 2 и 1", AL.Data.TraceFormula.RemoveNumber("1 и \"К\" > 2 и 2", 1));

        var table = Seed();
        _db.Repo.SetNamePrice(CatalogRef("Доска"), 100m, T0);
        _db.Repo.SetNamePrice(CatalogRef("Гвоздь"), 2m, T0);
        UiThread.Run(() =>
        {
            var name = new TraceField("Название", false) { Section = "Объекты" };
            List<string> Run(string formula)
            {
                var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(), table, "Стол");
                vm.Levels.Add(name);
                vm.Conditions.Add(new AL.ViewModels.TraceCondition(name, new[] { "Доска", "Гвоздь", "Стол" }));
                vm.SelectedReportRow!.FormulaOn = true;
                vm.SelectedReportRow.Formula = formula;
                vm.ShowCommand.Execute(null);
                Assert.True(vm.IsResultPage, formula);
                var rows = vm.ResultView!.Cast<DataRowView>().Select(r => r[0].ToString()!).Where(s => s is "Доска" or "Гвоздь" or "Стол").ToList();
                _out.WriteLine($"361: {formula} → {string.Join("; ", rows)}");
                return rows;
            }

            Assert.Equal(new[] { "Гвоздь" }, Run("1 и \"К\" > 5"));
            Assert.Equal(new[] { "Доска" }, Run("1 и \"Цена\" >= 100"));
            Assert.Equal(new[] { "Доска" }, Run("1 и \"Ст1\" > 150"));   // 2 × 100
            Assert.DoesNotContain("Стол", Run("1 и \"Цена\" < 1000"));    // у стола цены нет – «[пусто]»
        });
    }

    /// <summary>ТЕСТ 280 (решение пользователя, 15.10.2026): у каждой строки правил обхода – «Действие»; строки операции 15 нет (16.10.2026).</summary>
    [Fact]
    public void Тест280_столбец_Действие_правил_обхода()
    {
        Assert.All(TraceOperations.All, r => Assert.False(string.IsNullOrWhiteSpace(r.Actions), r.Caption));
        Assert.DoesNotContain(TraceOperations.All, r => r.Operation == 15);
        Assert.Equal("Собрать в целое; Разобрать/Вынуть (остаток пересобирается служебно)",
            TraceOperations.All.Single(r => r.Operation == 2).Actions);
        Assert.Equal("Любое действие, создающее объекты", TraceOperations.All.Single(r => r.Operation == 20).Actions);
    }

    /// <summary>
    /// ТЕСТ 288 (решение пользователя, 15.10.2026): служебное свойство операции «Тип (Кем выполнено)» – «Пользователем» (своё действие),
    /// «Автоматически» (служебная операция), «"Своим"» (операцию выполнил другой «свой» субъект); словарь – те же три значения.
    /// </summary>
    [Fact]
    public void Тест288_тип_кем_выполнено()
    {
        Assert.Equal(new[] { "Пользователем", "Автоматически", "Своим" }, OperationKind.Values);
        Assert.Equal(OperationKind.Values, _db.Repo.GetCharacteristicValues(OperationAction.Category, OperationKind.Field));

        var t = T0.AddHours(1);
        void Add(string name) => _db.Repo.AddObjectsWithMerge(_db.Me, null, t,
            new[] { new ObjectAddData(CatalogRef(name), t, 1, null, null) }, NoValues, NoValues);
        Add("Доска");
        var board = Live("Доска");
        Add("Гвоздь");
        Add("Гвоздь");   // авто-соединение – служебная операция
        var nail = Live("Гвоздь");
        Add("Брусок");
        var bar = Live("Брусок");
        var other = _db.AddSubject("Мария", SubjectSide.OwnTab);
        using (var conn = new System.Data.OleDb.OleDbConnection(_db.ConnectionString))
        {
            conn.Open();
            using var cmd = new System.Data.OleDb.OleDbCommand(
                $"UPDATE [Операции] SET [Инициатор] = {other} WHERE [ID] IN (SELECT f.[Операция] FROM [Фаза] AS f INNER JOIN [Группы] AS g "
                + $"ON g.[Фаза] = f.[ID] WHERE g.[Объект] = {bar} AND f.[Расход] = False)", conn);
            cmd.ExecuteNonQuery();
        }

        var key = new CharacteristicKey(OperationAction.Category, OperationKind.Field);
        string KindOf(int id) => _db.Repo.Trace(new TraceRequest(id, false,
                TraceOperations.ByKind(Enum.GetValues<LinkKind>().ToDictionary(k => k, _ => TraceWay.Stop)), 50,
                Array.Empty<AL.Data.TraceCondition>(), true, true, false, new[] { key }))
            .Root!.Props.TryGetValue(CharacteristicKey.ColumnKey(key.Category, key.Name), out var v) ? v : "?";

        Assert.Equal("Пользователем", KindOf(board));
        Assert.Equal("Автоматически", KindOf(nail));
        Assert.Equal("Своим", KindOf(bar));
    }

    /// <summary>
    /// ТЕСТ 289 (решение пользователя, 15.10.2026): режим «Форма» итога «Трассировки» – повёрнутая таблица общим механизмом, как в
    /// «Остатках и оборотах»: столбцы – строки итога, строки – числовые поля («Фаза» – «Остатки», «Измеритель» – поле с единицей);
    /// текущий столбец ведёт выбранную строку итога; в окне – два постоянных столбца и по столбцу на строку итога.
    /// </summary>
    [Fact]
    public void Тест289_форма_итога_трассировки()
    {
        var table = Seed();
        UiThread.Run(() =>
        {
            var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(), table, "Стол");
            vm.HideZeros = vm.HideEmptyBranches = false;   // проверка не о скрытии (умолчание «да» с 19.10.2026)
            vm.Levels.Add(new TraceField("Имя", false) { Section = "Отправители (приход)" });
            var view = new AL.Views.TraceSetupView { DataContext = vm };
            var window = new System.Windows.Window { Content = view, Width = 1400, Height = 800, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -3000, Top = -3000 };
            window.Show();
            try
            {
                vm.ShowCommand.Execute(null);
                UiThread.DoEvents();
                var rows = vm.ResultView!.Count;
                vm.IsFormMode = true;
                UiThread.DoEvents();
                Assert.Equal(rows, vm.Form.Columns.Count);
                var measures = vm.ResultView.Table!.Columns.Cast<DataColumn>().Skip(1).Count(c => !c.ColumnName.StartsWith("__", StringComparison.Ordinal));
                Assert.Equal(measures, vm.FormView.Count);
                Assert.Equal("Остатки", vm.FormView[0]["phase"]);
                Assert.StartsWith("Количество", vm.FormView[0]["measure"]?.ToString());

                vm.SetFormColumn(1);
                Assert.Same(vm.ResultView[1].Row, vm.ResultSelected!.Row);
                Assert.Equal(3, vm.FormRelations[1]);

                var grid = (System.Windows.Controls.DataGrid)view.FindName("FormGrid");
                Assert.Equal(2 + rows, grid.Columns.Count);
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>
    /// ТЕСТ 294 (решение пользователя, 15.10.2026): ДЕРЕВО СТРОК – И В «ТРАССИРОВКЕ», как в «Остатках и оборотах»: итог открыт свёрнутым до
    /// верхнего уровня, у строки с ветвями кружок (общий столбец ReportTreeColumn), текст от кружка – на одном расстоянии на всех ступенях,
    /// «Развернуть/свернуть все ветви» внизу, ▼ ▲ спрятаны, галочка «Развернуть отчетную иерархию» снята.
    /// </summary>
    [Fact]
    public void Тест294_дерево_строк_итога()
    {
        var table = Seed();
        UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, table, "Стол");
            vm.HideZeros = vm.HideEmptyBranches = false;   // проверка не о скрытии (умолчание «да» с 19.10.2026)
            vm.Levels.Add(new TraceField("Имя", false) { Section = "Отправители (приход)" });
            // Стол в итог не берётся: забор – условиями (с 17.10.2026 «Пройти» забирает по условиям и корень).
            vm.Conditions.Add(new AL.ViewModels.TraceCondition(new TraceField("Название", false) { Section = "Объекты" }, new[] { "Доска", "Гвоздь" }));
            vm.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });
            var view = new AL.Views.TraceSetupView { DataContext = vm };
            var window = new System.Windows.Window { Content = view, Width = 1400, Height = 800, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -3000, Top = -3000 };
            window.Show();
            try
            {
                vm.ShowCommand.Execute(null);
                for (var i = 0; i < 4; i++) { UiThread.DoEvents(); window.UpdateLayout(); }
                Assert.Equal(5, vm.ResultView!.Count);   // открыт раскрытым (решение пользователя, 21.10.2026), как «Остатки и обороты»

                var grid = (System.Windows.Controls.DataGrid)view.FindName("GroupsGrid");
                Assert.IsType<System.Windows.Controls.DataGridTemplateColumn>(grid.Columns[0]);
                var toggles = UiThread.Find<System.Windows.Controls.Primitives.ToggleButton>(grid).Where(t => t.IsVisible).ToList();
                Assert.Equal(2, toggles.Count);
                toggles[0].RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                UiThread.DoEvents();
                Assert.Equal(4, vm.ResultView!.Count);   // ветвь «АА» свёрнута
                Assert.DoesNotContain("    Доска|2", Rows(vm.ResultView));

                var all = UiThread.Find<System.Windows.Controls.Primitives.ToggleButton>(view)
                    .Single(t => Equals(t.ToolTip, AL.Services.Lang.T("Развернуть/свернуть все ветви")));
                Assert.True(all.IsVisible);
                all.IsChecked = true;
                for (var i = 0; i < 4; i++) { UiThread.DoEvents(); window.UpdateLayout(); }
                Assert.Equal(5, vm.ResultView!.Count);
                Assert.False(UiThread.Find<System.Windows.Controls.Button>(view).Any(b => b.IsVisible && b.Command == vm.DownCommand));

                // Текст от кружка – на одном расстоянии на всех ступенях (как в дереве «Свойств»: ячейка 16 + 5).
                var gaps = new List<double>();
                foreach (var cell in UiThread.Find<System.Windows.Controls.DataGridCell>(grid).Where(c => c.Column == grid.Columns[0]))
                {
                    var slot = UiThread.Find<System.Windows.Controls.Grid>(cell).First(g => g.Width == 16);
                    var text = UiThread.Find<System.Windows.Controls.TextBlock>(cell).First(t => t.Text.Length > 0);
                    Assert.Equal(text.Text, text.Text.TrimStart());
                    gaps.Add(Math.Round(text.TranslatePoint(new System.Windows.Point(), slot).X, 1));
                }

                Assert.Equal(5, gaps.Count);
                Assert.Single(gaps.Distinct());

                // «Свернуть все» – верхний уровень.
                all.IsChecked = false;
                for (var i = 0; i < 4; i++) { UiThread.DoEvents(); window.UpdateLayout(); }
                Assert.Equal(new[] { "АА|2", "[Пусто]|10", "Итого|12" }, Rows(vm.ResultView));

                // Сохранённый отчёт открывается свёрнутым; галочки на экране нет.
                var xaml = System.IO.File.ReadAllText(System.IO.Path.Combine(Src(), "Views", "TraceSetupView.xaml"));
                Assert.DoesNotContain("Развернуть отчетную иерархию (строки)", xaml);   // галочка снята (20.10.2026)
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>Построить итог окна (как кнопкой «Дальше»): уровень – «Отправители: Имя», забор – доска и гвоздь.</summary>
    private TraceSetupViewModel Built(int table, MainHost.ShellStub shell, Action<TraceSetupViewModel>? setup = null, SavedTraceReport? saved = null)
    {
        var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, table, "Стол", saved);
        if (saved is null)
        {
            vm.HideZeros = vm.HideEmptyBranches = false;
            vm.Levels.Add(new TraceField("Имя", false) { Section = "Отправители (приход)" });
            vm.Conditions.Add(new AL.ViewModels.TraceCondition(new TraceField("Название", false) { Section = "Объекты" }, new[] { "Доска", "Гвоздь" }));
        }

        setup?.Invoke(vm);
        vm.ShowCommand.Execute(null);
        return vm;
    }

    /// <summary>
    /// ТЕСТ 425 (решение пользователя, 21.10.2026): «ЧИСЛО ОДНОИМЕННЫХ ОБЪЕКТОВ (КУЧ)» – и в «Трассировке», как в «Остатках и оборотах»: у строки –
    /// число различных названий её объектов (не сумма), столбец «Чо», шапка «Число объектов».
    /// </summary>
    [Fact]
    public void Тест425_Число_одноименных_объектов()
    {
        var table = Seed();
        UiThread.Run(() =>
        {
            var vm = Built(table, new MainHost.ShellStub(), v => { v.CountWhole = true; v.UseNameCount = true; });   // только при «Брать целиком» (26.10.2026)
            var view = vm.ResultView!;
            Assert.True(view.Table!.Columns.Contains(TraceColumns.NamesColumn));
            string Cell(string label) => view.Cast<DataRowView>().Single(r => r[0]?.ToString()?.Trim() == label)[TraceColumns.NamesColumn]?.ToString() ?? string.Empty;
            Assert.Equal("1", Cell("АА"));        // доска
            Assert.Equal("1", Cell("[Пусто]"));   // гвоздь
            Assert.Equal("2", Cell("Итого"));     // два названия
            var heads = Assert.IsAssignableFrom<IEnumerable<TraceColumnHead>>(view.Table.ExtendedProperties[TraceColumnHead.TableKey]);
            Assert.Contains(heads, h => h.Key == TraceColumns.NamesColumn && h.Field == "Число объектов");

            // сохраняется с отчётом
            Assert.True(vm.BuildSaved("Чо").UseNameCount);

            // ТЕСТ 496 (решение пользователя, 26.10.2026): при «Брать долю» галочка притушена и снята, столбца нет; сохранённый отчёт
            // с «Брать долю» и поставленной галочкой читается без неё.
            vm.CountShare = true;
            Assert.False(vm.NameCountEnabled);
            Assert.False(vm.UseNameCount);
            vm.UseNameCount = true;   // даже поставленная в обход окна – в итог не идёт
            vm.ShowCommand.Execute(null);
            Assert.False(vm.ResultView!.Table!.Columns.Contains(TraceColumns.NamesColumn));
            var other = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(), table, "Стол");
            other.LoadFrom(new SavedTraceReport { Name = "Доля", ShareMode = 0, UseNameCount = true });
            Assert.False(other.UseNameCount);
            other.LoadFrom(new SavedTraceReport { Name = "Целиком", ShareMode = 1, UseNameCount = true });
            Assert.True(other.NameCountEnabled);
            Assert.True(other.UseNameCount);
        });
    }

    /// <summary>
    /// ТЕСТ 426 (замечание пользователя, 21.10.2026): ЕДИНИЦА – СТРОКОЙ ШАПКИ И У ОТЧЁТА, ЗАПУЩЕННОГО БЕЗ ОКНА «ДАННЫЕ» («1. Объекты»): списки единиц Ов
    /// и Пв строились лишь при показе окна «Данные», и без него у шапки не было единиц, а числа шли в часах вместо сохранённой единицы.
    /// Отчёт открывается раскрытым (21.10.2026).
    /// </summary>
    [Fact]
    public void Тест426_единицы_и_раскрытый_вид_у_сохранённого_отчёта()
    {
        var table = Seed();
        var minute = _db.Repo.GetMeasureUnits().First(u => u.Measure.Code == Measures.Time.Code && Math.Abs(u.Ratio - 1d / 60d) < 1e-9);
        UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var first = Built(table, shell);
            first.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });
            first.UseSpent = first.UseConsumed = true;
            var saved = first.BuildSaved("Ед");
            saved.UnitIds = new Dictionary<string, int> { [BalanceReportSetupViewModel.ConsumedUnitKey] = minute.Id };

            var vm = Built(table, shell, saved: saved);
            var heads = ((IEnumerable<TraceColumnHead>)vm.ResultView!.Table!.ExtendedProperties[TraceColumnHead.TableKey]!).ToList();
            Assert.Equal(minute.Name.ToLower(System.Globalization.CultureInfo.CurrentCulture),
                heads.Single(h => h.Key == TraceColumns.ConsumedColumn).Unit.ToLower(System.Globalization.CultureInfo.CurrentCulture));
            Assert.False(string.IsNullOrEmpty(heads.Single(h => h.Key == TraceColumns.SpentColumn).Unit));   // текущая единица времени
            Assert.True(vm.AllExpanded);   // раскрыт: видны и строки второго уровня
            Assert.Contains(vm.ResultView.Cast<DataRowView>(), r => r[0]?.ToString()?.Trim() == "Доска");
        });
    }

    /// <summary>
    /// ТЕСТ 427 (ошибка пользователя, 21.10.2026): ИТОГ ИЗ «1. ОБЪЕКТЫ» С ЗАПОМНЕННОЙ «СЕТЬЮ» – сеть открывается поверх показанного итога, а не после
    /// его закрытия: прежде вызов стоял после ShowModal, и уход по меню из сети или «Детализации» снова открывал сеть (выход – вторым щелчком).
    /// </summary>
    [Fact]
    public void Тест427_запомненная_сеть_не_открывается_после_закрытия_итога()
    {
        var table = Seed();
        const string key = "Трассировка: режим итога";
        var was = UserSettings.Current.GetViewMode(key, 0);
        UserSettings.Current.SetViewMode(key, 3);
        try
        {
            UiThread.Run(() =>
            {
                var report = Built(table, new MainHost.ShellStub(), v => v.StopAfterTake = false).BuildSaved("Сеть");
                // Итог закрыт сразу (заглушка оболочки ShowModal не ждёт) – сети нет.
                var shell = new MainHost.ShellStub();
                new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, table, "Стол", report).RunSaved();
                UiThread.DoEvents();
                Assert.DoesNotContain(shell.Contents, c => c is TraceHistoryViewModel);

                // Итог на экране – сеть поверх него.
                var shown = new MainHost.ShellStub();
                var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shown, table, "Стол", report);
                vm.RunSaved();
                shown.Overlay = vm;
                UiThread.DoEvents();
                Assert.Contains(shown.Contents, c => c is TraceHistoryViewModel);
            });
        }
        finally
        {
            UserSettings.Current.SetViewMode(key, was);
        }
    }

    /// <summary>
    /// ТЕСТ 428 (проверка оптимальности «Сети», решение пользователя, 21.10.2026): встречный ярлык строится при первом открытии, а сеть берёт узлы,
    /// прочитанные построением итога (общая память чтения) – запросов к базе меньше, чем у той же сети своей памятью.
    /// </summary>
    [Fact]
    public void Тест428_сеть_лениво_и_памятью_итога()
    {
        var table = Seed();
        UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var vm = Built(table, shell, v => v.StopAfterTake = false);
            var queries = 0;
            AL.Data.DbCounter.QueryObserver = (_, _) => queries++;
            try
            {
                vm.ResultMode = 3;
                var net = Assert.IsType<TraceHistoryViewModel>(shell.Contents.Last());
                var withMemo = queries;
                Assert.NotEmpty(net.Ancestors.Roots);
                Assert.Empty(net.Descendants.Roots);   // встречный – ещё не строился
                net.ActiveTab = 1;
                // Стол текущий – будущего у него нет (решение пользователя, 25.10.2026): на встречном ярлыке он один (тест 503, 27.10.2026).
                var root = Assert.Single(net.Descendants.Roots);
                Assert.Equal("Стол", root.Name);
                Assert.Empty(root.Children);

                // Та же сеть без памяти итога – запросов больше.
                typeof(TraceSetupViewModel).GetField("_netMemo", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .SetValue(vm, new ReadMemoStore(keepRows: true));
                queries = 0;
                vm.ResultMode = 3;
                Assert.True(withMemo < queries, $"с памятью итога {withMemo}, без неё {queries}");
            }
            finally
            {
                AL.Data.DbCounter.QueryObserver = null;
            }
        });
    }

    /// <summary>
    /// ТЕСТ 503 (ошибки пользователя, 27.10.2026): «СЕТЬ» – а) выбранный объект всегда в корне обоих ярлыков: у невыбывшего «Потомки» – он один
    /// (прежде ярлык был пуст); б) встречный ярлык – справочный обход без условий забора и останова: от доски, которая сама находка отчёта
    /// («Останавливать обход после забора данных»), потомки видны (прежде обход останавливался на ней, ярлык – одна доска). Кнопка
    /// «Сделать текущим» скрыта, код оставлен.
    /// </summary>
    [Fact]
    public void Тест503_сеть_корень_и_встречный_ярлык()
    {
        var table = Seed();
        UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var vm = Built(table, shell, v => v.StopAfterTake = true);
            vm.ResultMode = 3;
            var net = Assert.IsType<TraceHistoryViewModel>(shell.Contents.Last());
            var stol = Assert.Single(net.Ancestors.Roots);
            Assert.Equal("Стол", stol.Name);
            Assert.Contains(stol.Children, c => c.Name == "Доска");

            net.ActiveTab = 1;
            Assert.Equal("Стол", Assert.Single(net.Descendants.Roots).Name);   // а)

            // б) Доска – находка отчёта; от неё встречный ярлык «Потомки» – до стола.
            net.ActiveTab = 0;
            net.GoTo(stol.Children.First(c => c.Name == "Доска"));
            net.ActiveTab = 1;
            var board = Assert.Single(net.Descendants.Roots);
            Assert.Equal("Доска", board.Name);
            Assert.Contains(Flat(board), n => n.Name == "Стол");
            net.ActiveTab = 0;
            Assert.Equal("Доска", Assert.Single(net.Ancestors.Roots).Name);   // полученная извне – предков нет
        });

        var history = System.IO.File.ReadAllText(System.IO.Path.Combine(Src(), "Views", "TraceHistoryView.xaml"));
        Assert.Contains("x:Name=\"MakeCurrentButton\" Visibility=\"Collapsed\"", history);

        static IEnumerable<ObjectHistoryNode> Flat(ObjectHistoryNode n) => new[] { n }.Concat(n.Children.SelectMany(Flat));
    }

    /// <summary>
    /// ТЕСТ 433 (решения пользователя, 21.10.2026): «СЕТЬ» – КНОПКА «НАЗАД», КАК В «ТАБЛИЦЕ» И «ФОРМЕ»: сеть закрывается, и итог делает свой
    /// «Назад» (здесь – в окно «Что ищем»). «Останавливать обход после забора данных» – под «Отслеживать связи».
    /// </summary>
    [Fact]
    public void Тест433_Назад_в_сети_и_место_галочки_останова()
    {
        var table = Seed();
        UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var vm = Built(table, shell, v => v.StopAfterTake = false);
            Assert.Equal(TraceSetupViewModel.ResultPage, vm.Page);
            shell.Answer = content =>
            {
                var net = Assert.IsType<TraceHistoryViewModel>(content);
                shell.Overlay = net;
                net.BackToPreviousCommand.Execute(null);
                shell.Overlay = vm; // ShowModal возвращает управление владельцу после закрытия сети.
                return true;
            };
            vm.ResultMode = 3;
            Assert.Equal(1, shell.Closed);   // сеть закрыта
            Assert.Equal(TraceSetupViewModel.FindPage, vm.Page);   // «Назад» итога – без следующего такта диспетчера
        });

        var history = System.IO.File.ReadAllText(System.IO.Path.Combine(Src(), "Views", "TraceHistoryView.xaml"));
        Assert.Contains("Command=\"{Binding BackToPreviousCommand}\"", history);
        var setup = System.IO.File.ReadAllText(System.IO.Path.Combine(Src(), "Views", "TraceSetupView.xaml"));
        int At(string s) => setup.IndexOf(s, StringComparison.Ordinal);
        Assert.True(At("TrackedChoices[2]") < At("Останавливать обход (по ветви) после забора данных\" IsChecked")
                    && At("Останавливать обход (по ветви) после забора данных\" IsChecked") < At("Text=\"Направление обхода\""));
    }

    /// <summary>
    /// ТЕСТ 429 (решение пользователя, 21.10.2026): ПОРЯДОК ОТЧЁТОВ «ТРАССИРОВКИ» – ПОЛЬЗОВАТЕЛЯ: номер в первом окне, «Выше»/«Ниже», новый – в конец,
    /// пересохранение – на своём месте; в кнопке-списке «1. Объекты» – «N. Название» (как список кнопки действий).
    /// </summary>
    [Fact]
    public void Тест429_порядок_отчётов_и_номера()
    {
        var s = UserSettings.Current;
        var kept = s.SavedTraceReports?.ToList();
        var keptChosen = s.ChosenTraceReport;
        try
        {
            s.SavedTraceReports = new List<SavedTraceReport>();
            TraceReportStore.Reload();
            foreach (var name in new[] { "В", "А", "Б" })
            {
                TraceReportStore.Save(new SavedTraceReport { Name = name });
            }

            string Order() => string.Join(",", TraceReportStore.Reports.Select(r => r.Number + "." + r.Name));
            Assert.Equal("1.В,2.А,3.Б", Order());   // не по названию

            TraceReportStore.Move(TraceReportStore.Find("Б")!, -1);
            Assert.Equal("1.В,2.Б,3.А", Order());
            Assert.False(TraceReportStore.Move(TraceReportStore.Find("В")!, -1));   // выше некуда
            TraceReportStore.Save(new SavedTraceReport { Name = "Б", UseNameCount = true });   // пересохранение – на месте
            Assert.Equal("1.В,2.Б,3.А", Order());

            UiThread.Run(() =>
            {
                var vm = new TraceReportsViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub());
                vm.Reload();
                vm.Selected = vm.Reports.Single(r => r.Name == "А");
                vm.MoveUpCommand.Execute(null);
                Assert.Equal("1.В,2.А,3.Б", Order());
                Assert.Equal("А", vm.Selected?.Name);

                var button = new AL.Views.TraceReportButton();
                var menu = button.OpenList();
                Assert.Equal(new[] { "1. В", "2. А", "3. Б" },
                    menu.Items.OfType<System.Windows.Controls.MenuItem>().Select(i => i.Header?.ToString()).ToArray());
                menu.IsOpen = false;

                // ТЕСТ 442 (решение пользователя, 22.10.2026): порядок – и перетаскиванием: брошенный встаёт на место цели (вниз – за ней, вверх –
                // перед ней).
                vm.MoveOnto(vm.Reports.Single(r => r.Name == "В"), vm.Reports.Single(r => r.Name == "Б"));
                Assert.Equal("1.А,2.Б,3.В", Order());
                Assert.Equal("В", vm.Selected?.Name);
                vm.MoveOnto(vm.Reports.Single(r => r.Name == "Б"), vm.Reports.Single(r => r.Name == "А"));
                Assert.Equal("1.Б,2.А,3.В", Order());
            });
        }
        finally
        {
            s.SavedTraceReports = kept ?? new List<SavedTraceReport>();
            s.ChosenTraceReport = keptChosen;
            TraceReportStore.Reload();
        }
    }

    /// <summary>
    /// ТЕСТ 430 (ошибка пользователя, 21.10.2026): «ДОБАВИТЬ» В «4. ТРАССИРОВКА» – ОКНО НАЗВАНИЯ МЕНЮ НЕ БЛОКИРУЕТ: настройка открывается изнутри него и
    /// наследовала блокировку – меню оставалось притушенным всю настройку.
    /// </summary>
    [Fact]
    public void Тест430_окно_названия_меню_не_блокирует()
    {
        UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var vm = new TraceReportsViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell);
            var view = new AL.Views.TraceReportsView { DataContext = vm };
            var window = new System.Windows.Window { Content = view, Width = 900, Height = 600, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -3000, Top = -3000 };
            window.Show();
            try
            {
                UiThread.DoEvents();
                var add = UiThread.Find<System.Windows.Controls.Button>(view).First(b => Equals(b.ToolTip, AL.Services.Lang.T("Добавить отчёт")));
                add.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                var panel = Assert.IsType<AL.Views.TabbedAddPanel>(shell.Contents.Last());
                Assert.DoesNotContain(panel, shell.MenuBlocking);
            }
            finally
            {
                window.Close();
            }
        });
    }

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

    private static IEnumerable<System.Windows.DependencyObject> Visuals(System.Windows.DependencyObject d)
    {
        yield return d;
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++)
        {
            foreach (var x in Visuals(System.Windows.Media.VisualTreeHelper.GetChild(d, i)))
            {
                yield return x;
            }
        }
    }

    /// <summary>
    /// ТЕСТ 386 (решения пользователя, 19.10.2026): а) поле перетаскивается копией между «Отчетной иерархией» и «Детализацией» в обе стороны;
    /// б) заголовок «Сети» – тот же, что у таблицы итога; в) итог и «Сеть» – только измерители, выбранные в окне «Данные», каждый своим
    /// столбцом, сокращение и единица строкой ниже; «Числа» и «Ед.» (списка единиц) в «Сети» нет, числа – в выбранных единицах.
    /// </summary>
    [Fact]
    public void Тест386_поля_между_окнами_заголовок_и_измерители_сети()
    {
        var table = Seed();
        UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, table, "Стол");
            vm.StopAfterTake = false;
            var name = new TraceField("Название", false) { Section = "Объекты" };
            var sort = new TraceField("Сорт", false) { Section = "Объекты" };
            vm.Levels.Add(name);
            vm.DetailFields.Add(sort);
            // а) Копия – в другое окно, исходное остаётся; повтор не добавляется.
            vm.CopyField(name, toDetail: true);
            vm.CopyField(sort, toDetail: false);
            vm.CopyField(sort, toDetail: false);
            Assert.Equal(new[] { "Название", "Сорт" }, vm.Levels.Select(l => l.Name).ToArray());
            Assert.Equal(new[] { "Сорт", "Название" }, vm.DetailFields.Select(l => l.Name).ToArray());
            // ТЕСТ 387: Delete в подокне убирает выделенное (здесь – «Сорт» из «Отчетной иерархии»).
            vm.Page = TraceSetupViewModel.FindPage;
            var setupView = new AL.Views.TraceSetupView { DataContext = vm };
            var setupWindow = new System.Windows.Window { Content = setupView, Width = 1400, Height = 800, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -3000, Top = -3000 };
            setupWindow.Show();
            try
            {
                for (var i = 0; i < 5; i++) { UiThread.DoEvents(); setupWindow.UpdateLayout(); }
                var levels = Visuals(setupView).OfType<System.Windows.Controls.ListBox>().Single(l => l.Tag as string == "levels");
                vm.SelectedLevel = vm.Levels.Single(l => l.Name == "Сорт");
                levels.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                    System.Windows.PresentationSource.FromVisual(levels)!, 0, System.Windows.Input.Key.Delete)
                    { RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent });
                Assert.Equal(new[] { "Название" }, vm.Levels.Select(l => l.Name).ToArray());
            }
            finally
            {
                setupWindow.Close();
            }

            // в) Только масса и номинал.
            vm.UseQuantity = false;
            vm.UseMass = true;
            vm.UseSum = true;
            vm.HideZeros = false;
            vm.ReportName = "Измерители";
            vm.SaveReportCommand.Execute(null);
            var run = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, table, "Стол", TraceReportStore.Find("Измерители"));
            run.RunSaved();
            var heads = (IReadOnlyList<TraceColumnHead>)run.ResultView!.Table!.ExtendedProperties[TraceColumnHead.TableKey]!;
            Assert.Equal(new[] { "М", "Н" }, heads.Select(h => h.Key).ToArray());

            run.ResultMode = 3;
            var net = Assert.IsType<TraceHistoryViewModel>(shell.Contents.Last());
            Assert.Equal(run.HeaderText, net.HeaderText);   // б)
            Assert.False(net.ShowNumber);
            Assert.Equal(new[] { Measures.Mass, Measures.Sum }, net.ReportMeasures!.ToArray());
            Assert.False(string.IsNullOrEmpty(net.ReportUnits!["М"]));

            var view = new AL.Views.TraceHistoryView { DataContext = net };
            var window = new System.Windows.Window { Content = view, Width = 1400, Height = 800, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -3000, Top = -3000 };
            window.Show();
            try
            {
                for (var i = 0; i < 5; i++) { UiThread.DoEvents(); window.UpdateLayout(); }
                var header = (System.Windows.Controls.Grid)view.FindName("HeaderGrid");
                double Width(string column) => ((System.Windows.Controls.ColumnDefinition)view.FindName(column)).ActualWidth;
                Assert.Equal(0d, Width("ColNum"));
                Assert.Equal(0d, Width("ColUnit"));
                Assert.Equal(0d, Width("ColQty"));
                Assert.True(Width("ColMass") > 0d);
                Assert.True(Width("ColSum") > 0d);
                var texts = Visuals(header).OfType<System.Windows.Controls.TextBlock>().Where(t => t.IsVisible).Select(t => t.Text).ToList();
                _out.WriteLine("386 шапка сети: " + string.Join(" | ", texts));
                Assert.Contains("М", texts);
                Assert.Contains(net.ReportUnits["М"], texts);   // единица – своей строкой под полем, шапка – как у «Остатков и оборотов» (тест 387)
                Assert.Equal(System.Windows.Media.Colors.Black,
                    ((System.Windows.Media.SolidColorBrush)Visuals(header).OfType<System.Windows.Controls.TextBlock>().First(t => t.Text == "М").Foreground).Color);

                // ТЕСТ 387 (решения пользователя, 19.10.2026): «Детализация» притушена и без выбранной строки.
                run.ResultSelected = null;
                Assert.False(run.ShowDetailCommand.CanExecute(null));
                run.ResultSelected = run.ResultView!.Cast<DataRowView>().First();
                Assert.True(run.ShowDetailCommand.CanExecute(null) || run.ResultSelected["__row"] is int g && g < 0);
                Assert.DoesNotContain("Число", texts);
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>
    /// ТЕСТ 389 (решения пользователя, 19.10.2026): а) «▲/▼» действуют и у «Детализации»; б) столбцы итога перетаскиваются, порядок
    /// запоминается у сохранённого отчёта, как в «Остатках и оборотах».
    /// </summary>
    [Fact]
    public void Тест389_детализация_вверх_вниз_и_порядок_столбцов()
    {
        var table = Seed();
        UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, table, "Стол");
            vm.HideZeros = vm.HideEmptyBranches = false;   // проверка не о скрытии (умолчание «да» с 19.10.2026)
            vm.StopAfterTake = false;
            vm.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });
            vm.DetailFields.Add(new TraceField("Название", false) { Section = "Объекты" });
            vm.DetailFields.Add(new TraceField("Сорт", false) { Section = "Объекты" });
            vm.ActivePane = 3;
            Assert.True(vm.PaneHasOrder);
            vm.SelectedDetailField = vm.DetailFields[1];
            vm.LevelUpCommand.Execute(null);
            Assert.Equal(new[] { "Сорт", "Название" }, vm.DetailFields.Select(d => d.Name).ToArray());
            vm.LevelDownCommand.Execute(null);
            Assert.Equal(new[] { "Название", "Сорт" }, vm.DetailFields.Select(d => d.Name).ToArray());

            vm.UseQuantity = vm.UseMass = true;
            vm.ReportName = "Порядок";
            vm.SaveReportCommand.Execute(null);

            List<string> Columns(Action<System.Windows.Controls.DataGrid, AL.Views.TraceSetupView>? act)
            {
                var run = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, table, "Стол",
                    TraceReportStore.Find("Порядок"));
                var view = new AL.Views.TraceSetupView { DataContext = run };
                var window = new System.Windows.Window { Content = view, Width = 1400, Height = 800, ShowActivated = false,
                    WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -3000, Top = -3000 };
                window.Show();
                try
                {
                    run.RunSaved();
                    for (var i = 0; i < 5; i++) { UiThread.DoEvents(); window.UpdateLayout(); }
                    var grid = (System.Windows.Controls.DataGrid)view.FindName("GroupsGrid");
                    Assert.True(grid.CanUserReorderColumns);
                    act?.Invoke(grid, view);
                    return grid.Columns.OrderBy(c => c.DisplayIndex).Select(c => c.SortMemberPath).Where(p => p is "К" or "М").ToList();
                }
                finally
                {
                    window.Close();
                }
            }

            Assert.Equal(new[] { "К", "М" }, Columns(null).ToArray());
            // «Перетаскивание»: масса – перед количеством (обработчик окна, как после броска мышью).
            Columns((grid, view) =>
            {
                var mass = grid.Columns.Single(c => c.SortMemberPath == "М");
                mass.DisplayIndex = grid.Columns.Single(c => c.SortMemberPath == "К").DisplayIndex;
                typeof(AL.Views.TraceSetupView).GetMethod("OnColumnReordered", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .Invoke(view, new object?[] { grid, new System.Windows.Controls.DataGridColumnEventArgs(mass) });
            });
            Assert.Equal(new[] { "М", "К" }, Columns(null).ToArray());   // порядок запомнен у отчёта
        });
    }

    /// <summary>
    /// ТЕСТ 390 (решение пользователя, 19.10.2026): зелёная рамка окна «Данные» по направлению трудовой связи – СНЯТА 25.10.2026 (решение
    /// пользователя); ТЕСТ 483: при трудовых связях – один измеритель («Орудие 🡪 Предмет» – Ов, «Предмет 🡨 Орудие» – Пв), прочее притушено (26.10.2026).
    /// </summary>
    [Fact]
    public void Тест390_Тест483_рамок_нет_главный_накопитель_по_связи()
    {
        var table = Seed();
        UiThread.Run(() =>
        {
            var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(), table, "Стол");
            vm.Page = TraceSetupViewModel.DataPage;
            var view = new AL.Views.TraceSetupView { DataContext = vm };
            var window = new System.Windows.Window { Content = view, Width = 1400, Height = 900, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -3000, Top = -3000 };
            window.Show();
            try
            {
                (bool Spent, bool Consumed) Green()
                {
                    for (var i = 0; i < 3; i++) { UiThread.DoEvents(); window.UpdateLayout(); }
                    bool FramedGreen(string caption)
                    {
                        var box = Visuals(view).OfType<System.Windows.Controls.CheckBox>().First(c => (c.Content as string ?? string.Empty).Contains(caption));
                        for (System.Windows.DependencyObject? d = box; d is not null; d = System.Windows.Media.VisualTreeHelper.GetParent(d))
                        {
                            if (d is System.Windows.Controls.Border { BorderThickness.Left: 2 } b)
                            {
                                return b.BorderBrush is System.Windows.Media.SolidColorBrush s && s.Color == System.Windows.Media.Color.FromRgb(0x2E, 0xCC, 0x40);
                            }
                        }

                        return false;
                    }

                    return (FramedGreen("(Ов)"), FramedGreen("(Пв)"));
                }

                // ТЕСТ 483 (решения пользователя, 25–26.10.2026): рамки сняты; при трудовых связях – один измеритель: «Орудие 🡪 Предмет» – Ов,
                // «Предмет 🡨 Орудие» – Пв; второй и «Тр» притушены при любом «Методе подсчета».
                bool Enabled(string caption)
                    => Visuals(view).OfType<System.Windows.Controls.CheckBox>().First(c => (c.Content as string ?? string.Empty).Contains(caption)).IsEnabled;
                (bool Ov, bool Pv, bool Tr) Access() => (Enabled("(Ов)"), Enabled("(Пв)"), Enabled("(Тр"));
                Assert.Equal((false, false), Green());
                Assert.Equal((true, true, true), Access());
                vm.TrackedLabor = true;
                Assert.Equal((false, false), Green());
                Assert.Equal((true, false, false), Access());
                Assert.True(vm.UseSpent);   // выбор связи ставит галочку на её измерителе
                vm.TrackedToTools = true;
                Assert.Equal((false, false), Green());
                Assert.Equal((false, true, false), Access());
                vm.CountWhole = true;
                Assert.Equal((false, true, false), Access());
                vm.CountShare = true;

                // В итог идёт только измеритель связи, даже если галочки стоят.
                vm.UseSpent = vm.UseConsumed = vm.UseLabor = true;
                vm.StopAfterTake = false;
                vm.HideZeros = false;   // столбцы труда в этом наборе пустые – не прятать
                vm.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });
                vm.ShowCommand.Execute(null);
                var columns = vm.ResultView!.Table!.Columns.Cast<System.Data.DataColumn>().Select(c => c.ColumnName).ToList();
                Assert.Contains(TraceColumns.ConsumedColumn, columns);
                Assert.DoesNotContain(TraceColumns.SpentColumn, columns);
                Assert.DoesNotContain(TraceColumns.LaborColumn, columns);
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>
    /// ТЕСТ 391 (решения пользователя, 19.10.2026): а) «Не показывать строки и столбцы с нулевыми значениями» и «Не показывать ветви с пустым
    /// значением» – по умолчанию да; б) «или» с несколькими выбранными значениями – отдельные условия (по одному значению, своими группами),
    /// «и» – одно условие со всеми; в) последний режим итога («Таблица», «Форма», «Сеть») помнится между сеансами, итог открывается в нём.
    /// </summary>
    [Fact]
    public void Тест391_умолчания_или_и_режим_итога()
    {
        var table = Seed();
        UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, table, "Стол");
            Assert.True(vm.HideZeros);
            Assert.False(vm.HideEmptyBranches);   // по умолчанию – нет (26.10.2026; тест 496)
            Assert.True(new SavedTraceReport().HideZeros);
            Assert.False(new SavedTraceReport().HideEmptyBranches);

            vm.LoadTrees();
            var properties = vm.LeftTabs.OfType<ReportTreeTab>().Single(tab => tab.Header == "Свойства").Combined!;
            var objects = Assert.Single(properties.TreeRoots).Children.Single(node => node.NavCaption == "Объекты");
            var names = objects.Children.Select(node => node.NavCaption).ToList();
            Assert.DoesNotContain(Operators.Field, names);
            Assert.Equal(names.IndexOf(ObjectUsage.Field) + 1, names.IndexOf("Контрагенты"));

            var kind = new TraceField("Типаж", false) { Section = "Контрагенты" };
            var or = TraceSetupViewModel.SplitForOr(kind, new[] { "Работники", "Чужие" }, orGroup: true, negated: false).ToList();
            Assert.Equal(new[] { "Работники", "Чужие" }, or.Select(c => Assert.Single(c.Picked)).ToArray());
            var and = Assert.Single(TraceSetupViewModel.SplitForOr(kind, new[] { "Работники", "Чужие" }, orGroup: false, negated: false));
            Assert.Equal(2, and.Picked.Count);

            vm.StopAfterTake = false;
            vm.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });
            vm.ReportName = "Режим итога";
            vm.SaveReportCommand.Execute(null);
            TraceSetupViewModel Run()
            {
                var run = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, table, "Стол",
                    TraceReportStore.Find("Режим итога"));
                run.RunSaved();
                return run;
            }

            var first = Run();
            Assert.False(first.IsFormMode);
            first.ResultMode = 1;   // «Форма»
            Assert.True(Run().IsFormMode);
            Run().ResultMode = 3;   // «Сеть»
            var before = shell.Contents.Count;
            var withNet = Run();
            shell.Overlay = withNet;   // итог на экране – сеть открывается поверх него тактом позже (21.10.2026)
            UiThread.DoEvents();
            shell.Overlay = null;
            Assert.IsType<TraceHistoryViewModel>(shell.Contents.Last());   // итог, затем сеть поверх
            Assert.Equal(before + 2, shell.Contents.Count);
            Run().ResultMode = 0;
            before = shell.Contents.Count;
            Assert.False(Run().IsFormMode);
            Assert.Equal(before + 1, shell.Contents.Count);
        });
    }

    /// <summary>
    /// ТЕСТ 461 (решения пользователя, 23.10.2026): диаграмма рядом с итогом «Трассировки», как в «Остатках и оборотах» – ветвь по
    /// выбранной строке, столбец – числовой столбец итога; «Итого» в диаграмму не входит.
    /// </summary>
    [Fact]
    public void Тест461_диаграмма_рядом_с_итогом()
    {
        var table = Seed();
        UiThread.Run(() =>
        {
            var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(), table, "Стол");
            vm.HideZeros = vm.HideEmptyBranches = false;
            vm.Levels.Add(new TraceField("Имя", false) { Section = "Отправители (приход)" });
            vm.Conditions.Add(new AL.ViewModels.TraceCondition(new TraceField("Название", false) { Section = "Объекты" }, new[] { "Доска", "Гвоздь" }));
            vm.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });
            vm.UseMass = true;   // второй числовой столбец – тесту 476
            var view = new AL.Views.TraceSetupView { DataContext = vm };
            var window = new System.Windows.Window { Content = view, Width = 1400, Height = 800, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -3000, Top = -3000 };
            window.Show();
            try
            {
                vm.ShowCommand.Execute(null);
                vm.ChartShown = true;
                for (var i = 0; i < 4; i++) { UiThread.DoEvents(); window.UpdateLayout(); }
                var chart = vm.Chart;
                Assert.Contains(chart.Columns, c => c.Key == "К");
                chart.Column = chart.Columns.First(c => c.Key == "К");
                _out.WriteLine(string.Join("; ", chart.Data!.Slices.Select(s => $"{s.Label}={s.Value}")));
                Assert.Equal(12d, chart.Data!.Slices.Sum(s => s.Value));                     // «Итого» не вошло
                Assert.DoesNotContain(chart.Data.Slices, s => s.Label == "Итого");

                // Строка «Доска» – ветвь отправителя «АА».
                vm.ResultSelected = vm.ResultView!.Cast<System.Data.DataRowView>().First(r => r[0].ToString()!.Trim() == "Доска");
                Assert.Equal("Всё / АА", chart.Branch!.Path);
                Assert.Equal(new[] { ("Доска", 2d) }, chart.Data!.Slices.Select(s => (s.Label, s.Value)));

                var chartView = (AL.Views.ReportChartView)view.FindName("ChartView");
                for (var i = 0; i < 3; i++) { UiThread.DoEvents(); window.UpdateLayout(); }
                Assert.True(chartView.IsVisible);
                Assert.NotNull(chartView.Plot);

                // ТЕСТ 476 (решение пользователя, 25.10.2026): столбец диаграммы – только выбор в списке «Столбец»; текущая ячейка таблицы его не меняет.
                var grid = (System.Windows.Controls.DataGrid)view.FindName("GroupsGrid");
                var mass = grid.Columns.First(c => c.SortMemberPath == "М");
                grid.CurrentCell = new System.Windows.Controls.DataGridCellInfo(grid.Items[0], mass);
                UiThread.DoEvents();
                Assert.Equal("К", chart.Column!.Key);
            }
            finally
            {
                vm.ChartShown = false;
                window.Close();
            }
        });
    }
}
