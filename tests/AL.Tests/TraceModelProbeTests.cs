using AL.Data;
using AL.Services;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 238 – ПРОВЕРКА ПОДОЗРЕНИЙ МОДЕЛИ «ТРАССИРОВКИ» (11.10.2026; вкладка «Модель» документа «Универсальный отчёт по
/// обходу объектов», раздел 7). Подозрения выведены из чтения кода; тест их подтверждает либо опровергает. Ожидание в
/// тесте – ПРАВИЛЬНОЕ поведение: падение значит, что ошибка есть.
///   О3 – обмен с чужим: полученное не должно числиться «тем же объектом», что отданное (у полученного состава
///        отданного быть не может);
///   О4 – «Изменить» двух составных одной операцией с новыми названиями: «Составные части» и «Разобрать» должны
///        видеть один и тот же состав (прежде – два разных поиска предка: построчный и «единственный/одноимённый»;
///        починено – FindMergeOperationUpChain сперва сопоставляет по позиции, как дерево);
///   О5 – начисление на вещь до передачи другому своему субъекту остаётся в её «Себестоимости»;
///   О6 – доля вынутой при разборке штуки одна в «Вещественном составе» и «Поставщиках».
/// </summary>
[Collection("Настройки программы")]
public sealed class TraceModelProbeTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    // Обрывы ветви, как в «Составных частях» (ComplectViewModel.StopOperations).
    private static readonly int[] StopOperations = { 3, 4, 6, 7, 8 };

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public TraceModelProbeTests(ITestOutputHelper output)
    {
        _out = output;
        _db = new TestBase();
        AppClock.UseSystemTime = true;
    }

    public void Dispose() => _db.Dispose();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Obj(string name)
        => _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
           ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");

    private void Add(string name, int qty)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null) }, NoValues, NoValues);
    }

    /// <summary>Собрать составной из штуки каждого названия.</summary>
    private void Assemble(string result, params string[] parts)
    {
        var moment = Moment();
        _db.Repo.MergeObjectParts(
            parts.Select(p => MergePartInput.Of(Obj(p), false, Amounts.Single(Measures.Qty, 1m))).ToList(),
            moment, moment, result, new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: false, newSum: null, newQty: 1, newMass: null);
    }

    /// <summary>Части в «Составных частях» (дерево с обрывами, как у окна): названия детей корня.</summary>
    private List<string> TreeParts(int id)
    {
        var root = _db.Repo.GetComposition(id, UserSettings.MaxTreeDepth);
        Assert.NotNull(root);
        return root!.Children.Select(c => c.Name.Trim()).OrderBy(n => n).ToList();
    }

    private void Print(string title, IEnumerable<string> items) => _out.WriteLine(title + ": " + string.Join(", ", items));

    [Fact]
    public void О4_Изменить_одного_составного_контроль()
    {
        Add("Ножка", 4);
        Add("Доска", 2);
        Assemble("Стол А", "Ножка", "Доска");

        var moment = Moment();
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(Obj("Стол А"), 1, null, null, Name: "Стол В") },
            moment, moment, null, NoValues, NoValues, NoValues);

        var renamed = Obj("Стол В");
        Print("Составные части", TreeParts(renamed));
        Assert.Equal(new[] { "Доска", "Ножка" }, TreeParts(renamed));
        Assert.Equal(2, _db.Repo.CountDisassemblyParts(renamed));
    }

    [Fact]
    public void О4_Изменить_двух_составных_одной_операцией()
    {
        Add("Ножка", 4);
        Add("Доска", 2);
        Assemble("Стол А", "Ножка", "Доска");
        Assemble("Стол Б", "Ножка", "Доска");

        var moment = Moment();
        _db.Repo.ModifyObjects(new[]
            {
                new ModifyObjectInput(Obj("Стол А"), 1, null, null, Name: "Стол В"),
                new ModifyObjectInput(Obj("Стол Б"), 1, null, null, Name: "Стол Г"),
            },
            moment, moment, null, NoValues, NoValues, NoValues);

        foreach (var name in new[] { "Стол В", "Стол Г" })
        {
            var id = Obj(name);
            var tree = TreeParts(id);
            var count = _db.Repo.CountDisassemblyParts(id);
            Print(name + " – Составные части", tree);
            _out.WriteLine(name + " – частей для «Разобрать»: " + count);
            Assert.Equal(new[] { "Доска", "Ножка" }, tree);
            Assert.Equal(tree.Count, count);   // окно разборки обязано видеть тот же состав, что отчёт
        }
    }

    /// <summary>
    /// «ИЗМЕНИТЬ» – ОПЕРАЦИЯ НА КАЖДЫЙ ОБЪЕКТ (решение пользователя, 11.10.2026): два объекта одним окном – две операции 9
    /// в одном блоке, у каждой в расходе и в приходе по одному объекту; «Отменить» снимает обе.
    /// </summary>
    [Fact]
    public void О4б_Изменить_пишет_операцию_на_каждый_объект()
    {
        Add("Ножка", 4);
        Add("Доска", 2);
        Assemble("Стол А", "Ножка", "Доска");
        Assemble("Стол Б", "Ножка", "Доска");
        var a = Obj("Стол А");
        var b = Obj("Стол Б");

        var moment = Moment();
        var block = _db.Repo.ModifyObjects(new[]
            {
                new ModifyObjectInput(a, 1, null, null, Name: "Стол В"),
                new ModifyObjectInput(b, 1, null, null, Name: "Стол Г"),
            },
            moment, moment, null, NoValues, NoValues, NoValues);

        var rows = _db.Repo.Query(
            "SELECT o.[ID], f.[Расход], g.[Объект] FROM ([Операции] AS o INNER JOIN [Фаза] AS f ON f.[Операция] = o.[ID]) "
            + "INNER JOIN [Группы] AS g ON g.[Фаза] = f.[ID] WHERE o.[Блок] = ? AND o.[Номер операции] = 9 AND o.[Создание] = 0",
            new object?[] { block }).Rows.Cast<System.Data.DataRow>()
            .Select(r => (Op: Convert.ToInt32(r[0]), Expense: Convert.ToBoolean(r[1]), Obj: Convert.ToInt32(r[2]))).ToList();

        var ops = rows.GroupBy(r => r.Op).ToList();
        Assert.Equal(2, ops.Count);
        Assert.All(ops, g =>
        {
            Assert.Single(g, r => r.Expense);
            Assert.Single(g, r => !r.Expense);
        });
        Assert.Equal(new[] { a, b }.OrderBy(x => x), rows.Where(r => r.Expense).Select(r => r.Obj).OrderBy(x => x));

        var undo = _db.Repo.ResolveUndoOperation(_db.Repo.FindCreatingOperationOf(Obj("Стол В"))!.Value, out _);
        _db.Repo.UndoOperation(undo, null, NoValues);
        Obj("Стол А");   // вернулись оба
        Obj("Стол Б");
        Assert.Null(_db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef("Стол В"), allowNegative: true));
        Assert.Null(_db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef("Стол Г"), allowNegative: true));
    }

    // ---------------- О5, О6 ----------------

    private int Live(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name && !i.Planned).Max(i => i.Id);

    private void Sql(string sql, params object[] args)
    {
        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        using var cmd = new OleDbCommand(sql, conn);
        foreach (var a in args)
        {
            cmd.Parameters.AddWithValue("?", a);
        }

        cmd.ExecuteNonQuery();
    }
}
