using System.Data.OleDb;
using AL.Data;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 254 (решения пользователя, 14.10.2026; в master был 252): «Трудовое время» → «Труд»; у объекта два накопителя – «Потребленное время» (Пв)
/// и «Отработанное время» (Ов), Труд = Пв − Ов. Правила:
/// 1) Пв и Ов переходят вместе (часть, остаток, потребление);
/// 2) воздействие только накапливает: предмету – в Пв, орудию и субъекту – в Ов;
/// 3) правка Труда в «Изменить» – разницей: уменьшение в Ов, увеличение в Пв (решение пользователя, 14.10.2026);
/// 4) объект удаляется – вместе с ним его показатели.
/// И всегда, у всякой записи: Труд = Пв − Ов.
/// </summary>
[Collection("Настройки программы")]
public sealed class LaborAccumulatorsTests : IDisposable
{
    private readonly TestBase _db = new();
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private static readonly DateTime M = new(2026, 1, 1, 10, 0, 0);
    private DateTime _t = M;

    public LaborAccumulatorsTests() => _db.Repo.EnsureSelfSubjectObject();

    public void Dispose() => _db.Dispose();

    private int Ref(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } f
            ? Convert.ToInt32(f)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private MergeObjectInfo One(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == name);

    private void Add(string name, int qty, double? work = null)
        => _db.Repo.AddObjectsWithMerge(_db.Me, null, M,
            new[] { new ObjectAddData(Ref(name), M, qty, null, null, WorkTime: work) }, NoValues, NoValues);

    private OleDbConnection Open()
    {
        var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        return conn;
    }

    /// <summary>Труд, Пв, Ов живого объекта по названию.</summary>
    private (double Work, double Consumed, double Spent) L(string name)
    {
        using var conn = Open();
        using var cmd = new OleDbCommand($"SELECT {Labor.ColumnsSql()} FROM [Объекты] WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = One(name).Id;
        using var r = cmd.ExecuteReader();
        Assert.True(r.Read());
        double Get(int i) => r.IsDBNull(i) ? 0d : Math.Round(Convert.ToDouble(r.GetValue(i)), 4);
        return (Get(0), Get(1), Get(2));
    }

    /// <summary>У ВСЕХ записей «Объектов» – Труд = Пв − Ов.</summary>
    private void AssertInvariant()
    {
        using var conn = Open();
        using var cmd = new OleDbCommand($"SELECT [ID], {Labor.ColumnsSql()} FROM [Объекты]", conn);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            double Get(int i) => r.IsDBNull(i) ? 0d : Convert.ToDouble(r.GetValue(i));
            Assert.True(Math.Abs(Get(1) - (Get(2) - Get(3))) < 0.00005, $"объект {r[0]}: Труд {Get(1)}, Пв {Get(2)}, Ов {Get(3)}");
            Assert.True(Get(2) >= -0.00005 && Get(3) >= -0.00005, $"объект {r[0]}: Пв {Get(2)}, Ов {Get(3)} – накопители не бывают минусом");
        }
    }

