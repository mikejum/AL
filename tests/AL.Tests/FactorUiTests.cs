using System.Data;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 120 (этап 4 «новых измерителей», вторая волна – коэффициенты в интерфейсе; решения
/// пользователя 26.09.2026): семь коэффициентов «К↔М», «М↔П», «К↔П», «М↔О», «К↔О», «М↔Д», «К↔Д»
/// а) таблица «Свойств объектов»: семь столбцов одной ширины; у объёмного названия открыты «М↔О» и
///    «К↔О», прочие пять – «×» и заперты (таблица, форма записи, окно записи); у денежного – все
///    семь «×»; у названия без формата – все открыты;
/// б) правка «К↔О» пишет справочник и строку «Архива цен»; запертый коэффициент не пишется;
///    выбор формата стирает неприменимые, и строка таблицы это показывает; окно записи запирает
///    неприменимые сразу при выборе формата;
/// в) «Архив цен»: крестики по формату названия из справочника;
/// г) дерево справочника: семь служебных узлов за «Ценой», замок полный, подсказка;
/// д) отчётная иерархия: семь характеристик доступны, подсказка есть, отчёт строится по каждой;
///    сохранённый отчёт с прежним «К→М» открывается без падения – свойство пропускается;
/// е) подсказка сокращения в английском интерфейсе – английская, сокращение узнаётся и в переводе.
/// 13.10.2026 (решение пользователя): коэффициенты с количеством – у пар названий (ярлыки «Коэффициентов», тест 251); у
/// названия – три столбца «М↔П», «М↔О», «М↔Д», и проверки ниже переведены на них (у объёмного открыт только «М↔О»).
/// </summary>
[Collection("Настройки программы")]
public sealed class FactorUiTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly MeasuresShown _shown = new();   // О, Д, П – показ включён (этап 5)

    public void Dispose()
    {
        _shown.Dispose();
        _db.Dispose();
    }

    private sealed class Dialog : IDialogService
    {
        public List<string> Messages { get; } = new();
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Messages.Add(message);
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

    private sealed class State : IAppState
    {
        public State(int me) => CurrentSubjectId = me;
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public string CurrentSubjectName { get; set; } = "Я сам";
        public int? CurrentSubjectId { get; set; }
        public int? LastCounterpartyId { get; set; }
        public string LastCounterpartyName { get; set; } = string.Empty;
        public bool IncludeFutureInReports { get; set; }
        public bool ShowServiceRecords { get; set; }
        public bool AutoPrice { get; set; }
        public bool SyncWithCounterparties { get; set; }
        public bool AutoLoadMail { get; set; }
        public string WriteOffMethod { get; set; } = "ФИФО";
        public bool CompositionForSingleUnit { get; set; }
        public bool CreatePacketFields { get; set; }
        public bool RenameConflictingObjects { get; set; }
        public bool ShowWorkTime { get; set; }
        public int TreeDepth { get; set; } = 10;
        public bool UseSystemTime { get; set; } = true;
        public bool UseCustomTime { get; set; }
        public DateTime CustomNow { get; set; }
        public string CustomNowText { get; set; } = string.Empty;
    }

    private const string Catalog = "Справочник объектов";
    private const string Oil = "Масло";        // объёмный
    private const string Cash = "Наличные";    // денежный
    private const string Early = "Заранее";    // формат не известен

    private static readonly string[] All = Factors.All.Select(f => f.Column).ToArray();

    private readonly Dialog _dialog = new();

    private int Name(string name, Measure? format = null)
    {
        var id = _db.Repo.InsertReturningId(Catalog, new Dictionary<string, object?> { ["Название"] = name });
        if (format is not null)
        {
            _db.Repo.SetObjectTraitsIfUnknown(id, new ObjectTraitValues(format.Format, ObjectTraits.Unknown, ObjectTraits.Unknown));
        }

        return id;
    }

    private void Seed()
    {
        Name(Oil, Measures.Volume);
        Name(Cash, Measures.Sum);
        Name(Early);
    }

    /// <summary>Коэффициенты – в таблице «Цены и коэффициенты» (06.10.2026); price: false – «Свойства объектов» (признаки).</summary>
    private ObjectsRefViewModel OpenCatalog(bool price = true)
    {
        var vm = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, _dialog, new Shell());
        if (price)
        {
            vm = vm.CreatePriceView();
        }

        vm.Load();
        return vm;
    }

    private static DataRowView RowOf(ReferenceTableViewModel vm, string name)
        => vm.View!.Cast<DataRowView>().First(r => string.Equals(r["Название"]?.ToString(), name, StringComparison.Ordinal));

    private static Window Show(FrameworkElement view)
    {
        var window = new Window { Content = view, Width = 1400, Height = 800, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
        window.Show();
        UiThread.DoEvents();
        return window;
    }

    /// <summary>Столбцы коэффициентов таблицы – в порядке перечня.</summary>
    private static List<DataGridColumn> FactorColumns(DataGrid grid)
        => All.Select(name => grid.Columns.Single(c => Equals(c.Header, name))).ToList();

    /// <summary>Какие коэффициенты показаны крестиком в строке таблицы.</summary>
    private static string[] CrossedCells(DataGrid grid, object item)
        => FactorColumns(grid)
            .Where(c => (c.GetCellContent(item) as TextBlock)?.Text == FactorRule.Cross)
            .Select(c => (string)c.Header).ToArray();

    /// <summary>Какие коэффициенты заперты крестиком среди полей формы или окна записи.</summary>
    private static string[] CrossedFields(IEnumerable<FieldEntry> fields)
    {
        var list = fields.Where(f => Factors.IsFactor(f.Name)).ToList();
        Assert.Equal(All, list.Select(f => f.Name).ToArray());
        // Крестик и замок – всегда вместе: открытое поле крестика не несёт.
        Assert.All(list, f => Assert.Equal(f.IsReadOnly, f.Value == FactorRule.Cross));
        return list.Where(f => f.IsReadOnly).Select(f => f.Name).ToArray();
    }

    private static readonly string[] AllButVolume = { "М↔П", "М↔Д" };

    private List<double> ArchiveValues(string name, Factor factor)
        => _db.Repo.Query($"SELECT [{factor.Column}] FROM [{PriceCatalog.Archive}] WHERE [{PriceCatalog.Owner}] = ? ORDER BY [ID]",
                new object?[] { name })
            .Rows.Cast<DataRow>().Where(r => r[0] is not DBNull).Select(r => Convert.ToDouble(r[0])).ToList();

    private int ArchiveRows(string name)
        => _db.Repo.Query($"SELECT [ID] FROM [{PriceCatalog.Archive}] WHERE [{PriceCatalog.Owner}] = ?", new object?[] { name }).Rows.Count;

    private static string[] SetOf(FactorValues? v)
        => v is { } x ? Factors.All.Where(f => x[f] is not null).Select(f => f.Column).ToArray() : Array.Empty<string>();

    // ================= а) таблица, форма и окно записи =================

    [Fact]
    public void а_Таблица_Свойств_объектов_крестики_по_формату_и_одна_ширина()
        => UiThread.Run(() =>
        {
            Seed();
            var vm = OpenCatalog();
            vm.IsFormMode = false;
            var view = new ReferenceTableView { DataContext = vm };
            var window = Show(view);
            try
            {
                var grid = (DataGrid)view.FindName("Grid");
                var columns = FactorColumns(grid);

                // Столбцы коэффициентов названия сразу за «Ценой», в порядке перечня.
                var price = grid.Columns.Single(c => Equals(c.Header, PriceCatalog.Price));
                Assert.Equal(Enumerable.Range(price.DisplayIndex + 1, All.Length), columns.Select(c => c.DisplayIndex));

                // Ширины – одинаковые.
                Assert.All(columns, c => Assert.True(c.ActualWidth >= 60, (string)c.Header));
                Assert.Single(columns.Select(c => Math.Round(c.ActualWidth)).Distinct());

                // Подсказка заголовка – пара полными названиями.
                foreach (var (column, factor) in columns.Zip(Factors.All))
                {
                    var tip = column.HeaderStyle.Setters.OfType<Setter>()
                        .Last(s => s.Property == FrameworkElement.ToolTipProperty).Value as string;
                    Assert.Contains($"«{factor.A.Field} ↔ {factor.B.Field}»", tip);
                }

                // Крестики: объёмный – все, кроме «М↔О» и «К↔О»; денежный – все; без формата – ни одного.
                Assert.Equal(AllButVolume, CrossedCells(grid, RowOf(vm, Oil)));
                Assert.Equal(All, CrossedCells(grid, RowOf(vm, Cash)));
                Assert.Empty(CrossedCells(grid, RowOf(vm, Early)));
            }
            finally
            {
                window.Close();
            }

            // Окно записи: те же крестики, и они заперты.
            Assert.Equal(AllButVolume, CrossedFields(vm.BuildFields(RowOf(vm, Oil))));
            Assert.Equal(All, CrossedFields(vm.BuildFields(RowOf(vm, Cash))));
            Assert.Empty(CrossedFields(vm.BuildFields(RowOf(vm, Early))));
            Assert.Empty(CrossedFields(vm.BuildFields(null)));   // новая запись – формат не известен

            // Форма записи.
            vm.IsFormMode = true;
            vm.SelectedRow = RowOf(vm, Oil);
            Assert.Equal(AllButVolume, CrossedFields(vm.CurrentFields));
            vm.SelectedRow = RowOf(vm, Cash);
            Assert.Equal(All, CrossedFields(vm.CurrentFields));
            vm.SelectedRow = RowOf(vm, Early);
            Assert.Empty(CrossedFields(vm.CurrentFields));
        });

    // ================= б) правка =================

    [Fact]
    public void б_Правка_коэффициента_пишет_справочник_и_архив()
        => UiThread.Run(() =>
        {
            Seed();
            var vm = OpenCatalog();
            vm.IsFormMode = true;
            vm.SelectedRow = RowOf(vm, Oil);

            // Применимый: пишется в справочник и строкой «Архива цен».
            vm.CommitFieldEdit(RowOf(vm, Oil), Factors.MassVolume.Column, 0.25d.ToString(CultureInfo.CurrentCulture));
            Assert.Empty(_dialog.Messages);
            Assert.Equal(0.25d, _db.Repo.FactorsOfName(Oil)!.Value[Factors.MassVolume]!.Value, 9);
            Assert.Equal(new[] { 0.25d }, ArchiveValues(Oil, Factors.MassVolume));
            Assert.Equal(0.25d, Convert.ToDouble(RowOf(vm, Oil)[Factors.MassVolume.Column]), 9);

            // Неприменимый заперт: значение не пишется никуда.
            vm.CommitFieldEdit(RowOf(vm, Oil), Factors.MassArea.Column, "3");
            Assert.Equal(new[] { "М↔О" }, SetOf(_db.Repo.FactorsOfName(Oil)));
            Assert.Equal(1, ArchiveRows(Oil));

            // Окно записи с крестиками сохраняется: крестик – не значение.
            var fields = vm.BuildFields(RowOf(vm, Oil));
            fields.First(f => f.Name == Factors.MassVolume.Column).Value = "2";
            Assert.True(vm.SaveRecord(RowOf(vm, Oil), fields), string.Join(" | ", _dialog.Messages));
            Assert.Equal(new[] { "М↔О" }, SetOf(_db.Repo.FactorsOfName(Oil)));
            Assert.Equal(new[] { 0.25d, 2d }, ArchiveValues(Oil, Factors.MassVolume));
        });

    [Fact]
    public void б_Выбор_формата_стирает_неприменимые_и_таблица_это_показывает()
        => UiThread.Run(() =>
        {
            Name(Early);
            Name("Заранее 2");
            foreach (var name in new[] { Early, "Заранее 2" })
            {
                foreach (var f in Factors.All)
                {
                    Assert.True(_db.Repo.SetNameFactor(name, f, f.Index + 1d));
                }
            }

            // ФОРМАТ ВЫБИРАЕТСЯ В «СВОЙСТВАХ ОБЪЕКТОВ», КОЭФФИЦИЕНТЫ – В «ЦЕНЕ И КОЭФФИЦИЕНТАХ» (06.10.2026): выбранный
            // формат при записи стирает неприменимые, и таблица цены показывает на их месте крестики.
            var vm = OpenCatalog(price: false);
            var price = OpenCatalog();

            // ОКНО ЗАПИСИ «Свойств объектов»: коэффициентов в нём нет, формат выбирается.
            var fields = vm.BuildFields(RowOf(vm, Early));
            Assert.DoesNotContain(fields, f => Factors.IsFactor(f.Name));
            var traits = ObjectTraitFields.Of(fields)!;
            traits.Format.IconValue = Measures.Length.Format;

            Assert.True(vm.SaveRecord(RowOf(vm, Early), fields), string.Join(" | ", _dialog.Messages));
            Assert.Equal(new[] { "М↔Д" }, SetOf(_db.Repo.FactorsOfName(Early)));
            price.Load();
            var row = RowOf(price, Early);
            Assert.Equal(Measures.Length.Code, Convert.ToInt32(row[ObjectsRefViewModel.TraitType]));
            Assert.All(new[] { "М↔П", "М↔О" }, c => Assert.True(row[c] is DBNull, c));
            Assert.Equal(3d, Convert.ToDouble(row[Factors.MassLength.Column]), 9);
            Assert.Equal(new[] { "М↔П", "М↔О" }, CrossedFields(price.BuildFields(row)));

            // ФОРМА ЗАПИСИ: выбор формата пишется сразу; неприменимые стираются (правка справочника и
            // строка архива), и строка перечитывается – под крестиками не остаётся прежних чисел.
            vm.IsFormMode = true;
            vm.SelectedRow = null;   // окно записи выше перестроило форму под свою запись
            vm.SelectedRow = RowOf(vm, "Заранее 2");
            var before = ArchiveRows("Заранее 2");
            // (13.10.2026: у весового применимы все три коэффициента названия – берём площадной формат.)
            ObjectTraitFields.Of(vm.CurrentFields)!.Format.IconValue = Measures.Area.Format;
            UiThread.DoEvents();

            Assert.Equal(new[] { "М↔П" }, SetOf(_db.Repo.FactorsOfName("Заранее 2")));
            Assert.Equal(before + 1, ArchiveRows("Заранее 2"));
            price.Load();
            row = RowOf(price, "Заранее 2");
            Assert.All(new[] { "М↔О", "М↔Д" }, c => Assert.True(row[c] is DBNull, c));
            price.IsFormMode = true;
            price.SelectedRow = row;
            Assert.Equal(new[] { "М↔О", "М↔Д" }, CrossedFields(price.CurrentFields));
        });

    // ================= в) «Архив цен» =================

    [Fact]
    public void в_Архив_цен_крестики_по_формату_названия()
        => UiThread.Run(() =>
        {
            Seed();
            Assert.True(_db.Repo.SetNameFactor(Oil, Factors.MassVolume, 0.9d));
            Assert.True(_db.Repo.SetNameFactor(Early, Factors.MassArea, 2d));
            _db.Repo.ArchivePrice(Cash, 1m, FactorValues.Empty, null);

            var archive = PriceArchiveViewModel.Create(_db.Repo, _dialog, new Shell(), 1);
            archive.Load();
            archive.IsFormMode = false;
            var view = new ReferenceTableView { DataContext = archive };
            var window = Show(view);
            try
            {
                var grid = (DataGrid)view.FindName("Grid");
                Assert.Equal(AllButVolume, CrossedCells(grid, RowOf(archive, Oil)));
                Assert.Equal(All, CrossedCells(grid, RowOf(archive, Cash)));
                Assert.Empty(CrossedCells(grid, RowOf(archive, Early)));
                Assert.Single(FactorColumns(grid).Select(c => Math.Round(c.ActualWidth)).Distinct());
            }
            finally
            {
                window.Close();
            }

            // Форма записи архива: крестики заперты, применимый правится.
            archive.IsFormMode = true;
            archive.SelectedRow = RowOf(archive, Oil);
            Assert.Equal(AllButVolume, CrossedFields(archive.CurrentFields));

            archive.CommitFieldEdit(RowOf(archive, Oil), Factors.MassVolume.Column, "4");
            Assert.Empty(_dialog.Messages);
            Assert.Equal(new[] { 4d }, ArchiveValues(Oil, Factors.MassVolume));   // правка строки архива – на месте
            archive.CommitFieldEdit(RowOf(archive, Oil), Factors.MassLength.Column, "5");
            Assert.Empty(ArchiveValues(Oil, Factors.MassLength));
        });

    // ================= г) дерево справочника =================

    private static IEnumerable<ObjectHistoryNode> Flatten(ObjectHistoryNode node)
        => new[] { node }.Concat(node.Children.SelectMany(Flatten));

    private static string? Tip(string name, string? mode = null)
        => new TraitTooltipConverter().Convert(name, typeof(string), mode, CultureInfo.CurrentCulture) as string;

    private const string Meaning = "сколько единиц другого измерителя пары приходится на единицу собственного измерителя объекта";

    [Fact]
    public void г_Дерево_справочника_служебные_узлы_коэффициентов_с_замком_и_подсказкой()
        => UiThread.Run(() =>
        {
            Seed();
            var vm = new ReferenceNavViewModel(_db.Repo, _dialog, new Shell(), Catalog, Catalog, () => null!)
            {
                OpensAsPage = true
            };
            vm.Load();

            var nodes = vm.Roots[0].Children.ToList();
            var name = nodes.Single(n => n.Name == "Название");
            Assert.Equal(PriceCatalog.Price, name.Children[0].Name);
            Assert.DoesNotContain(nodes, n => n.Name == PriceCatalog.Price);
            var currency = nodes.FindIndex(n => n.Name == "Валюта");
            Assert.True(currency >= 0);

            // Коэффициенты остаются в корне после валюты; цена с 02.12.2026 под названием.
            var factors = nodes.Skip(currency + 1).Take(All.Length).ToArray();
            Assert.Equal(All, factors.Select(n => n.Name).ToArray());

            foreach (var (node, factor) in factors.Zip(Factors.All))
            {
                Assert.Empty(node.Children);
                Assert.True(node.NavHidden, node.Name);          // в операциях не показывается – глаз закрыт

                vm.Selected = node;
                Assert.False(vm.CanEditSelectedField, node.Name);   // замок полный
                Assert.False(vm.CanRenameSelectedField, node.Name);
                Assert.False(vm.CanDeleteSelectedField, node.Name);
                Assert.False(vm.CanAddBranch, node.Name);           // зависимой ветви не завести

                Assert.Matches($"^{System.Text.RegularExpressions.Regex.Escape(factor.Column)}: коэффициент перевода .+ в .+ и обратно$", Tip(node.Name));   // образец пользователя, 09.10.2026
            }
        });

    // ================= д) отчётная иерархия =================

    [Fact]
    public void д_Отчётная_иерархия_характеристики_коэффициентов_и_прежний_отчёт_не_падает()
        => UiThread.Run(() =>
        {
            Seed();
            var moment = DateTime.Now.AddMinutes(-5);
            moment = new DateTime(moment.Year, moment.Month, moment.Day, moment.Hour, moment.Minute, moment.Second);
            // 13.10.2026: коэффициенты с количеством – у пар; у весового названия применимы все три коэффициента названия.
            var sand = Name("Песок");
            _db.Repo.AddObjectsWithMerge(_db.Me, null, moment, new[] { new ObjectAddData(sand, moment, null, 5d, null) },
                Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
            foreach (var f in Factors.Of(Measures.Mass))
            {
                Assert.True(_db.Repo.SetNameFactor("Песок", f, 0.5d + f.Index));
            }

            var shell = new Shell();
            var setup = new BalanceReportSetupViewModel(_db.Repo, new State(_db.Me), _dialog, shell);

            // Сохранённый отчёт прежней сборки: «К→М», «М→К» и К-коэффициентов названия (с 13.10.2026 – у пар) больше нет –
            // свойства названы недостающими.
            var saved = new SavedReport
            {
                Name = "Прежний",
                Hierarchy =
                {
                    new SavedChar { Category = "Объект", Name = "Название" },
                    new SavedChar { Category = "Объект", Name = "К→М" },
                    new SavedChar { Category = "Объект", Name = "К↔О" },
                    new SavedChar { Category = "Объект", Name = Factors.MassVolume.Column },
                },
                ColumnHierarchy = { new SavedChar { Category = "Объект", Name = "М→К" } },
            };
            Assert.Equal(new[] { "К→М", "К↔О", "М→К" }, setup.MissingCharacteristics(saved).ToArray());

            // Все коэффициенты названия – среди доступных характеристик объекта, с подсказкой.
            foreach (var f in Factors.All)
            {
                Assert.Contains(setup.Available, c => c.Category == "Объект" && c.Name == f.Column);
                Assert.Matches($"^{System.Text.RegularExpressions.Regex.Escape(f.Column)}: коэффициент перевода .+ в .+ и обратно$", Tip(f.Column));
            }

            // Открытие такого отчёта не падает: неизвестное свойство пропускается.
            setup.LoadFrom(saved);
            setup.OnOpened();
            Assert.DoesNotContain(setup.Chosen.Concat(setup.ColumnChosen), c => c.Name is "К→М" or "М→К" or "К↔О");
            Assert.Contains(setup.Chosen, c => c.Name == Factors.MassVolume.Column);

            // Каждый коэффициент работает уровнем отчёта: применимый показан числом в два знака.
            foreach (var f in Factors.All)
            {
                var report = new BalanceReportViewModel(_db.Repo, shell, _dialog,
                    new BalanceReportParams(new List<int>(), null, AppClock.Now,
                        UseQty: true, UseMass: true, UseSum: false,
                        UseOpening: false, UseTurnover: false, UseClosing: true,
                        TurnoverNet: true, ShowIncome: true, ShowExpense: true,
                        new[] { new CharacteristicKey("Объект", f.Column) },
                        UseFactors: false, FactorAtPeriodEnd: false, FilterPlanned: null));
                Assert.NotEmpty(report.Rows);
                if (f.Involves(Measures.Mass))
                {
                    var shown = (0.5d + f.Index).ToString("0.00", CultureInfo.CurrentCulture);
                    Assert.Contains(report.Rows, r => r.Label == shown);
                }
            }
        });

    // ================= е) английский интерфейс =================

    private static void SetLanguage(string code)
        // Напрямую в поле: Lang.Set записал бы язык в настройки пользователя.
        => typeof(Lang).GetField("_code", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, code);

    private static bool HasCyrillic(string? text) => text is not null && text.Any(ch => ch is >= 'А' and <= 'я' or 'ё' or 'Ё');

    [Fact]
    public void е_Подсказка_сокращения_в_английском_интерфейсе_английская()
        => UiThread.Run(() =>
        {
            // По-русски – по образцу пользователя (09.10.2026); у не-сокращения подсказки нет.
            Assert.Equal("К↔О: коэффициент перевода количества в объём и обратно", Tip("К↔О"));
            Assert.Equal("К↔М: коэффициент перевода количества в массу и обратно", Tip("К↔М"));
            Assert.Equal("М↔Д: коэффициент перевода массы в длину и обратно", Tip("М↔Д"));
            Assert.Equal(Tip("К↔О"), Tip("К↔О", "long"));
            Assert.Null(Tip("К→М"));
            Assert.Null(Tip("Название"));

            // 13.10.2026: коэффициенты названия – М↔П, М↔О, М↔Д; с количеством – у пар (и «К↔К»), подсказки – у тех и других.
            var factors = Factors.All.Concat(Factors.Pairs).ToArray();
            var english = new[] { "M↔A", "M↔Vl", "M↔L", "Q↔M", "Q↔A", "Q↔Vl", "Q↔L", "Q↔Q" };
            SetLanguage("en");
            try
            {
                Assert.Equal(english, factors.Select(f => Lang.T(f.Column)).ToArray());
                Assert.Equal("Q↔Vl: factor converting quantity to volume and back",
                    Tip("К↔О"));

                foreach (var (f, shown) in factors.Zip(english))
                {
                    // Сокращение узнаётся и в переводе; подсказка – без русских слов.
                    Assert.Equal(Tip(f.Column), Tip(shown));
                    Assert.Equal(Tip(f.Column), Tip(shown, "long"));
                    Assert.False(HasCyrillic(Tip(shown)), Tip(shown));
                    Assert.Same(f, TraitTooltipConverter.FactorOf(shown));

                    // Подсказка заголовка столбца в «Свойствах объектов».
                    var header = Lang.F("Служебное свойство: коэффициент перевода «{0}» – сколько единиц другого измерителя пары приходится на единицу собственного измерителя объекта",
                        TraitTooltipConverter.FactorTitle(f));
                    Assert.False(HasCyrillic(header), header);
                }

                Assert.Equal("volumetric", Lang.T(Measures.Volume.Word));
                Assert.Equal("piece", Lang.T(Measures.Qty.Word));

                // Сообщения приёма по документу (первая волна) переведены вместе с подстановками.
                foreach (var template in new[]
                {
                    "«{0}» прислан как {1} объект, а у вас он {2}. Чтобы перевести величину, укажите у него в «Свойствах объектов» коэффициент «{3}» (сколько единиц поля «{4}» приходится на единицу поля «{5}») и оформите получение снова.",
                    "«{0}»: в извещении это {1} объект, а у вас – {2}; перевод между этими измерителями не предусмотрен. Примите объект под другим названием («Параметры системы» либо индивидуальные настройки контрагента).",
                    "«{0}»: в извещении это {1} объект, а у вас – {2}; денежный объект в другой измеритель не переводится. Примите объект под другим названием («Параметры системы» либо индивидуальные настройки контрагента).",
                })
                {
                    var text = Lang.F(template, "X", Lang.T(Measures.Volume.Word), Lang.T(Measures.Qty.Word), "Q↔Vl", "F1", "F2");
                    Assert.False(HasCyrillic(text), text);
                }
            }
            finally
            {
                SetLanguage("ru");
            }
        });
}
