using AL.Data;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 199 (решения пользователя, 09.10.2026): пользовательский измеритель – число у каждого объекта (таблица
/// «Пользовательские измерители»). Новый объект без источника – значение поля у названия × величина; дальше число идёт
/// по операциям, как масса: остаток после изъятия части – в доле, смешивание – сумма под новым названием, авто-соединение –
/// сумма; переименование поля переносит ключ, удаление – снимает строки.
/// </summary>
public sealed class UserMeasureObjectsTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;
    private readonly string _table;
    private const string Objects = "Справочник объектов";

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private static readonly DateTime M = new(2026, 1, 1, 10, 0, 0);

    public UserMeasureObjectsTests(ITestOutputHelper output)
    {
        _out = output;
        // «Калории» под «Названием» – как заводит дерево: у сахара 4000 на килограмм.
        var link = _db.Repo.CreateExtraReference(Objects, "Название");
        _db.Repo.AddNumericColumn(link.TableName, "Калории");
        _table = link.TableName;
        Run($"INSERT INTO [{_table}] ([Название], [Калории]) VALUES (?, ?)", "Сахар", 4000d);
    }

    public void Dispose() => _db.Dispose();

    private void Run(string sql, params object?[] args)
    {
        using var conn = new System.Data.OleDb.OleDbConnection(_db.ConnectionString);
        conn.Open();
        using var cmd = new OleDbCommand(sql, conn);
        foreach (var a in args)
        {
            cmd.Parameters.AddWithValue("?", a ?? DBNull.Value);
        }

        cmd.ExecuteNonQuery();
    }

    private string Key => UserMeasureLog.KeyOf(_table, "Калории");

    private int Ref(string name)
        => _db.Repo.FindId(Objects, "Название", name) is { } f
            ? Convert.ToInt32(f)
            : _db.Repo.InsertReturningId(Objects, new Dictionary<string, object?> { ["Название"] = name });

    private void AddMass(string name, double mass, DateTime at)
        => _db.Repo.AddObjectsWithMerge(_db.Me, null, at, new[] { new ObjectAddData(Ref(name), at, null, mass, null) }, NoValues, NoValues);

    private MergeObjectInfo One(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == name);

    private double Calories(string name) => _db.Repo.GetUserMeasureValues(new[] { One(name).Id })[One(name).Id][Key];

    private int StoredRows()
        => Convert.ToInt32(_db.Repo.Query($"SELECT COUNT(*) FROM [{UserMeasureLog.Table}]", Array.Empty<object?>()).Rows[0][0]);

    [Fact]
    public void а_Число_идёт_по_операциям_как_масса()
    {
        AddMass("Сахар", 2d, M);
        Assert.Equal(8000d, Calories("Сахар"));   // 4000 × 2 кг
        Assert.True(StoredRows() >= 1);

        // Потреблено 0,5 кг – остаток 1,5 кг несёт 6000.
        _db.Repo.ConsumeObjects(_db.Me, new[] { new MergePartInput(One("Сахар").Id, false, null, 0.5d, null) },
            M.AddHours(1), M.AddHours(1), null, NoValues, NoValues);
        Assert.Equal(6000d, Calories("Сахар"), 4);

        // Смешали с мукой (у неё калорий не указано) – «Тесто» несёт сумму, 6000, хотя у его названия поля нет.
        AddMass("Мука", 1d, M.AddHours(2));
        Ref("Тесто");
        var at = M.AddHours(3);
        _db.Repo.MergeObjectParts(new[] { One("Сахар").Id, One("Мука").Id }.Select(i => new MergePartInput(i, true, null, null, null)).ToList(),
            at, at, "Тесто", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues, mix: true, newMass: 2.5d);
        Assert.Equal(6000d, Calories("Тесто"), 4);

        // Ещё сахар 1 кг – авто-соединяется с тёзкой? Тёзки нет (весь ушёл в тесто): 4000 по названию.
        AddMass("Сахар", 1d, M.AddHours(4));
        Assert.Equal(4000d, Calories("Сахар"), 4);
        // И ещё 1 кг – авто-соединение: сумма 8000.
        AddMass("Сахар", 1d, M.AddHours(5));
        Assert.Equal(8000d, Calories("Сахар"), 4);
    }

    [Fact]
    public void б_Объект_без_строки_считается_по_названию()
    {
        AddMass("Сахар", 2d, M);
        Run($"DELETE FROM [{UserMeasureLog.Table}]");
        Assert.Equal(8000d, Calories("Сахар"));
    }

    [Fact]
    public void в_Переименование_и_удаление_поля()
    {
        AddMass("Сахар", 2d, M);
        var options = new ReferenceTableOptions { TableName = _table, IdColumn = "ID", UniqueColumn = "Название" };
        _db.Repo.RenameColumn(options, "Калории", "Ккал");
        var keys = _db.Repo.Query($"SELECT DISTINCT [Поле] FROM [{UserMeasureLog.Table}]", Array.Empty<object?>())
            .Rows.Cast<System.Data.DataRow>().Select(r => r[0]?.ToString()).ToList();
        _out.WriteLine(string.Join(", ", keys));
        Assert.Equal(new[] { UserMeasureLog.KeyOf(_table, "Ккал") }, keys);

        _db.Repo.DropColumn(options, "Ккал");
        Assert.Equal(0, StoredRows());
    }
    [Fact]
    public void г_Остатки_и_обороты_по_записанному_и_в_единице()
        => UiThread.Run(() =>
        {
            AddMass("Сахар", 2d, M);
            _db.Repo.ConsumeObjects(_db.Me, new[] { new MergePartInput(One("Сахар").Id, false, null, 0.5d, null) },
                M.AddHours(1), M.AddHours(1), null, NoValues, NoValues);
            // Значение у названия поменяли – у объекта число прежнее (записано при появлении и перенесено).
            Run($"UPDATE [{_table}] SET [Калории] = 1 WHERE [Название] = 'Сахар'");

            var m = Measures.UserOf(Key);
            Assert.Contains(_db.Repo.GetUserMeasures(), x => x == m);
            Assert.Contains(_db.Repo.GetMeasureUnits(), u => u.Measure == m && u.IsBase && u.Name == "Калории");
            var kilo = _db.Repo.AddMeasureUnit(m, Key, "тысяча", 1000d);
            var unit = _db.Repo.GetMeasureUnits().Single(u => u.Id == kilo);

            BalanceReportViewModel Report(AL.Data.MeasureUnit? u) => new(_db.Repo, new MainHost.ShellStub(), new MainHost.DialogStub(),
                new BalanceReportParams(new List<int>(), M.AddDays(-1), M.AddDays(1),
                    UseQty: false, UseMass: false, UseSum: false,
                    UseOpening: false, UseTurnover: false, UseClosing: true,
                    TurnoverNet: true, ShowIncome: true, ShowExpense: true,
                    new List<CharacteristicKey> { new("Объект", "Название") },
                    UseFactors: false, FilterPlanned: null,
                    UserMeasures: _db.Repo.GetObjectNumericFields(), UserUnits: new[] { u }));

            var plain = Report(null).Rows.Single(r => r.Label.Trim() == "Сахар").Cells;
            _out.WriteLine(string.Join(" ", plain.Select(c => $"{c.Key}={c.Value}")));
            Assert.Equal("6000", string.Concat(plain["close_um0"].Where(ch => !char.IsWhiteSpace(ch))));
            var inKilo = Report(unit);
            Assert.Equal("6", inKilo.Rows.Single(r => r.Label.Trim() == "Сахар").Cells["close_um0"].Trim());
            Assert.Contains(inKilo.Columns, c => c.FieldCaption == "Калории" && c.UnitLine == "тысяча");
        });
    [Fact]
    public void е_Ярлыки_полей_обновляются_в_сохранённом_окне()
    {
        UiThread.Run(() =>
        {
            var panel = new AL.Views.MeasureUnitsPanel(_db.Repo, new MainHost.ShellStub(), new MainHost.DialogStub());
            var tabs = (System.Windows.Controls.TabControl)panel.FindName("MeasureTabs");
            System.Windows.Controls.TabItem Tab(string name)
                => tabs.Items.OfType<System.Windows.Controls.TabItem>().Single(t => t.Header?.ToString() == name);
            var selected = Tab("Калории");
            tabs.SelectedItem = selected;

            _db.Repo.AddNumericColumn(_table, "Энергия");
            panel.Refresh();
            var energy = Tab("Энергия");
            Assert.Same(selected, tabs.SelectedItem);
            tabs.SelectedItem = energy;
            var grid = (System.Windows.Controls.DataGrid)panel.FindName("UnitsGrid");
            Assert.Contains(grid.Items.OfType<AL.Views.MeasureUnitsPanel.UnitRow>(), r => r.IsBase && r.Unit.Name == "Энергия");

            var options = new ReferenceTableOptions { TableName = _table, IdColumn = "ID", UniqueColumn = "Название" };
            _db.Repo.RenameColumn(options, "Энергия", "Джоули");
            panel.Refresh();
            Assert.DoesNotContain(tabs.Items.OfType<System.Windows.Controls.TabItem>(), t => t.Header?.ToString() == "Энергия");
            Tab("Джоули");

            tabs.SelectedItem = Tab("Джоули");
            _db.Repo.DropColumn(options, "Джоули");
            panel.Refresh();
            Assert.DoesNotContain(tabs.Items.OfType<System.Windows.Controls.TabItem>(), t => t.Header?.ToString() == "Джоули");
            Assert.NotNull(tabs.SelectedItem);
            Assert.Contains(selected, tabs.Items.OfType<System.Windows.Controls.TabItem>());
        });
    }

    [Fact]
    public void д_Ярлык_поля_в_Единицах_измерения()
    {
        UiThread.Run(() =>
        {
            var panel = new AL.Views.MeasureUnitsPanel(_db.Repo, new MainHost.ShellStub(), new MainHost.DialogStub());
            var tabs = (System.Windows.Controls.TabControl)panel.FindName("MeasureTabs");
            var headers = tabs.Items.OfType<System.Windows.Controls.TabItem>().Select(t => t.Header?.ToString()).ToList();
            _out.WriteLine(string.Join(", ", headers));
            Assert.Equal("Калории", headers[^1]);   // за «Временем»

            // В окне выбора единицы для объекта («???») ярлыка поля нет.
            var pick = new AL.Views.MeasureUnitsPanel(_db.Repo, new MainHost.ShellStub(), new MainHost.DialogStub(), pick: true);
            var pickTabs = (System.Windows.Controls.TabControl)pick.FindName("MeasureTabs");
            Assert.DoesNotContain(pickTabs.Items.OfType<System.Windows.Controls.TabItem>(), t => t.Header?.ToString() == "Калории");
        });
    }
}
