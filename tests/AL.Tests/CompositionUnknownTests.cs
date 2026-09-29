using System;
using System.Collections.Generic;
using System.Linq;
using AL.Data;
using AL.Services;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// НЕИЗВЕСТНОЕ В ВЕЩЕСТВЕННОМ СОСТАВЕ (решение пользователя, 17.09.2026). Ноль не годится там,
/// где доля не установлена: ноль читается как «вещества нет». Правила:
/// • вещество известно, а доля нет – вопрос в числовом измерителе;
/// • состав известен не полностью – строка из вопросительных знаков.
/// Проверяются три случая:
/// а) у части нет меры источника (от весового объекта отрезана штучная часть);
/// б) объект объявлен сложным при добавлении, вещества не указаны (строка-вопрос).
/// </summary>
[Collection("Настройки программы")]
public sealed class CompositionUnknownTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 4, 1, 10, 0, 0);
    private readonly bool _wasSingleUnit = UserSettings.Current.CompositionForSingleUnit;
    private int _step;

    public CompositionUnknownTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        UserSettings.Current.CompositionForSingleUnit = false;
    }

    public void Dispose()
    {
        UserSettings.Current.CompositionForSingleUnit = _wasSingleUnit;
        _db.Dispose();
    }

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Obj(string name)
        => _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
           ?? throw new InvalidOperationException($"объекта «{name}» нет");

    private void Add(string name, int qty = 0, double? mass = null, ObjectTraitValues traits = default)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, mass, null, null, traits) }, NoValues, NoValues);
    }

    /// <summary>Сплав «Сплав» из А (2 кг) и Б (3 кг): сложный объект с известными веществами.</summary>
    private void MeltAB(double? resultMass)
    {
        Add("А", mass: 2d);
        Add("Б", mass: 3d);
        var moment = Moment();
        _db.Repo.MergeObjectParts(
            new[]
            {
                new MergePartInput(Obj("А"), WholeObject: true, null, null, null),
                new MergePartInput(Obj("Б"), WholeObject: true, null, null, null)
            },
            moment, moment, "Сплав", new Dictionary<string, object?>(), null,
            NoValues, NoValues, NoValues, mix: true, newSum: null, newQty: null, newMass: resultMass);
    }

    private MaterialComposition Composition(string name, string what)
    {
        var result = _db.Repo.GetMaterialComposition(Obj(name));
        _out.WriteLine($"{what}: состав полон – {result.Complete}, количествам можно верить – {result.QuantityKnown}");
        foreach (var p in result.Parts)
        {
            _out.WriteLine($"  «{p.Name}»\tК={p.QuantityText}\tМ={p.MassText}");
        }

        return result;
    }

    // ================= а) часть без меры источника =================

    [Fact]
    public void Штучная_часть_весового_объекта_доли_неизвестны()
    {
        MeltAB(resultMass: 5d);

        // От весового сплава отрезана ШТУЧНАЯ часть: меры источника (массы) у неё нет.
        var moment = Moment();
        _db.Repo.SplitObjectElementary(Obj("Сплав"),
            new[]
            {
                new SplitPartInput("Сплав", null, 4d, null),
                new SplitPartInput("Кусок", 1, null, null)
            },
            moment, moment, null, NoValues, NoValues, NoValues);

        var result = Composition("Кусок", "а) штучная часть весового");

        // Вещества названы, а доли не установлены – вопросы, а не нули.
        Assert.Equal(new[] { "А", "Б" }, result.Parts.Select(p => p.Name).OrderBy(n => n).ToArray());
        Assert.All(result.Parts, p => Assert.Equal("?", p.MassText));
    }

    // ================= б) состав известен не полностью =================

    [Fact]
    public void Сложный_объект_без_указанных_веществ_состав_неполон()
    {
        // Объект объявлен СЛОЖНЫМ при добавлении: из чего он состоит, Системе никто не говорил.
        Add("Бронза", mass: 4d, traits: new ObjectTraitValues(ObjectTraits.Unknown, ObjectTraits.Unknown, 2));

        var result = Composition("Бронза", "б) сложный объект без веществ");

        Assert.False(result.Complete, "состав объявлен полным, хотя веществ никто не указывал");
    }
}
