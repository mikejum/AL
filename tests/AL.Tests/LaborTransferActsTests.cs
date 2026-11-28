using AL.Data;
using AL.Services;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 321 (решение пользователя, 16.10.2026; «Модель AL», Ф18.10, Т9): всякое движение труда без вещественной связи – акт «Начислить
/// труд» (34), а не служебное «Изменить» (9): обмен (отданное – орудие, полученное – предмет), зарплата (деньги – орудие, работник –
/// предмет), сделка будущим моментом (зарезервированная вещь – орудие, обязательство – предмет). Отданное, выбывшее в сделке, – орудие
/// акта: акт встаёт перед выбытием, в сделке выбывает его преемник с Трудом 0.
/// </summary>
[Collection("Настройки программы")]
public sealed class LaborTransferActsTests : IDisposable
{
    private readonly TestBase _db = new();
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private static readonly DateTime M = new(2026, 1, 1, 10, 0, 0);

    public LaborTransferActsTests() => _db.Repo.EnsureSelfSubjectObject();

    public void Dispose() => _db.Dispose();

    private int Ref(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } f
            ? Convert.ToInt32(f)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private IReadOnlyList<MergeObjectInfo> Live(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name).ToList();

    private MergeObjectInfo Fact(string name) => Live(name).Single(i => !i.Planned);

    private MergeObjectInfo Plan(string name) => Live(name).Single(i => i.Planned && !i.Amounts.AnyNegative);

    private OleDbConnection Open()
    {
        var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        return conn;
    }

    /// <summary>Номера операций последнего блока (служебные – с «*»).</summary>
    private List<string> LastBlockOps()
    {
        using var conn = Open();
        using var cmd = new OleDbCommand(
            "SELECT [Номер операции], [Создание] FROM [Операции] WHERE [Блок] = (SELECT MAX([ID]) FROM [Операционные блоки]) ORDER BY [ID]", conn);
        using var r = cmd.ExecuteReader();
        var list = new List<string>();
        while (r.Read())
        {
            list.Add(r[0] + (r[1] is not DBNull && Convert.ToInt32(r[1]) == 1 ? "*" : string.Empty));
        }

        return list;
    }

    /// <summary>Труд объекта, выбывшего в операции сделки (11) последнего блока.</summary>
    private double GivenInDealWork()
    {
        using var conn = Open();
        using var cmd = new OleDbCommand(
            $"SELECT TOP 1 o.[{WorkTimeRule.Column}] FROM ((([Объекты] o INNER JOIN [Группы] g ON g.[Объект] = o.[ID]) "
            + "INNER JOIN [Фаза] f ON g.[Фаза] = f.[ID]) INNER JOIN [Операции] op ON f.[Операция] = op.[ID]) "
            + "WHERE op.[Блок] = (SELECT MAX([ID]) FROM [Операционные блоки]) AND f.[Расход] = True AND op.[Номер операции] = 11", conn);
        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? 0d : Convert.ToDouble(v);
    }

