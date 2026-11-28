using AL.Data;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 314 (решение пользователя, 16.10.2026): в детализации построчной операции объект в «Стало» стоит на той же строке, что в
/// «Было» – «Начислить труд» (34; предметы переданы порядком, обратным ключам) и «Изменить» (9; несколько объектов разом).
/// </summary>
[Collection("Настройки программы")]
public sealed class RowOrderBreakdownTests : IDisposable
{
    private readonly TestBase _db = new();
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private static readonly DateTime M = new(2026, 1, 1, 10, 0, 0);

    public RowOrderBreakdownTests() => _db.Repo.EnsureSelfSubjectObject();

    public void Dispose() => _db.Dispose();

    private int Ref(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } f
            ? Convert.ToInt32(f)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private MergeObjectInfo One(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == name);

    private void Add(string name)
        => _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(Ref(name), M, 1, null, null) }, NoValues, NoValues);

    /// <summary>Операции последнего блока с данным номером.</summary>
    private List<int> LastBlockOps(int number)
    {
        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        using var cmd = new OleDbCommand(
            "SELECT [ID] FROM [Операции] WHERE [Блок] = (SELECT MAX([ID]) FROM [Операционные блоки]) AND [Номер операции] = "
            + number + " ORDER BY [ID]", conn);
        using var r = cmd.ExecuteReader();
        var list = new List<int>();
        while (r.Read())
        {
            list.Add(Convert.ToInt32(r[0]));
        }

        return list;
    }

    /// <summary>Названия объектов стороны детализации – порядком строк окна.</summary>
    private List<string> Side(int opId, bool expense)
    {
        var side = new BreakdownObjectsViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me, ShowWorkTime = true },
            new MainHost.DialogStub(), opId, expense);
        side.Activate();
        return side.View!.Cast<System.Data.DataRowView>().Select(r => r["Название"]?.ToString()?.Trim() ?? string.Empty).ToList();
    }

    [Fact]
    public void Начислить_труд_строка_в_строку()
    {
        Add("Стол");
        Add("Стул");
        Add("Шкаф");
        var targets = new[] { One("Шкаф").Id, One("Стол").Id, One("Стул").Id };   // не порядком ключей
        var side = new ExchangeSideInput(M.AddHours(1), M.AddHours(1), null, NoValues, NoValues, NoValues);
        _db.Repo.PerformWork(new WorkDoneInput(_db.Me, new[] { new WorkToolInput(One("Я сам").Id, 9d) }, targets,
            Array.Empty<WorkPayment>(), side, M.AddHours(1)), new[] { 3d, 3d, 3d });

        var op = LastBlockOps(OperationLabor.Operation).Single();
        UiThread.Run(() =>
        {
            var before = Side(op, true);
            var after = Side(op, false);
            Assert.Equal(4, before.Count);
            Assert.Equal(before, after);
        });
    }

    /// <summary>
    /// ТЕСТ 392 (решения пользователя, 19.10.2026): детализация «Начислить труд» знает роли – орудие («Я сам», выросло Ов) и предметы
    /// (выросло Пв), обе стороны; Заодно – отбор «Статья» зовётся «Сб», «Сеть» – Ctrl+U.
    /// </summary>
    [Fact]
    public void Тест392_Роли_орудий_и_предметов_в_детализации()
    {
        Add("Стол");
        Add("Стул");
        var targets = new[] { One("Стол").Id, One("Стул").Id };
        var side = new ExchangeSideInput(M.AddHours(1), M.AddHours(1), null, NoValues, NoValues, NoValues);
        _db.Repo.PerformWork(new WorkDoneInput(_db.Me, new[] { new WorkToolInput(One("Я сам").Id, 4d) }, targets,
            Array.Empty<WorkPayment>(), side, M.AddHours(1)), new[] { 2d, 2d });

        var op = LastBlockOps(OperationLabor.Operation).Single();
        UiThread.Run(() =>
        {
            foreach (var expense in new[] { true, false })
            {
                var vm = new BreakdownObjectsViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me, ShowWorkTime = true },
                    new MainHost.DialogStub(), op, expense);
                vm.Activate();
                var roles = vm.View!.Cast<System.Data.DataRowView>().ToDictionary(
                    r => r["Название"]?.ToString()?.Trim() ?? string.Empty, r => vm.LaborRoleOf(Convert.ToInt32(r["ID"])));
                Assert.Equal(true, roles["Я сам"]);
                Assert.Equal(false, roles["Стол"]);
                Assert.Equal(false, roles["Стул"]);
            }
        });

        Assert.Equal("Сб", ObjectArticle.ShortName);
        Assert.Equal(3, AL.Views.ViewModeBox.CodeOfKey(System.Windows.Input.Key.U));
    }

    [Fact]
    public void Изменить_строка_в_строку()
    {
        Add("Доска");
        Add("Брус");
        var t = M.AddHours(1);
        _db.Repo.ModifyObjects(new[]
            {
                new ModifyObjectInput(One("Брус").Id, 1, null, null, Name: "Брус клеёный"),
                new ModifyObjectInput(One("Доска").Id, 1, null, null, Name: "Доска строганая"),
            },
            t, t, null, NoValues, NoValues, NoValues);

        var ops = LastBlockOps(9);
        Assert.NotEmpty(ops);
        UiThread.Run(() =>
        {
            foreach (var op in ops)
            {
                var before = Side(op, true);
                var after = Side(op, false);
                Assert.Equal(before.Count, after.Count);
                for (var i = 0; i < before.Count; i++)
                {
                    Assert.StartsWith(before[i], after[i]);   // «Доска» → «Доска строганая»: тот же объект на той же строке
                }
            }
        });
    }
}
