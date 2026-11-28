using System.Globalization;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Microsoft.Extensions.Options;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 155 (решения пользователя, 05.10.2026). Числовые поля «Свойств» и пользовательские измерители
/// отчёта «Остатки и обороты»:
/// а) числовое поле заводится второй кнопкой дерева только в зависимой ветви (на верхнем уровне –
///    отказ с пояснением), хранится столбцом DOUBLE таблицы допсправочника, помечено звёздочкой;
/// б) ввод – число (запятая или точка), до 4 знаков, минус допускается; ошибка – отказ с пометкой поля;
/// в) в окнах действий числового поля нет;
/// г) отчёт: значение поля у названия × собственная величина объекта («Сахар» 2 кг × 4000 = 8000,
///    «Яблоко» 3 шт. × 50 = 150, всего 8150); остатки на начало и конец, обороты прихода и расхода;
///    нет значения у названия – «?»; сохранённый отчёт несёт список, прежний – без него.
/// </summary>
[Collection("Настройки программы")]
public sealed class NumericFieldTests : IDisposable
{
    private const string Objects = "Справочник объектов";

    [Theory]
    [InlineData("Фаза (приход)", false)]
    [InlineData("Фаза (приход)", true)]
    [InlineData("Фаза (расход)", false)]
    [InlineData("Фаза (расход)", true)]
    [InlineData("Операции", false)]
    [InlineData("Операции", true)]
    public void Фазы_и_операции_не_допускают_числовых_ветвей(string section, bool nested)
        => UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var properties = host.Main.Nodes.OfType<SettingsViewModel>().Single().Properties;
            properties.Load();
            var nav = properties.Sections.Single(n => n.RootCaption == section);
            properties.Select(nav.Roots.Single());
            nav.AddBranchCommand.Execute(null);
            Assert.True(nav.IsEditingName);
            nav.Selected!.EditingName = "Тестовое текстовое поле";
            nav.CommitEditByKeyboard();
            nav.SaveCommand.Execute(null);
            properties.Select(Find(nav.Roots, "Тестовое текстовое поле"));
            if (nested)
            {
                nav.AddBranchCommand.Execute(null);
                Assert.True(nav.IsEditingName);
                nav.Selected!.EditingName = "Текстовая ветвь";
                nav.CommitEditByKeyboard();
                nav.SaveCommand.Execute(null);
                properties.Select(Find(nav.Roots, "Текстовая ветвь"));
            }
            Assert.True(nav.CanAddBranch);
            var before = nav.Selected!.Children.Count;
            Assert.False(nav.CanAddNumericBranch);
            nav.AddNumericBranchCommand.Execute(null);
            Assert.False(nav.IsEditingName);
            Assert.Equal(before, nav.Selected!.Children.Count);
            Assert.False(nav.HasPendingChanges);
            Assert.Contains(host.Dialog.Messages, message => message.Contains("числов", StringComparison.OrdinalIgnoreCase));
        });

    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public NumericFieldTests(ITestOutputHelper output)
    {
        _out = output;
        AppClock.UseSystemTime = true;
    }

    public void Dispose() => _db.Dispose();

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

    private static ObjectHistoryNode? Find(IEnumerable<ObjectHistoryNode> nodes, string name)
    {
        foreach (var n in nodes)
        {
            if (n.Name == name)
            {
                return n;
            }

            if (Find(n.Children, name) is { } hit)
            {
                return hit;
            }
        }

        return null;
    }

    private int CatalogRef(string name)
        => _db.Repo.FindId(Objects, "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId(Objects, new Dictionary<string, object?> { ["Название"] = name });

    private void Run(string sql, params object?[] args)
    {
        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        using var cmd = new OleDbCommand(sql, conn);
        foreach (var a in args)
        {
            cmd.Parameters.AddWithValue("?", a ?? DBNull.Value);
        }

        cmd.ExecuteNonQuery();
    }

    /// <summary>«Калории» под «Названием» – как заводит дерево (допсправочник и столбец DOUBLE).</summary>
    private string Calories(params (string Name, double? Value)[] values)
    {
        var link = _db.Repo.CreateExtraReference(Objects, "Название");
        _db.Repo.AddNumericColumn(link.TableName, "Калории");
        foreach (var (name, value) in values)
        {
            Run($"INSERT INTO [{link.TableName}] ([Название], [Калории]) VALUES (?, ?)", name, value);
        }

        return link.TableName;
    }

    // ================= а) только в зависимой ветви, DOUBLE, звёздочка =================

    [Fact]
    public void а_Числовое_поле_только_в_зависимой_ветви()
        => UiThread.Run(() =>
        {
            var dialog = new Dialog();
            var vm = new ReferenceNavViewModel(_db.Repo, dialog, new Shell(), Objects, Objects, () => null!)
            {
                OpensAsPage = true
            };
            vm.Load();

            // Верхний уровень (корень «Свойства») – отказ, ветви нет.
            var before = vm.Roots[0].Children.Count;
            vm.Selected = vm.Roots[0];
            vm.AddNumericBranchCommand.Execute(null);
            Assert.Contains(ReferenceNavViewModel.NumericTopLevelMessage, dialog.Messages);
            Assert.False(vm.IsEditingName);
            Assert.Equal(before, vm.Roots[0].Children.Count);
            Assert.Throws<InvalidOperationException>(() => _db.Repo.AddNumericColumn(Objects, "Калории"));

            // Под «Названием» – можно.
            vm.Selected = Find(vm.Roots, "Название");
            vm.AddNumericBranchCommand.Execute(null);
            Assert.True(vm.IsEditingName, "ввод имени числового поля не открылся");
            vm.Selected!.EditingName = "Калории";
            vm.CommitEditByKeyboard();
            vm.SaveCommand.Execute(null);

            var link = _db.Repo.FindExtraReference(Objects, "Название");
            Assert.NotNull(link);
            Assert.Contains("Калории", _db.Repo.GetNumericColumnNames(link!.TableName));

            // Перечитанное дерево помечает поле звёздочкой; ветви под ним не заводится.
            vm.Load();
            var node = Find(vm.Roots, "Калории")!;
            Assert.True(node.NavNumeric);
            Assert.Equal("Калории*", node.NavCaption);
            vm.Selected = node;
            Assert.False(vm.CanAddBranch);

            // Обычное текстовое поле рядом – без звёздочки.
            Assert.Equal("Название", Find(vm.Roots, "Название")!.NavCaption);
        });

    // ================= б) проверка ввода =================

    [Theory]
    [InlineData("4000", true)]
    [InlineData("12,5", true)]
    [InlineData("12.5", true)]
    [InlineData("-0,1234", true)]
    [InlineData("", true)]
    [InlineData("1,23456", false)]
    [InlineData("абв", false)]
    [InlineData("1,2,3", false)]
    public void б_Правило_ввода(string text, bool ok)
        => Assert.Equal(ok, NumericField.Validate(text) is null);

    [Fact]
    public void б_Запись_числового_поля_в_таблице_свойств()
        => UiThread.Run(() =>
        {
            CatalogRef("Сахар");
            var table = Calories();
            var dialog = new Dialog();
            var vm = ReferenceTableViewModel.ForExtra("Допсправочник: Название",
                new ReferenceTableOptions { TableName = table, IdColumn = "ID", UniqueColumn = "Название" },
                _db.Repo, dialog, new Shell(), 2);
            vm.Load();
            Assert.True(vm.IsNumericField("Калории"));
            Assert.False(vm.IsNumericField("Название"));
            Assert.True(vm.HasNumericFields);

            var fields = vm.BuildFields(null);
            fields.First(f => f.Name == "Название").Value = "Сахар";
            var cal = fields.First(f => f.Name == "Калории");
            cal.Value = "1,23456";
            Assert.False(vm.SaveRecord(null, fields));
            Assert.True(cal.Invalid);
            Assert.Contains(NumericField.BadNumber, dialog.Messages);

            cal.Value = "-5.5";
            Assert.True(vm.SaveRecord(null, fields));
            var stored = _db.Repo.Query($"SELECT [Калории] FROM [{table}]", Array.Empty<object?>()).Rows[0][0];
            Assert.Equal(-5.5d, Convert.ToDouble(stored));
        });

    // ================= в) в окнах действий его нет =================

    [Fact]
    public void в_В_окнах_действий_числового_поля_нет()
    {
        CatalogRef("Сахар");
        Calories(("Сахар", 4000d));

        var fields = new ObjectCatalogFields(_db.Repo, new Dialog());
        Assert.DoesNotContain("Калории", fields.PropertyColumns());
        Assert.Null(fields.Lookup("Сахар")!.GetValueOrDefault("Калории"));

        var catalog = new ObjectsRefViewModel(Options.Create(_db.DbOptions), _db.Repo, new Dialog(), new Shell());
        catalog.Load();
        Assert.DoesNotContain("Калории", catalog.ValueColumns(forOperations: true));
        Assert.DoesNotContain(catalog.BuildFields(null, forOperations: true), f => f.Name == "Калории");
    }

    // ================= г) отчёт =================

    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);

    private int Add(string name, DateTime at, Measure measure, decimal value)
    {
        _db.Repo.AddObjectsWithMerge(_db.Me, null, at,
            new[] { new ObjectAddData(CatalogRef(name), at, null, null, null, 0d, Values: Amounts.Single(measure, value)) },
            NoValues, NoValues);
        return _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
               ?? throw new InvalidOperationException($"объекта «{name}» нет");
    }

    private BalanceReportViewModel Report(IReadOnlyList<CharacteristicKey> level)
        => new(_db.Repo, new Shell(), new Dialog(),
            new BalanceReportParams(new List<int>(), new DateTime(2026, 1, 10), new DateTime(2026, 3, 1),
                UseQty: true, UseMass: true, UseSum: false,
                UseOpening: true, UseTurnover: true, UseClosing: true,
                TurnoverNet: false, ShowIncome: true, ShowExpense: true,
                level,
                UseFactors: false, FilterPlanned: null,
                UserMeasures: _db.Repo.GetObjectNumericFields()));

    private string Text(BalanceReportViewModel report, string label, string key)
    {
        var row = report.Rows.FirstOrDefault(r => r.Label == label);
        Assert.True(row is not null, $"в отчёте нет строки «{label}»");
        var text = row!.Cells.TryGetValue(key, out var v) ? v.Trim() : string.Empty;
        _out.WriteLine($"{label}: {key} = «{text}»");
        return text;
    }

    private double Cell(BalanceReportViewModel report, string label, string key)
    {
        var text = Text(report, label, key);
        return text.Length == 0
            ? 0d
            : double.Parse(text.Replace(" ", string.Empty).Replace(" ", string.Empty), CultureInfo.CurrentCulture);
    }

    [Fact]
    public void г_Отчёт_считает_пользовательский_измеритель()
        => UiThread.Run(() =>
        {
            CatalogRef("Сахар");
            CatalogRef("Яблоко");
            CatalogRef("Груша");
            Calories(("Сахар", 4000d), ("Яблоко", 50d));

            var fieldsOfObjects = _db.Repo.GetObjectNumericFields();
            Assert.Single(fieldsOfObjects);
            Assert.Equal(new CharacteristicKey("Объект: Название", "Калории"), fieldsOfObjects[0]);

            // Сахар – до периода (остаток на начало), яблоко – пришло и ушло внутри периода.
            Add("Сахар", _t0.AddDays(1), Measures.Mass, 2m);
            var apple = Add("Яблоко", _t0.AddDays(15), Measures.Qty, 3m);
            Add("Яблоко", _t0.AddDays(16), Measures.Qty, 3m);   // авто-соединение: 6 шт.
            _db.Repo.DeleteObjectParts(new[] { new MergePartInput(
                    _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef("Яблоко"), allowNegative: true)!.Value,
                    false, 3, null, null) },
                _t0.AddDays(20), _t0.AddDays(20), null, NoValues, NoValues);
            _ = apple;

            var key = AL.Data.ReportMeasure.UserKey(0);
            var byName = Report(new[] { new CharacteristicKey("Объект", "Название") });
            Assert.Equal(8000d, Cell(byName, "Сахар", "open_" + key));
            Assert.Equal(8000d, Cell(byName, "Сахар", "close_" + key));
            Assert.Equal(0d, Cell(byName, "Сахар", "turnin_" + key));
            Assert.Equal(300d, Cell(byName, "Яблоко", "turnin_" + key));    // 6 шт. × 50
            Assert.Equal(150d, Math.Abs(Cell(byName, "Яблоко", "turnout_" + key)));   // ушло 3 шт.
            Assert.Equal(150d, Cell(byName, "Яблоко", "close_" + key));     // осталось 3 шт.

            // Итог по субъекту: 8000 + 150.
            var bySubject = Report(new[] { new CharacteristicKey("Субъект", "Имя") });
            Assert.Equal(8150d, Cell(bySubject, "Я сам", "close_" + key));

            // Нет значения у названия – «?».
            Add("Груша", _t0.AddDays(12), Measures.Qty, 2m);
            var withPear = Report(new[] { new CharacteristicKey("Объект", "Название") });
            Assert.Contains("?", Text(withPear, "Груша", "close_" + key));
        });

    [Fact]
    public void г_Сохранённый_отчёт_несёт_пользовательские_измерители()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new SavedReport
        {
            UserMeasures = new List<SavedUserMeasure> { new() { Category = "Объект: Название", Name = "Калории" } }
        });
        var back = System.Text.Json.JsonSerializer.Deserialize<SavedReport>(json)!;
        Assert.Single(back.UserMeasures);
        Assert.Equal("Калории", back.UserMeasures[0].Name);

        var old = System.Text.Json.JsonSerializer.Deserialize<SavedReport>("{\"UseQuantity\":true}")!;
        Assert.Empty(old.UserMeasures);
    }
}
