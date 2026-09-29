using System;
using System.Collections.Generic;
using AL.Data;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ЕДИНСТВО ОДНОИМЁННЫХ ОБЪЕКТОВ: числовой формат принадлежит НАЗВАНИЮ, а не держателю.
/// Ошибка пользователя от 11.09.2026: собрал штучную «Цистерну» и весовой «Сахарный песок»,
/// назвал результат «Сахарный песок» — и весовой объект оказался зарегистрирован штучным
/// (у составного результата количество 1).
/// </summary>
public sealed class MergeNameFormatTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public MergeNameFormatTests(ITestOutputHelper output)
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

    [Fact]
    public void Сборка_не_вправе_сменить_формат_одноимённому_объекту()
    {
        Add("Цистерна", qty: 5);
        Add("Сахарный песок", mass: 10d);

        var moment = Moment();
        var parts = new[]
        {
            new MergePartInput(Obj("Цистерна"), WholeObject: true, null, null, null),
            new MergePartInput(Obj("Сахарный песок"), WholeObject: true, null, null, null)
        };

        // Результат сборки — ВСЕГДА ОДНА ШТУКА (составной объект), и назвать его именем
        // весового «Сахарного песка» нельзя: под этим названием измеритель уже другой.
        var error = Record.Exception(() => _db.Repo.MergeObjectParts(
            parts, moment, moment, "Сахарный песок", new Dictionary<string, object?>(), null,
            NoValues, NoValues, NoValues, mix: false, newSum: null, newQty: 1, newMass: null));

        _out.WriteLine(error is null
            ? "операция ПРОШЛА (ошибки нет)"
            : error.GetType().Name + ": " + error.Message);

        Assert.IsType<AutoMergeStructureException>(error);
    }

    [Fact]
    public void Правило_действует_и_для_плановых_объектов()
    {
        // Весовой «Сахарный песок» заведён и тут же израсходован сборкой под другим названием:
        // живого тёзки не осталось, но измеритель за названием закреплён.
        Add("Цистерна", qty: 5);
        Add("Сахарный песок", mass: 10d);

        var moment = Moment();
        _db.Repo.MergeObjectParts(
            new[]
            {
                new MergePartInput(Obj("Цистерна"), WholeObject: true, null, null, null),
                new MergePartInput(Obj("Сахарный песок"), WholeObject: true, null, null, null)
            },
            moment, moment, "Цистерна с песком", new Dictionary<string, object?>(), null,
            NoValues, NoValues, NoValues, mix: false, newSum: null, newQty: 1, newMass: null);

        // ПЛАНОВЫЙ объект под тем же названием и с другим измерителем — тот же запрет:
        // момент операции позже момента регистрации, значит объект плановый.
        var reg = Moment();
        var future = reg.AddDays(7);
        var error = Record.Exception(() => _db.Repo.AddObjectsWithMerge(_db.Me, null, future,
            new[] { new ObjectAddData(CatalogRef("Сахарный песок"), future, 3, null, null) },
            NoValues, NoValues));

        _out.WriteLine(error is null
            ? "плановый объект ПРОШЁЛ (ошибки нет)"
            : error.GetType().Name + ": " + error.Message);

        Assert.IsType<AutoMergeStructureException>(error);
    }

    [Fact]
    public void Сборка_под_новым_названием_проходит()
    {
        Add("Цистерна", qty: 5);
        Add("Сахарный песок", mass: 10d);

        var moment = Moment();
        var parts = new[]
        {
            new MergePartInput(Obj("Цистерна"), WholeObject: true, null, null, null),
            new MergePartInput(Obj("Сахарный песок"), WholeObject: true, null, null, null)
        };

        _db.Repo.MergeObjectParts(parts, moment, moment, "Цистерна с песком",
            new Dictionary<string, object?>(), null,
            NoValues, NoValues, NoValues, mix: false, newSum: null, newQty: 1, newMass: null);

        var made = _db.Repo.GetObjectsInfo(new[] { Obj("Цистерна с песком") })[0];
        Assert.Equal(1, made.Quantity);
        Assert.True(made.Composite);
    }
}
