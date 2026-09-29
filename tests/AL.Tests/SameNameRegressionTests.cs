using System;
using System.Collections.Generic;
using AL.Data;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ПРОВЕРКА, ЧТО ЗАПРЕТ НЕ МЕШАЕТ ОБЫЧНОМУ. Правило единства одноимённых распространили на
/// выбывших тёзок (11.09.2026), а через то же место проходят все операции, создающие объекты, —
/// значит, надо убедиться, что законное по-прежнему проходит.
/// </summary>
public sealed class SameNameRegressionTests : IDisposable
{
    private readonly TestBase _db;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public SameNameRegressionTests() => _db = new TestBase();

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

    private void Add(string name, int? qty = null, double? mass = null)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, mass, null) },
            NoValues, NoValues);
    }

    [Fact]
    public void Одноимённые_с_тем_же_измерителем_соединяются()
    {
        Add("Песок", mass: 10d);
        Add("Песок", mass: 5d);

        var info = _db.Repo.GetObjectsInfo(new[] { Obj("Песок") })[0];
        Assert.Equal(15d, info.Mass ?? 0d, 3);
    }

    [Fact]
    public void Разрезание_оставляет_прежнее_название_части()
    {
        Add("Песок", mass: 10d);

        var moment = Moment();
        _db.Repo.SplitObjectElementary(Obj("Песок"),
            new[]
            {
                new SplitPartInput("Песок", null, 6d, null),
                new SplitPartInput("Песок в мешке", null, 4d, null)
            },
            moment, moment, null, NoValues, NoValues, NoValues);

        Assert.Equal(6d, _db.Repo.GetObjectsInfo(new[] { Obj("Песок") })[0].Mass ?? 0d, 3);
        Assert.Equal(4d, _db.Repo.GetObjectsInfo(new[] { Obj("Песок в мешке") })[0].Mass ?? 0d, 3);
    }

    [Fact]
    public void Переименование_в_свободное_название_проходит()
    {
        Add("Цистерна", qty: 5);

        var moment = Moment();
        _db.Repo.ModifyObjects(
            new[] { new ModifyObjectInput(Obj("Цистерна"), Quantity: 5, Mass: null, Sum: null, Name: "Бочка") },
            moment, moment, null, NoValues, NoValues, NoValues);

        Assert.Equal(5, _db.Repo.GetObjectsInfo(new[] { Obj("Бочка") })[0].Quantity ?? 0);
    }

    [Fact]
    public void Сплавление_весовых_в_новое_название_проходит()
    {
        Add("Медь", mass: 3d);
        Add("Олово", mass: 1d);

        var moment = Moment();
        _db.Repo.MergeObjectParts(
            new[]
            {
                new MergePartInput(Obj("Медь"), WholeObject: true, null, null, null),
                new MergePartInput(Obj("Олово"), WholeObject: true, null, null, null)
            },
            moment, moment, "Бронза", new Dictionary<string, object?>(), null,
            NoValues, NoValues, NoValues, mix: true, newSum: null, newQty: null, newMass: 4d);

        var bronze = _db.Repo.GetObjectsInfo(new[] { Obj("Бронза") })[0];
        Assert.Equal(4d, bronze.Mass ?? 0d, 3);
        Assert.True(bronze.Complex);
    }
}