    private void Thing(string name, double work)
        => _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(Ref(name), M, 1, null, null, WorkTime: work) },
            NoValues, NoValues);

    private void Sell(int giveDays, int getDays, string thing)
    {
        _db.Repo.SetObjectCurrency("Рубль", UserSettings.Current.MainCurrency);
        var petr = _db.AddSubject("Пётр");
        var reg = M.AddHours(1);
        _db.Repo.ExchangeWithoutSync(_db.Me, petr, new[] { new MergePartInput(Fact(thing).Id, true, null, null, null) },
            new ExchangeSideInput(reg, reg.AddDays(giveDays), null, NoValues, NoValues, NoValues),
            new[] { new PlannedExchangeItem("Рубль", Measures.Sum.Code, 100m) },
            new ExchangeSideInput(reg, reg.AddDays(getDays), null, NoValues, NoValues, NoValues));
    }

    [Theory]
    [InlineData(false, 3d)]
    [InlineData(false, 5d)]
    [InlineData(false, 8d)]
    [InlineData(true, 3d)]
    [InlineData(true, 5d)]
    [InlineData(true, 8d)]
    public void Работнику_передаётся_только_положительная_разница_при_потреблении_и_дарении(bool gift, double spent)
    {
        var worker = _db.AddSubject("Работник", SubjectSide.WorkerTab);
        _db.Repo.EnsureSubjectObject(worker, M);
        Thing("Хлеб", 5d);
        Thing("Результат", 0d);
        var at = M.AddMinutes(1);
        _db.Repo.PerformWork(new WorkDoneInput(_db.Me,
            new[] { new WorkToolInput(Fact("Хлеб").Id, spent) }, new[] { Fact("Результат").Id },
            Array.Empty<WorkPayment>(), new ExchangeSideInput(at, at, null, NoValues, NoValues, NoValues), at), new[] { spent });
        var before = Fact("Работник").Labor;
        var bread = Fact("Хлеб").Id;
        at = M.AddMinutes(2);
        var parts = new[] { new MergePartInput(bread, true, null, null, null) };
        if (gift)
        {
            var side = new ExchangeSideInput(at, at, null, NoValues, NoValues, NoValues);
            _db.Repo.ExchangeObjects(_db.Me, worker, parts, Array.Empty<MergePartInput>(), side, side, operationNumber: 11);
        }
        else
        {
            _db.Repo.ConsumeObjects(worker, parts, at, at, null, NoValues, NoValues);
        }
        var after = Fact("Работник").Labor;
        Assert.Equal(Math.Max(0d, 5d - spent), after.Consumed - before.Consumed, 4);
        Assert.Equal(before.Spent, after.Spent, 4);
        if (gift) Assert.Equal(Math.Min(0d, 5d - spent), GivenInDealWork(), 4);
    }

    [Fact]
    public void Потреблённые_предметы_находятся_по_трудовым_связям_и_операции_расхода()
    {
        var worker = _db.AddSubject("Потребитель", SubjectSide.WorkerTab);
        _db.Repo.EnsureSubjectObject(worker, M);
        Thing("Хлеб", 5d);
        var at = M.AddMinutes(1);
        _db.Repo.ConsumeObjects(worker, new[] { new MergePartInput(Fact("Хлеб").Id, true, null, null, null) },
            at, at, null, NoValues, NoValues);
        var key = new CharacteristicKey(CharacteristicKey.DepartureOpCategory, OperationNumber.Field);
        TraceResult Trace(bool labor) => _db.Repo.Trace(new TraceRequest(Fact("Потребитель").Id, false,
            new Dictionary<TraceRuleKey, TraceWay>(), 50,
            new[] { new AL.Data.TraceCondition(OperationNumber.Field, new[] { "33. Потребить" }, key) },
            true, true, false, Labor: labor, StopConditions: Array.Empty<AL.Data.TraceCondition>(),
            RootWay: TraceWay.Node, CurrentSubjectId: _db.Me, LaborToTools: true));
        Assert.DoesNotContain(Trace(false).Finds, f => f.IsFind && f.Name.Trim() == "Хлеб");
        Assert.Contains(Trace(true).Finds, f => f.IsFind && f.Name.Trim() == "Хлеб");
    }

    [Fact]
    public void а_Обмен_актом()
    {
        Thing("Стол", 10d);
        Sell(0, 0, "Стол");
        Assert.Equal(10d, Fact("Рубль").WorkTime ?? 0d, 4);
        var ops = LastBlockOps();
        Assert.Contains("34*", ops);
        Assert.DoesNotContain("9*", ops);
        Assert.Equal(0d, GivenInDealWork(), 4);   // в сделке выбыл преемник акта – с Трудом 0
    }

    [Fact]
    public void б_Отдали_сейчас_получим_позже_актом_на_обязательство()
    {
        Thing("Стол", 10d);
        Sell(0, 10, "Стол");
        Assert.Equal(10d, Plan("Рубль").WorkTime ?? 0d, 4);
        Assert.Contains("34*", LastBlockOps());
    }

    [Fact]
    public void в_Сделка_будущим_моментом_актом()
    {
        using var reserve = TestBase.Reserve(true);
        Thing("Стол", 10d);
        Sell(3, 10, "Стол");
        Assert.Equal(10d, Plan("Рубль").WorkTime ?? 0d, 4);
        Assert.Equal(0d, Fact("Стол").WorkTime ?? 0d, 4);
        Assert.Contains("34*", LastBlockOps());   // резервирование пишет служебные «Изменить» – их не проверяем
    }

    [Fact]
    public void г_Зарплата_актом()
    {
        var worker = _db.AddSubject("Иван", SubjectSide.WorkerTab);
        _db.Repo.EnsureSubjectObject(worker, M);
        _db.Repo.SetObjectCurrency("Рубль", UserSettings.Current.MainCurrency);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(Ref("Рубль"), M, null, null, 1000m, WorkTime: 50d) },
            NoValues, NoValues);
        Thing("Стул", 0d);

        var at = M.AddHours(1);
        _db.Repo.PerformWork(new WorkDoneInput(_db.Me, new[] { new WorkToolInput(Fact("Иван").Id, 3d) },
                new[] { Fact("Стул").Id }, new[] { new WorkPayment(worker, Fact("Рубль").Id, 100m) },
                new ExchangeSideInput(at, at, null, NoValues, NoValues, NoValues), at),
            new[] { 3d });

        Assert.Equal(45d, Fact("Рубль").WorkTime ?? 0d, 4);
        Assert.Equal(-3d + 5d, Fact("Иван").WorkTime ?? 0d, 4);
        var ops = LastBlockOps();
        Assert.DoesNotContain("9*", ops);
        Assert.Equal(0d, GivenInDealWork(), 4);   // выплаченные деньги выбыли преемником акта – с Трудом 0
    }
}
