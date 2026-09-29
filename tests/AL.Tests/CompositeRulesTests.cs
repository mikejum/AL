using System;
using System.Collections.Generic;
using System.Linq;
using AL.Data;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ЭТАП 2 (решения пользователя, 11.09.2026): составной объект берётся только целиком; остаток
/// разложения из одного вещества — само вещество, авто-соединяемое с тёзкой.
/// </summary>
public sealed class CompositeRulesTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public CompositeRulesTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
    }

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

    private void Merge(string result, bool mix, int? newQty, double? newMass, params string[] sources)
    {
        var moment = Moment();
        _db.Repo.MergeObjectParts(
            sources.Select(s => new MergePartInput(Obj(s), WholeObject: true, null, null, null)).ToList(),
            moment, moment, result, new Dictionary<string, object?>(), null,
            NoValues, NoValues, NoValues, mix: mix, newSum: null, newQty: newQty, newMass: newMass);
    }

    [Fact]
    public void Часть_кучи_составных_по_количеству_берётся()
    {
        // Два одинаковых ящика — куча из двух составных объектов. Изъять из неё один ящик —
        // деление кучи, а не разрезание: каждая штука остаётся составной (замечание пользователя).
        Add("Гвоздь", qty: 1);
        Add("Доска", qty: 1);
        Merge("Ящик", mix: false, newQty: 1, newMass: null, "Гвоздь", "Доска");
        Add("Гвоздь", qty: 1);
        Add("Доска", qty: 1);
        Merge("Ящик", mix: false, newQty: 1, newMass: null, "Гвоздь", "Доска");
        Assert.Equal(2, _db.Repo.GetObjectsInfo(new[] { Obj("Ящик") })[0].Quantity);

        var moment = Moment();
        _db.Repo.DeleteObjectParts(
            new[] { new MergePartInput(Obj("Ящик"), WholeObject: false, 1, null, null) },
            moment, moment, null, NoValues, NoValues);

        var left = _db.Repo.GetObjectsInfo(new[] { Obj("Ящик") })[0];
        Assert.Equal(1, left.Quantity);
        Assert.True(left.Composite);
    }

    [Fact]
    public void Составной_при_изъятии_части_не_режется()
    {
        // Весовой составной объект: часть массы у него — это разрезание.
        Add("Мешок", qty: 1);
        Add("Зерно", mass: 5d);
        Merge("Мешок с зерном", mix: false, newQty: 0, newMass: 6d, "Мешок", "Зерно");

        var moment = Moment();
        var error = Record.Exception(() => _db.Repo.DeleteObjectParts(
            new[] { new MergePartInput(Obj("Мешок с зерном"), WholeObject: false, null, 2d, null) },
            moment, moment, null, NoValues, NoValues));
        _out.WriteLine(error is null ? "ПРОШЛО" : error.GetType().Name + ": " + error.Message);

        Assert.IsType<AutoMergeStructureException>(error);
        Assert.Equal(6d, _db.Repo.GetObjectsInfo(new[] { Obj("Мешок с зерном") })[0].Mass ?? 0d, 3);   // не тронуто
    }

    [Fact]
    public void Часть_элементарного_берётся_как_прежде()
    {
        Add("Гвоздь", qty: 5);

        var moment = Moment();
        _db.Repo.DeleteObjectParts(
            new[] { new MergePartInput(Obj("Гвоздь"), WholeObject: false, 2, null, null) },
            moment, moment, null, NoValues, NoValues);

        Assert.Equal(3, _db.Repo.GetObjectsInfo(new[] { Obj("Гвоздь") })[0].Quantity);
    }

    [Fact]
    public void Остаток_из_одного_вещества_сливается_с_тёзкой()
    {
        Add("Медь", mass: 3d);
        Add("Олово", mass: 1d);
        Merge("Бронза", mix: true, newQty: null, newMass: 4d, "Медь", "Олово");
        Add("Олово", mass: 2d);   // отдельная куча олова — будущий тёзка остатка

        var moment = Moment();
        _db.Repo.DecomposeObject(Obj("Бронза"),
            new[]
            {
                new DecomposePartInput(CatalogRef("Медь"), "Медь", 3d, null, Chosen: true),
                new DecomposePartInput(CatalogRef("Олово"), "Олово", 1d, null, Chosen: false)
            },
            new MergePartInput(Obj("Бронза"), WholeObject: true, null, null, null),
            null, moment, moment, null, NoValues, NoValues, NoValues);

        // Олово-остаток слился с имевшейся кучей: одна куча массой 1 + 2.
        Assert.Equal(3d, _db.Repo.GetObjectsInfo(new[] { Obj("Олово") })[0].Mass ?? 0d, 3);
        Assert.Equal(new ObjectTraitValues(2, 1, 1), _db.Repo.GetObjectTraits(CatalogRef("Олово")));
    }
}
