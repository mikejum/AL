using AL.Data;
using AL.Services;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 252 – ОСТАТКИ АКТУАЛИЗАЦИИ ОТРИЦАТЕЛЬНОГО ПЛАНА – ИЗЪЯТИЕМ ЧАСТИ (решение пользователя, 14.10.2026; прежде остаток факта и
/// недоизъятый план писала сама операция «Актуализировать» в своей приходной фазе):
/// а) факт больше плана: остаток факта – служебным «Разделить» (Создание = 1) того же блока, у актуализации прихода нет;
///    по классификатору связей остаток – «Доля» операции 4 («Трассировка» – строка «Разделить»);
/// б) факт меньше плана: недоизъятый план – служебным «Разделить» (плановая операция), прежний срок, «Доля»;
/// в) «Отменить» снимает цепочку разом: куча и план – как до актуализации;
/// г) повторная актуализация остатка планового «Потребить» помнит потребителя (поиск проходит изъятие части);
/// д) пара своего контрагента: остатки нашего +плана, −плана и факта контрагента – изъятием части, в приходе актуализации – наш факт.
/// </summary>
[Collection("Настройки программы")]
public sealed class NegativeActualizeRemaindersTests : IDisposable
{
    private readonly TestBase _db;
    private readonly IDisposable _reserve = TestBase.Reserve(false);   // резерв делил бы факт – итог от него не зависит
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public NegativeActualizeRemaindersTests()
    {
        _db = new TestBase();
        AppClock.UseSystemTime = true;
    }

    public void Dispose()
    {
        _db.Dispose();
        _reserve.Dispose();
    }

    private DateTime Moment() => _t0.AddMinutes(++_step);

    [Fact]
    public void Изменить_отрицательный_план_меняет_сохраняет_и_снимает_контрагента()
    {
        const string name = "План с контрагентом";
        var term = AppClock.Now.AddDays(3);
        _db.Repo.RegisterPlannedDeparture(_db.Me, name, Measures.Qty.Code, 2m, term, null);
        var counterparty = _db.AddSubject("Контрагент плана");
        var original = Live(name).Single();

        _db.Repo.ModifyNegativePlan(original.Id, name, term, null, newCounterpartyId: counterparty);
        var changed = Live(name).Single();
        Assert.Equal(counterparty, changed.CounterpartyId);
        Assert.NotEqual(original.Id, changed.Id);
        Assert.Equal(-2, changed.Amounts.Qty);

        _db.Repo.ModifyNegativePlan(changed.Id, name, term, null);
        var kept = Live(name).Single();
        Assert.Equal(counterparty, kept.CounterpartyId);

        _db.Repo.ModifyNegativePlan(kept.Id, name, term, null, newCounterpartyId: 0);
        Assert.Equal(0, Live(name).Single().CounterpartyId);
    }

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private void Add(string name, int qty)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null) }, NoValues, NoValues);
    }

    private IReadOnlyList<MergeObjectInfo> Live(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name == name).ToList();

    private int Scalar(string sql, params object?[] args)
        => Convert.ToInt32(_db.Repo.Query(sql, args).Rows[0][0]);

    /// <summary>Отрицательный плановый объект (необязательство) на <paramref name="qty"/> штук – плановым «Потребить» своим субъектом.</summary>
    private MergeObjectInfo PlanMinus(string name, int qty)
    {
        var fact = _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: false)
                   ?? throw new InvalidOperationException("нет факта");
        var reg = AppClock.Now.AddTicks(-(AppClock.Now.Ticks % TimeSpan.TicksPerMinute)).AddMinutes(-5);
        _db.Repo.ConsumeObjects(_db.Me, new[] { MergePartInput.Of(fact, false, Amounts.Empty.With(Measures.Qty, qty)) },
            reg, reg.AddDays(3), null, NoValues, NoValues);
        return Live(name).Single(i => i.Planned);
    }

    private int LastActualizeOp() => Scalar("SELECT MAX([ID]) FROM [Операции] WHERE [Номер операции] = 10");

    /// <summary>Объекты приходной фазы операции.</summary>
    private int IncomeCount(int opId) => Scalar(
        "SELECT COUNT(*) FROM [Группы] AS g INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID] WHERE f.[Операция] = ? AND f.[Расход] = False", opId);

    [Fact]
    public void Отмена_части_плана_оставляет_соответствующую_часть_работы()
    {
        var name = "Частичная отмена работы";
        _db.Repo.RegisterPlannedDeparture(_db.Me, name, Measures.Qty.Code, 4m, AppClock.Now.AddDays(3), null,
            addedWork: 8d);
        var plan = Live(name).Single();
        _db.Repo.CancelNegativePlan(plan.Id, 1m, null);
        var remainder = Live(name).Single();
        Assert.Equal(-3, remainder.Amounts.Qty);
        Assert.Equal(6d, remainder.Labor.Consumed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Работа_планового_удаления_начисляется_до_выбытия_и_по_частям(bool fromSelection)
    {
        Add("План с работой", 2);
        var now = AppClock.Now;
        if (fromSelection)
        {
            var fact = Live("План с работой").Single();
            _db.Repo.DeleteObjectParts(new[] { MergePartInput.Of(fact.Id, false, Amounts.Single(Measures.Qty, 4m)) },
                now, now.AddDays(3), null, NoValues, NoValues, addedWork: 8d);
        }
        else
            _db.Repo.RegisterPlannedDeparture(_db.Me, "План с работой", Measures.Qty.Code, 4m, now.AddDays(3), null,
                addedWork: 8d);

        var minus = Live("План с работой").Single(i => i.Planned);
        _db.Repo.ModifyNegativePlan(minus.Id, "План с работой", now.AddDays(4), "Срок уточнён");
        minus = Live("План с работой").Single(i => i.Planned);
        Assert.Equal(8d, minus.Labor.Consumed);
        _db.Repo.ActualizeNegativePlan(minus.Id, out _, operationTime: now);
        var first = DeletedFact();
        Assert.Equal(4d, _db.Repo.GetLabors(new[] { first })[first].Consumed);
        var left = Live("План с работой").Single(i => i.Planned);
        Assert.Equal(-2, left.Amounts.Qty);
        Assert.Equal(4d, left.Labor.Consumed);

        Add("План с работой", 2);
        _db.Repo.ActualizeNegativePlan(left.Id, out _, operationTime: now.AddMinutes(1));
        var second = DeletedFact();
        Assert.NotEqual(first, second);
        Assert.Equal(4d, _db.Repo.GetLabors(new[] { second })[second].Consumed);
        Assert.Empty(Live("План с работой"));

        int DeletedFact() => Scalar("SELECT MAX(ob.[ID]) FROM ([Объекты] ob INNER JOIN [Группы] g ON ob.[ID] = g.[Объект]) "
            + "INNER JOIN [Фаза] f ON g.[Фаза] = f.[ID] WHERE f.[Операция] = ? AND f.[Расход] = True AND ob.[Количество] > 0",
            LastActualizeOp());
    }

    [Fact]
    public void а_Остаток_факта_служебным_Разделить()
    {
        Add("Доска", 5);
        var minus = PlanMinus("Доска", 3);

        Assert.False(_db.Repo.ActualizeNegativePlan(minus.Id, out _, operationTime: AppClock.Now));

        var op = LastActualizeOp();
        Assert.Equal(0, IncomeCount(op));                                    // у самой актуализации прихода нет
        var rest = Live("Доска").Single(i => !i.Planned);
        Assert.Equal(2, rest.Amounts.Qty);
        Assert.Empty(Live("Доска").Where(i => i.Planned));

        var links = _db.Repo.GetObjectLinks(rest.Id);
        Assert.Equal(4, links.OperationNumber);                              // служебное «Разделить»
        Assert.True(links.ServiceOperation);
        Assert.Equal(LinkKind.Share, links.Links.Single().Kind);
        Assert.Equal(Scalar("SELECT [Блок] FROM [Операции] WHERE [ID] = ?", op), Scalar("SELECT [Блок] FROM [Операции] WHERE [ID] = ?", links.OperationId));
        Assert.Contains(TraceOperations.All, r => r.Operation == 4 && r.Kind == LinkKind.Share);
    }

    [Fact]
    public void б_Недоизъятый_план_служебным_Разделить()
    {
        Add("Брус", 5);
        var minus = PlanMinus("Брус", 4);
        // Факт меньше плана: часть факта уходит в другое место – удаляем 3 из 5 (останется 2 при плане 4).
        var fact = Live("Брус").Single(i => !i.Planned);
        var m = Moment();
        _db.Repo.ConsumeObjects(_db.Me, new[] { MergePartInput.Of(fact.Id, false, Amounts.Empty.With(Measures.Qty, 3)) },
            m, m, null, NoValues, NoValues);

        Assert.True(_db.Repo.ActualizeNegativePlan(minus.Id, out _, operationTime: AppClock.Now));   // частичная

        var op = LastActualizeOp();
        Assert.Equal(0, IncomeCount(op));
        Assert.Empty(Live("Брус").Where(i => !i.Planned));
        var left = Live("Брус").Single(i => i.Planned);
        Assert.Equal(-2, left.Amounts.Qty);

        var links = _db.Repo.GetObjectLinks(left.Id);
        Assert.Equal(4, links.OperationNumber);
        Assert.True(links.ServiceOperation);
        Assert.Equal(LinkKind.Share, links.Links.Single().Kind);
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM [Операции] WHERE [ID] = ? AND [Плановая] = True", links.OperationId));
    }

    [Fact]
    public void в_Отменить_снимает_цепочку()
    {
        Add("Рейка", 5);
        var minus = PlanMinus("Рейка", 3);
        _db.Repo.ActualizeNegativePlan(minus.Id, out _, operationTime: AppClock.Now);

        _db.Repo.UndoOperation(LastActualizeOp(), null, NoValues);

        Assert.Equal(5, Live("Рейка").Where(i => !i.Planned).Sum(i => i.Amounts.Qty ?? 0));
        Assert.Equal(-3, Live("Рейка").Single(i => i.Planned).Amounts.Qty);
    }
    /// <summary>Ключ потребителя в поле «Потребители» расходной фазы операции.</summary>
    private string? ConsumerOf(int opId)
    {
        var field = _db.Repo.GetConsumerFieldId();
        var t = _db.Repo.Query(
            "SELECT v.[Значение] FROM [Значения фазы] AS v INNER JOIN [Фаза] AS f ON v.[Фаза] = f.[ID] "
            + "WHERE f.[Операция] = ? AND f.[Расход] = True AND v.[Поле] = ?", new object?[] { opId, field });
        return t.Rows.Count == 0 ? null : t.Rows[0][0]?.ToString();
    }

    [Fact]
    public void г_Повторная_актуализация_планового_потребления_помнит_потребителя()
    {
        var worker = _db.AddSubject("Сидоров Т252", SubjectSide.WorkerTab);
        Add("Кефир", 5);
        var fact = Live("Кефир").Single();
        var reg = AppClock.Now.AddTicks(-(AppClock.Now.Ticks % TimeSpan.TicksPerMinute)).AddMinutes(-5);
        _db.Repo.ConsumeObjects(worker, new[] { MergePartInput.Of(fact.Id, false, Amounts.Empty.With(Measures.Qty, 4)) },
            reg, reg.AddDays(3), null, NoValues, NoValues);
        var minus = Live("Кефир").Single(i => i.Planned);

        // Факта меньше плана: 3 из 5 уходят сейчас – план −4 исполняется частично (2), остаток плана −2 – изъятием части.
        var now = Moment();
        _db.Repo.ConsumeObjects(_db.Me, new[] { MergePartInput.Of(fact.Id, false, Amounts.Empty.With(Measures.Qty, 3)) },
            now, now, null, NoValues, NoValues);
        Assert.True(_db.Repo.ActualizeNegativePlan(minus.Id, out _, operationTime: AppClock.Now));
        Assert.Equal(worker.ToString(), ConsumerOf(LastActualizeOp()));

        // Вторая актуализация остатка: потребитель найден через изъятие части.
        Add("Кефир", 5);
        var left = Live("Кефир").Single(i => i.Planned);
        Assert.Equal(-2, left.Amounts.Qty);
        Assert.False(_db.Repo.ActualizeNegativePlan(left.Id, out _, operationTime: AppClock.Now));
        Assert.Equal(worker.ToString(), ConsumerOf(LastActualizeOp()));
    }

    [Fact]
    public void д_Пара_своего_контрагента_остатки_изъятием_части()
    {
        var petrov = _db.AddSubject("Петров Т252", own: true);
        var term = _t0.AddDays(10);
        var side = new ExchangeSideInput(Moment(), term, null, NoValues, NoValues, NoValues);
        // Петров обязан передать нам 10 (у него −10, у нас +10).
        _db.Repo.ExchangePlannedByNames(_db.Me, petrov, Array.Empty<PlannedExchangeItem>(),
            new[] { new PlannedExchangeItem("Сахар", 0, 10) }, side, side, operationNumber: 12);
        var theirs = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name == "Сахар" && i.Planned && i.Amounts.Qty < 0);
        var stock = Moment();
        _db.Repo.AddObjectsWithMerge(petrov, null, stock,
            new[] { new ObjectAddData(CatalogRef("Сахар"), stock, 10, null, null) }, NoValues, NoValues);

        // Петров исполняет 4 из 10.
        Assert.True(_db.Repo.ActualizeNegativePlan(theirs.Id, out var pairMissing, requestedAmount: 4m, operationTime: AppClock.Now));
        Assert.False(pairMissing);

        var op = LastActualizeOp();
        Assert.Equal(1, IncomeCount(op));                                      // в приходе – только наш факт
        var all = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name == "Сахар").ToList();
        Assert.Contains(all, i => !i.Planned && i.Amounts.Qty == 4);   // наш факт (у фактического контрагента нет)
        var ourRest = all.Single(i => i.Planned && i.Amounts.Qty == 6);                               // наш +план – остаток
        var theirRest = all.Single(i => i.Planned && i.Amounts.Qty == -6);                            // −план Петрова – остаток
        var theirFact = all.Single(i => !i.Planned && i.Amounts.Qty == 6);                            // факт Петрова – остаток
        foreach (var id in new[] { ourRest.Id, theirRest.Id, theirFact.Id })
        {
            var links = _db.Repo.GetObjectLinks(id);
            Assert.True(links.OperationNumber is 3 or 4, $"остаток {id} – операцией {links.OperationNumber}");
            Assert.True(links.ServiceOperation);
            Assert.Equal(LinkKind.Share, links.Links.Single().Kind);
        }
        Assert.DoesNotContain(all, i => i.Planned && Math.Abs(i.Amounts.Qty ?? 0) == 10);
    }
}
