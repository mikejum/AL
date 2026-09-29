using System;
using System.Collections.Generic;
using AL.Data;
using Xunit;

namespace AL.Tests;

/// <summary>
/// АВТО-СОЕДИНЕНИЕ ПЛАНОВЫХ ОБЪЕКТОВ (решение пользователя, 11.09.2026): правила те же, что у
/// фактических, но к свойствам относятся срок и контрагент. Совпали все — объекты соединяются.
/// </summary>
public sealed class PlannedMergeTests : IDisposable
{
    private readonly TestBase _db;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public PlannedMergeTests() => _db = new TestBase();

    public void Dispose() => _db.Dispose();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = name });

    private int Obj(string name)
        => _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
           ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");

    private MergeObjectInfo Info(int id) => _db.Repo.GetObjectsInfo(new[] { id })[0];

    /// <summary>Плановое поступление без контрагента на срок <paramref name="term"/>.</summary>
    private int AddPlanned(string name, int qty, DateTime term)
    {
        _db.Repo.AddObjectsWithMerge(_db.Me, null, Moment(),
            new[] { new ObjectAddData(CatalogRef(name), term, qty, null, null) }, NoValues, NoValues);
        return Obj(name);
    }

    /// <summary>Обязательство: контрагент должен передать нам <paramref name="qty"/> к сроку.</summary>
    private int Obligation(string name, int qty, int counterparty, DateTime term)
    {
        var side = new ExchangeSideInput(Moment(), term, null, NoValues, NoValues, NoValues);
        _db.Repo.ExchangePlannedByNames(_db.Me, counterparty, Array.Empty<PlannedExchangeItem>(),
            new[] { new PlannedExchangeItem(name, 0, qty) }, side, side, operationNumber: 12);
        return Obj(name);
    }

    private void Rename(int id, string newName, int qty, DateTime term)
        => _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(id, qty, 0d, 0m, newName) },
            Moment(), term, null, NoValues, NoValues, NoValues);

    [Fact]
    public void Плановые_с_одним_сроком_соединяются()
    {
        var term = _t0.AddDays(10);
        var first = AddPlanned("Кирпич", 10, term);
        AddPlanned("Кирпич", 5, term);

        Assert.False(Info(first).Available);
        Assert.Equal(15, Info(Obj("Кирпич")).Quantity);
    }

    [Fact]
    public void Плановые_с_разными_сроками_не_соединяются()
    {
        var first = AddPlanned("Кирпич", 10, _t0.AddDays(10));
        AddPlanned("Кирпич", 5, _t0.AddDays(20));

        var info = Info(first);
        Assert.True(info.Available);
        Assert.Equal(10, info.Quantity);
    }

    [Fact]
    public void Обязательства_с_одним_контрагентом_и_сроком_соединяются()
    {
        var petrov = _db.AddSubject("Петров", own: true);
        var term = _t0.AddDays(10);
        var sugar = Obligation("Сахар", 10, petrov, term);
        var other = Obligation("Сахар-песок", 5, petrov, term);

        Rename(other, "Сахар", 5, term);

        Assert.False(Info(sugar).Available);
        var merged = Info(Obj("Сахар"));
        Assert.Equal(15, merged.Quantity);
        Assert.Equal(petrov, merged.CounterpartyId);
        Assert.Equal(term, merged.ArrivalDate);
    }

    private int? Find(int subject, string name)
        => _db.Repo.FindCurrentObjectByCatalog(subject, CatalogRef(name), allowNegative: true);

    [Fact]
    public void Пары_с_одним_контрагентом_и_сроком_соединяются_у_обеих_сторон()
    {
        var petrov = _db.AddSubject("Петров", own: true);
        var term = _t0.AddDays(10);
        Obligation("Сахар", 10, petrov, term);
        var theirFirst = Find(petrov, "Сахар")!.Value;
        Obligation("Сахар", 5, petrov, term);

        var ours = Info(Obj("Сахар"));
        Assert.Equal(15, ours.Quantity);
        Assert.Equal(petrov, ours.CounterpartyId);

        Assert.False(Info(theirFirst).Available);
        var theirs = Info(Find(petrov, "Сахар")!.Value);
        Assert.Equal(-15, theirs.Quantity);
        Assert.Equal(_db.Me, theirs.CounterpartyId);
        Assert.Equal(term, theirs.ArrivalDate);
    }

    [Fact]
    public void Отрицательные_с_разными_сроками_не_соединяются()
    {
        var petrov = _db.AddSubject("Петров", own: true);
        Obligation("Сахар", 10, petrov, _t0.AddDays(10));
        var theirFirst = Find(petrov, "Сахар")!.Value;
        Obligation("Сахар", 5, petrov, _t0.AddDays(20));

        var info = Info(theirFirst);
        Assert.True(info.Available);
        Assert.Equal(-10, info.Quantity);
    }

    [Fact]
    public void Соединённая_пара_актуализируется_целиком()
    {
        var petrov = _db.AddSubject("Петров", own: true);
        var term = _t0.AddDays(10);
        var oursFirst = Obligation("Сахар", 10, petrov, term);
        Obligation("Сахар", 5, petrov, term);
        var oursMerged = Obj("Сахар");
        Assert.NotEqual(oursFirst, oursMerged);

        // Минус Петрова (соединённый) берём ДО появления у него наличия: поиск по названию
        // отдаёт фактический объект раньше планового.
        var theirMinus = Info(Find(petrov, "Сахар")!.Value);
        Assert.Equal(-15, theirMinus.Quantity);

        var stock = Moment();
        _db.Repo.AddObjectsWithMerge(petrov, null, stock,
            new[] { new ObjectAddData(CatalogRef("Сахар"), stock, 15, null, null) }, NoValues, NoValues);

        _db.Repo.ActualizeNegativePlan(theirMinus.Id, out var pairMissing);

        Assert.False(pairMissing);
        Assert.False(Info(oursMerged).Available);      // наше ожидание исполнено целиком
        var got = Info(Obj("Сахар"));
        Assert.False(got.Planned);
        Assert.Equal(15, got.Quantity);
    }

    [Fact]
    public void Плановые_выбытия_с_одним_сроком_соединяются()
    {
        var term = _t0.AddDays(10);
        _db.Repo.RegisterPlannedDeparture(_db.Me, "Сахар", 0, 3m, term, null);
        var first = Obj("Сахар");
        _db.Repo.RegisterPlannedDeparture(_db.Me, "Сахар", 0, 4m, term, null);

        Assert.False(Info(first).Available);
        Assert.Equal(-7, Info(Obj("Сахар")).Quantity);
    }

    [Fact]
    public void Плановая_часть_после_разделения_соединяется_с_прежним_тёзкой()
    {
        var term = _t0.AddDays(10);
        AddPlanned("Половина", 2, term);
        var brick = AddPlanned("Кирпич", 10, term);

        _db.Repo.SplitObjectElementary(brick,
            new[] { new SplitPartInput("Кирпич", 3, null, null), new SplitPartInput("Половина", 7, null, null) },
            Moment(), term, null, NoValues, NoValues, NoValues, byCount: true);

        var half = Info(Obj("Половина"));
        Assert.True(half.Planned);
        Assert.Equal(9, half.Quantity);
        Assert.Equal(3, Info(Obj("Кирпич")).Quantity);
    }

    [Fact]
    public void Обязательства_с_разными_контрагентами_не_соединяются()
    {
        var petrov = _db.AddSubject("Петров", own: true);
        var sidorov = _db.AddSubject("Сидоров", own: true);
        var term = _t0.AddDays(10);
        var sugar = Obligation("Сахар", 10, petrov, term);
        var other = Obligation("Сахар-песок", 5, sidorov, term);

        Rename(other, "Сахар", 5, term);

        var info = Info(sugar);
        Assert.True(info.Available);
        Assert.Equal(10, info.Quantity);
    }
}
