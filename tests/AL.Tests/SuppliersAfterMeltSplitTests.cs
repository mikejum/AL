using System;
using System.Collections.Generic;
using System.Linq;
using AL.Data;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТЫ ПОЛЬЗОВАТЕЛЯ № 53–54 (17.09.2026). Поставщики.
/// Получены от поставщика весовой А (2 кг) и штучный Б (4 шт.), сплавлены в В, от В отделён Г.
/// № 53: В — весовой (6 кг), отрезан Г (3 кг).
/// № 54: В — штучный (6 шт.), отделён Г (3 шт.).
/// Ожидание: у В и у Г поставщик тот же, М = 1, К = 2 — доля поставленного по мере делившегося
/// объекта (решение пользователя, 17.09.2026; количество бывает дробным). Штучный сплав несёт и
/// массу частей: «Разделить» раздаёт её пропорционально количеству, как окно.
/// </summary>
public sealed class SuppliersAfterMeltSplitTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public SuppliersAfterMeltSplitTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
    }

    public void Dispose() => _db.Dispose();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private ExchangeSideInput Side(DateTime moment) => new(moment, moment, null, NoValues, NoValues, NoValues);

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = name });

    private int Obj(string name)
        => _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
           ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");

    /// <summary>Получить А (2 кг) и Б (4 шт.) от поставщика и сплавить в В.</summary>
    private void ReceiveAndMelt(int? qty, double? mass)
    {
        var supplier = _db.AddSubject("Поставщик");
        var moment = Moment();
        _db.Repo.ReceiveObjects(_db.Me, supplier,
            new[] { new PlannedExchangeItem("А", 1, 2m), new PlannedExchangeItem("Б", 0, 4m) }, Side(moment));

        moment = Moment();
        _db.Repo.MergeObjectParts(
            new[]
            {
                new MergePartInput(Obj("А"), WholeObject: true, null, null, null),
                new MergePartInput(Obj("Б"), WholeObject: true, null, null, null)
            },
            moment, moment, "В", new Dictionary<string, object?>(), null,
            NoValues, NoValues, NoValues, mix: true, newSum: null, newQty: qty, newMass: mass);
    }

    private SupplierRow Report(string name)
    {
        var result = _db.Repo.GetObjectSuppliers(Obj(name));
        _out.WriteLine($"«{name}»: количествам можно верить – {result.QuantityKnown}");
        foreach (var s in result.Suppliers)
        {
            _out.WriteLine($"  {s.Name}\tК={s.QuantityText}\tМ={s.Mass?.ToString("0.####") ?? "?"}\t{s.Reason}");
        }

        var row = Assert.Single(result.Suppliers);
        Assert.Equal("Поставщик", row.Name);
        return row;
    }

    [Fact]
    public void Тест53_весовой_В_отрезан_Г()
    {
        ReceiveAndMelt(qty: null, mass: 6d);

        var moment = Moment();
        _db.Repo.SplitObjectElementary(Obj("В"),
            new[] { new SplitPartInput("В", null, 3d, null), new SplitPartInput("Г", null, 3d, null) },
            moment, moment, null, NoValues, NoValues, NoValues);

        var rows = new[] { "В", "Г" }.Select(n => (n, Report(n))).ToList();
        foreach (var (name, row) in rows)
        {
            Assert.Equal(1d, row.Mass);
            Assert.Equal(2, row.Quantity);
        }
    }

    [Fact]
    public void Тест54_штучный_В_отделён_Г()
    {
        ReceiveAndMelt(qty: 6, mass: null);

        var moment = Moment();
        _db.Repo.SplitObjectElementary(Obj("В"),
            new[] { new SplitPartInput("В", 3, 1d, null), new SplitPartInput("Г", 3, 1d, null) },
            moment, moment, null, NoValues, NoValues, NoValues, byCount: true);

        var rows = new[] { "В", "Г" }.Select(n => (n, Report(n))).ToList();
        foreach (var (name, row) in rows)
        {
            Assert.Equal(1d, row.Mass);
            Assert.Equal(2, row.Quantity);
        }
    }

    [Fact]
    public void Тест54_дробное_количество_у_трети_кучи()
    {
        ReceiveAndMelt(qty: 6, mass: null);

        var moment = Moment();
        _db.Repo.SplitObjectElementary(Obj("В"),
            new[] { new SplitPartInput("В", 4, 1.3333d, null), new SplitPartInput("Г", 2, 0.6667d, null) },
            moment, moment, null, NoValues, NoValues, NoValues, byCount: true);

        // Г — треть кучи: 4 шт. × 1/3 поставленного Б — дробное количество (решение пользователя).
        var row = Report("Г");
        Assert.Equal(4d / 3d, row.Quantity!.Value, 4);
        Assert.Equal("1,3333", row.QuantityText.Replace('.', ','));
    }
}