    private void Modify(string name, int? qty, double? work)
    {
        _t = _t.AddMinutes(1);
        var info = One(name);
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(info.Id, qty ?? info.Amounts.Qty, null, null, Name: name, WorkTime: work) },
            _t, _t, null, NoValues, NoValues, NoValues);
    }

    /// <summary>«Выполнить работу»: орудия Я сам и «Доска», предмет «Стул», 6 ч – по 3 ч каждому орудию.</summary>
    private void DoWork()
    {
        var tools = new[]
        {
            new WorkTool(One("Я сам").Id, "Я сам", true, null, null, null, false),
            new WorkTool(One("Доска").Id, "Доска", false, null, null, null, false)
        };
        var vm = new DoWorkOperationViewModel(_db.Repo, new MainHost.DialogStub(), new MainHost.ShellStub(), _db.Me, tools,
            new[] { One("Стул").Id }, Array.Empty<WorkPaymentDraft>());
        Assert.True(vm.Load());
        vm.LabourField.Value = "6";
        Assert.True(vm.TryCommit());
    }

    [Fact]
    public void а_Схема_Труд_Пв_Ов()
    {
        Assert.Equal("Труд", WorkTimeRule.Column);
        using var conn = Open();
        using var cmd = new OleDbCommand("SELECT * FROM [Объекты] WHERE 1 = 0", conn);
        using var r = cmd.ExecuteReader();
        var columns = Enumerable.Range(0, r.FieldCount).Select(r.GetName).ToList();
        Assert.Contains("Труд", columns);
        Assert.Contains(Labor.ConsumedColumn, columns);
        Assert.Contains(Labor.SpentColumn, columns);
        Assert.DoesNotContain("Трудовое время", columns);
    }

    [Fact]
    public void б_Добавить_с_работой_в_Пв()
    {
        Add("Доска", 2, work: 10d);
        Assert.Equal((10d, 10d, 0d), L("Доска"));
        Assert.Equal((-10d, 0d, 10d), L("Я сам"));   // «Работа выполнена» – труд текущего субъекта (в Ов)

        // Авто-соединение с тёзкой – накопители складываются.
        Add("Доска", 1, work: 2d);
        Assert.Equal((12d, 12d, 0d), L("Доска"));
        AssertInvariant();
    }

    [Fact]
    public void в_Воздействие_предмету_Пв_орудию_Ов()
    {
        Add("Доска", 2, work: 10d);
        Add("Стул", 1);
        DoWork();

        Assert.Equal((6d, 6d, 0d), L("Стул"));
        Assert.Equal((-13d, 0d, 13d), L("Я сам"));   // 10 ч «Работы выполнена» при «Добавить» и 3 ч работы орудием
        Assert.Equal((7d, 10d, 3d), L("Доска"));   // прежний Пв остался, Ов прибавился (правило 2)
        AssertInvariant();
    }

    [Fact]
    public void г_Часть_уносит_Пв_и_Ов_в_той_же_доле()
    {
        Add("Доска", 2, work: 10d);
        Add("Стул", 1);
        DoWork();   // Доска: Труд 7, Пв 10, Ов 3

        // «Изменить» уменьшает величину: излишек (1 шт.) удаляется со своей долей, остаток – половина обоих накопителей.
        Modify("Доска", 1, null);
        Assert.Equal((3.5d, 5d, 1.5d), L("Доска"));
        AssertInvariant();
    }

    [Fact]
    public void д_Правка_Труда_разницей()
    {
        Add("Доска", 2, work: 10d);
        Add("Стул", 1);
        DoWork();   // Доска: Труд 7, Пв 10, Ов 3

        Modify("Доска", null, 14d);   // +7 – в Пв
        Assert.Equal((14d, 17d, 3d), L("Доска"));

        Modify("Доска", null, 3.5d);   // −10,5 – в Ов
        Assert.Equal((3.5d, 17d, 13.5d), L("Доска"));

        // И через ноль – так же разницей.
        Modify("Доска", null, -1d);
        Assert.Equal((-1d, 17d, 18d), L("Доска"));
        AssertInvariant();
    }

    [Fact]
    public void е_Потребить_Пв_и_Ов_потреблённого_потребителю()
    {
        Add("Доска", 2, work: 10d);
        Add("Стул", 1);
        DoWork();   // Я сам: Труд −13, Пв 0, Ов 13; Доска: Труд 7, Пв 10, Ов 3

        _t = _t.AddMinutes(1);
        _db.Repo.ConsumeObjects(_db.Me, new[] { new MergePartInput(One("Доска").Id, true, null, null, null) }, _t, _t, null,
            NoValues, NoValues);
        // С 15.10.2026: Доска отдаёт Труд 7 в своё Ов (выбывает с Труд 0), потребитель получает его воздействием – в Пв (прежде – Пв
        // и Ов доски порознь: (−6, 10, 16)).
        Assert.Equal((-6d, 7d, 13d), L("Я сам"));
        AssertInvariant();
    }

    /// <summary>
    /// ТЕСТ 303 (ошибка пользователя, 15.10.2026): детализация служебной операции «Записано время, отработанное субъектом» была пуста
    /// с обеих сторон – окно детализации наследовало у окон выбора отбор «Фт» «кроме субъектных», и «Я сам» выбрасывался из списка.
    /// </summary>
    [Fact]
    public void з_Тест303_детализация_показывает_субъекта()
    {
        AL.Services.AbstractNames.Init(_db.Repo);
        Ref("Рубли");
        _db.Repo.SetObjectCurrency("Рубли", "Рубли");   // отбор «Фт» окна срабатывает, лишь когда в базе есть денежные названия
        Add("Доска", 2, work: 10d);
        using var conn = Open();
        using var cmd = new OleDbCommand(
            "SELECT MAX(op.[ID]) FROM ((([Операции] op INNER JOIN [Фаза] f ON f.[Операция] = op.[ID]) INNER JOIN [Группы] g ON g.[Фаза] = f.[ID]) " +
            "INNER JOIN [Объекты] o ON g.[Объект] = o.[ID]) INNER JOIN [Справочник объектов] c ON o.[Объект] = c.[ID] " +
            "WHERE c.[Название] = 'Я сам' AND op.[Создание] = 1 AND op.[Номер операции] = " + OperationLabor.Operation, conn);
        var opId = Convert.ToInt32(cmd.ExecuteScalar());
        UiThread.Run(() =>
        {
            foreach (var expense in new[] { true, false })
            {
                var side = new BreakdownObjectsViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me, ShowWorkTime = true },
                    new MainHost.DialogStub(), opId, expense);
                side.Activate();
                Assert.NotNull(side.View);
                // С 15.10.2026 – одна операция «Начислить труд» (34): «Я сам» (орудие) и «Доска» (предмет) вместе.
                var names = side.View!.Cast<System.Data.DataRowView>().Select(r => r["Название"]?.ToString()?.Trim()).ToList();
                Assert.Equal(new[] { "Доска", "Я сам" }, names.OrderBy(n => n).ToArray());
            }
        });
    }

    /// <summary>
    /// ТЕСТ 304 (решения пользователя, 15.10.2026): «Работа выполнена» – одной операцией «Начислить труд» (34). Действие («Добавить»)
    /// труда не начисляет: его объект – без Пв; в операции 34 орудие (объект-субъект) и предмет построчно – «Было» до начисления,
    /// «Стало» после: у предмета Пв выросло на вписанное, у орудия – Ов. Полей «Время рабочее» и периода у операций нет.
    /// </summary>
    [Fact]
    public void и_Тест304_Работа_выполнена_одной_операцией_Начислить_труд()
    {
        Add("Доска", 2, work: 10d);
        using var conn = Open();
        int Scalar(string sql)
        {
            using var c = new OleDbCommand(sql, conn);
            return Convert.ToInt32(c.ExecuteScalar());
        }

        var op = Scalar($"SELECT MAX([ID]) FROM [Операции] WHERE [Номер операции] = {OperationLabor.Operation}");
        var block = Scalar($"SELECT [Блок] FROM [Операции] WHERE [ID] = {op}");
        Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM [Операции] WHERE [Блок] = {block} AND [Номер операции] = {OperationLabor.Operation}"));
        Assert.Equal(0, Scalar($"SELECT COUNT(*) FROM [Операции] WHERE [Блок] = {block} AND [Номер операции] = 9"));   // прежних отметок нет

        // Объект самого «Добавить» – без труда.
        var added = Scalar("SELECT MIN(g.[Объект]) FROM ([Группы] g INNER JOIN [Фаза] f ON g.[Фаза] = f.[ID]) INNER JOIN [Операции] o "
                           + $"ON f.[Операция] = o.[ID] WHERE o.[Блок] = {block} AND o.[Номер операции] = 1 AND f.[Расход] = False");
        using (var c = new OleDbCommand($"SELECT {Labor.ColumnsSql()} FROM [Объекты] WHERE [ID] = {added}", conn))
        using (var r = c.ExecuteReader())
        {
            Assert.True(r.Read());
            Assert.Equal(0d, r.IsDBNull(1) ? 0d : Convert.ToDouble(r.GetValue(1)));
        }

        // Операция 34 построчно: (название, Пв, Ов) до и после.
        List<(string Name, double Consumed, double Spent)> Side(bool expense)
        {
            var list = new List<(string, double, double)>();
            using var c = new OleDbCommand(
                $"SELECT s.[Название], o.[{Labor.ConsumedColumn}], o.[{Labor.SpentColumn}] "
                + "FROM ((([Группы] g INNER JOIN [Фаза] f ON g.[Фаза] = f.[ID]) INNER JOIN [Объекты] o ON g.[Объект] = o.[ID]) "
                + "INNER JOIN [Справочник объектов] s ON o.[Объект] = s.[ID]) "
                + $"WHERE f.[Операция] = {op} AND f.[Расход] = {(expense ? "True" : "False")} ORDER BY g.[ID]", conn);
            using var r = c.ExecuteReader();
            while (r.Read())
            {
                list.Add((r.GetString(0).Trim(), r.IsDBNull(1) ? 0d : Convert.ToDouble(r.GetValue(1)), r.IsDBNull(2) ? 0d : Convert.ToDouble(r.GetValue(2))));
            }

            return list;
        }

        var before = Side(true);
        var after = Side(false);
        Assert.Equal(before.Select(x => x.Name), after.Select(x => x.Name));
        Assert.Equal(new[] { "Доска", "Я сам" }, before.Select(x => x.Name).OrderBy(n => n).ToArray());
        var board = before.FindIndex(x => x.Name == "Доска");
        var me = before.FindIndex(x => x.Name == "Я сам");
        Assert.Equal(10d, after[board].Consumed - before[board].Consumed, 4);   // предмет – Пв
        Assert.Equal(10d, after[me].Spent - before[me].Spent, 4);               // орудие – Ов

        // Пары читаются по разнице «Было/Стало».
        var pair = Assert.Single(_db.Repo.GetLaborPairs());
        Assert.Equal(op, pair.Operation);
        Assert.Equal(10d, pair.Work, 4);
        AssertInvariant();
    }

    [Fact]
    public void ж_Тип_Labor()
    {
        var l = new Labor(10d, 3d);
        Assert.Equal(7d, l.Work);
        Assert.Equal(new Labor(10d, 5d), l + (-2d));   // воздействие минусом – в Ов
        Assert.Equal(new Labor(12d, 3d), l + 2d);
        var parts = Labor.Split(l, new[] { 1d, 2d });
        Assert.Equal(l, parts[0] + parts[1]);
        Assert.Equal(new Labor(17d, 3d), l.EditTo(14d));
        Assert.Equal(new Labor(10d, 11d), l.EditTo(-1d));
        Assert.Equal(new Labor(3d, 0d), Labor.Zero.EditTo(3d));
    }
}
