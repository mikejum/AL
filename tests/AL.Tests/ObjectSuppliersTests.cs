using System;
using System.Collections.Generic;
using System.Linq;
using AL.Data;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ОТЧЁТ «ПОСТАВЩИКИ ОБЪЕКТА» (сценарий пользователя, 10.09.2026).
///
/// Получены объекты А (количество 4) от контрагента АА и Б (масса 3) от контрагента ББ.
/// А переименован в В. От Б отрезан Г (масса 1). В сплавлен с Д (масса 4) в Е (масса 5).
/// От Е отрезана половина. Затем Е, Б и Ж (количество 1) собраны в З.
/// Спрашивается состав поставщиков объекта З.
/// </summary>
public sealed class ObjectSuppliersTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public ObjectSuppliersTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
    }

    public void Dispose() => _db.Dispose();

    /// <summary>Каждой операции — свой момент, по возрастанию: так история читается однозначно.</summary>
    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private ExchangeSideInput Side(DateTime moment)
        => new(moment, moment, null, NoValues, NoValues, NoValues);

    /// <summary>Номер записи справочника объектов по названию (заводит, если её ещё нет).</summary>
    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = name });

    /// <summary>Текущий объект субъекта по названию.</summary>
    private int Obj(string name)
        => _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
           ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");

    /// <summary>«Добавить» один объект (в сценарии так появляются Д и Ж — ничьи, без поставщика).</summary>
    private void Add(string name, int? qty = null, double? mass = null)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, mass, null) },
            NoValues, NoValues);
    }

    /// <summary>«Получить» объект от контрагента (тип: 0 — количество, 1 — масса).</summary>
    private void Receive(string name, int type, decimal magnitude, int counterparty)
    {
        var moment = Moment();
        _db.Repo.ReceiveObjects(_db.Me, counterparty,
            new[] { new PlannedExchangeItem(name, type, magnitude) }, Side(moment));
    }

    [Fact]
    public void Поставщики_объекта_З()
    {
        // ---- контрагенты ----
        var aa = _db.AddSubject("АА");
        var bb = _db.AddSubject("ББ");

        // ---- 1. получены А (4 шт.) от АА и Б (3 кг) от ББ ----
        Receive("А", type: 0, magnitude: 4m, counterparty: aa);
        Receive("Б", type: 1, magnitude: 3m, counterparty: bb);

        // ---- 2. А переименован в В ----
        var moment = Moment();
        _db.Repo.ModifyObjects(
            new[] { new ModifyObjectInput(Obj("А"), Quantity: 4, Mass: null, Sum: null, Name: "В") },
            moment, moment, null, NoValues, NoValues, NoValues);

        // ---- 3. от Б отрезан Г (1 кг): у Б остаётся 2 кг ----
        moment = Moment();
        _db.Repo.SplitObjectElementary(Obj("Б"),
            new[]
            {
                new SplitPartInput("Б", null, 2d, null),
                new SplitPartInput("Г", null, 1d, null)
            },
            moment, moment, null, NoValues, NoValues, NoValues);

        // ---- 4. В сплавлен с Д (4 кг) в Е (5 кг) ----
        Add("Д", mass: 4d);
        moment = Moment();
        _db.Repo.MergeObjectParts(
            new[]
            {
                new MergePartInput(Obj("В"), WholeObject: true, null, null, null),
                new MergePartInput(Obj("Д"), WholeObject: true, null, null, null)
            },
            moment, moment, "Е", new Dictionary<string, object?>(), null,
            NoValues, NoValues, NoValues, mix: true, newSum: null, newQty: null, newMass: 5d);

        // ---- 5. от Е отрезана половина (2,5 кг остаётся под именем Е) ----
        moment = Moment();
        _db.Repo.SplitObjectElementary(Obj("Е"),
            new[]
            {
                new SplitPartInput("Е", null, 2.5d, null),
                new SplitPartInput("Е-половина", null, 2.5d, null)
            },
            moment, moment, null, NoValues, NoValues, NoValues);

        // ---- 6. Е, Б и Ж (1 шт.) собраны в З ----
        Add("Ж", qty: 1);
        moment = Moment();
        _db.Repo.MergeObjectParts(
            new[]
            {
                new MergePartInput(Obj("Е"), WholeObject: true, null, null, null),
                new MergePartInput(Obj("Б"), WholeObject: true, null, null, null),
                new MergePartInput(Obj("Ж"), WholeObject: true, null, null, null)
            },
            moment, moment, "З", new Dictionary<string, object?>(), null,
            NoValues, NoValues, NoValues, mix: false, newSum: null, newQty: 1, newMass: 4.5d);

        // ---- что показывает отчёт ----
        var result = _db.Repo.GetObjectSuppliers(Obj("З"));

        _out.WriteLine("Количествам можно верить: " + result.QuantityKnown);
        foreach (var s in result.Suppliers)
        {
            _out.WriteLine($"{s.Name}\tК={s.QuantityText}\tМ={s.Mass?.ToString("0.####") ?? "?"}\tпо обязательству={s.ByObligation}");
        }

        // Ожидание пользователя: поставщиков двое — АА (через А → В → Е) и ББ (через Б).
        Assert.Equal(new[] { "АА", "ББ" }, result.Suppliers.Select(s => s.Name).OrderBy(n => n).ToArray());
    }
}
