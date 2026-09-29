using System;
using System.Collections.Generic;
using System.Linq;
using AL.Data;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// СВОЙСТВА НАЗВАНИЯ В ЭТАЛОНЕ (решение пользователя, 11.09.2026): формат (Фт), составность (Сч)
/// и вещественность (Вщ) записаны в «Справочнике объектов» при первом воплощении названия и
/// дальше не меняются; каждый новый объект сверяется с эталоном.
/// </summary>
public sealed class ObjectTraitsTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public ObjectTraitsTests(ITestOutputHelper output)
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

    private ObjectTraitValues Traits(string name) => _db.Repo.GetObjectTraits(CatalogRef(name));

    private void Assemble(string result, params string[] sources)
    {
        var moment = Moment();
        _db.Repo.MergeObjectParts(
            sources.Select(s => new MergePartInput(Obj(s), WholeObject: true, null, null, null)).ToList(),
            moment, moment, result, new Dictionary<string, object?>(), null,
            NoValues, NoValues, NoValues, mix: false, newSum: null, newQty: 1, newMass: null);
    }

    [Fact]
    public void Первая_запись_заполняет_эталон()
    {
        Assert.True(Traits("Гвоздь").IsEmpty);   // название заведено, объектов нет — всё «не известен»

        Add("Гвоздь", qty: 10);
        Add("Песок", mass: 5d);
        Assemble("Ящик", "Гвоздь", "Песок");

        Assert.Equal(new ObjectTraitValues(1, 1, 1), Traits("Гвоздь"));   // штучный, элементарный, простой
        Assert.Equal(new ObjectTraitValues(2, 1, 1), Traits("Песок"));    // весовой, элементарный, простой
        Assert.Equal(new ObjectTraitValues(1, 2, 2), Traits("Ящик"));     // штучный, составной, сложный
    }

    [Fact]
    public void Эталон_запрещает_смену_формата_даже_когда_объектов_нет()
    {
        Add("Мука", mass: 2d);

        var moment = Moment();
        _db.Repo.DeleteObjectParts(
            new[] { new MergePartInput(Obj("Мука"), WholeObject: true, null, null, null) },
            moment, moment, null, NoValues, NoValues);

        var error = Record.Exception(() => Add("Мука", qty: 3));
        _out.WriteLine(error is null ? "ПРОШЛО" : error.GetType().Name + ": " + error.Message);

        Assert.IsType<AutoMergeStructureException>(error);
        Assert.Equal(2, Traits("Мука").Format);
    }

    [Fact]
    public void Название_из_одних_отменённых_объектов_освобождается()
    {
        Add("Опечатка", mass: 1d);

        var created = _db.Repo.FindCreatingOperationOf(Obj("Опечатка"))
                      ?? throw new InvalidOperationException("не найдена операция-создатель");
        var target = _db.Repo.ResolveUndoOperation(created, out _);
        _db.Repo.UndoOperation(target, null, NoValues, Moment());

        Assert.True(_db.Repo.ResetObjectTraitsIfOnlyUndone(CatalogRef("Опечатка")));
        Assert.True(Traits("Опечатка").IsEmpty);

        Add("Опечатка", qty: 1);   // теперь можно завести заново — штучным
        Assert.Equal(1, Traits("Опечатка").Format);
    }

    [Fact]
    public void Используемое_название_не_освобождается()
    {
        Add("Болт", qty: 1);

        Assert.False(_db.Repo.ResetObjectTraitsIfOnlyUndone(CatalogRef("Болт")));
        Assert.Equal(new ObjectTraitValues(1, 1, 1), Traits("Болт"));
    }

    [Fact]
    public void Части_разрезанного_составного_сложные()
    {
        Add("Гвоздь", qty: 1);
        Add("Доска", qty: 1);
        Assemble("Ящик", "Гвоздь", "Доска");

        var moment = Moment();
        _db.Repo.SplitObjectElementary(Obj("Ящик"),
            new[]
            {
                new SplitPartInput("Крышка", 1, null, null),
                new SplitPartInput("Короб", 1, null, null)
            },
            moment, moment, null, NoValues, NoValues, NoValues);

        Assert.Equal(new ObjectTraitValues(1, 1, 2), Traits("Крышка"));   // элементарный, но сложный
        Assert.Equal(new ObjectTraitValues(1, 1, 2), Traits("Короб"));
    }

    [Fact]
    public void Разрезанный_составной_не_может_оставить_название()
    {
        Add("Гвоздь", qty: 1);
        Add("Доска", qty: 1);
        Assemble("Ящик", "Гвоздь", "Доска");

        var moment = Moment();
        var error = Record.Exception(() => _db.Repo.SplitObjectElementary(Obj("Ящик"),
            new[]
            {
                new SplitPartInput("Ящик", 1, null, null),
                new SplitPartInput("Короб", 1, null, null)
            },
            moment, moment, null, NoValues, NoValues, NoValues));
        _out.WriteLine(error is null ? "ПРОШЛО" : error.GetType().Name + ": " + error.Message);

        Assert.IsType<AutoMergeStructureException>(error);
    }

    [Fact]
    public void Свойства_названия_скрыты_из_справочника()
    {
        var columns = _db.Repo.GetColumnNames("Справочник объектов");

        Assert.DoesNotContain(columns, c => ObjectTraits.IsTrait(c));
        Assert.True(_db.Repo.CharacteristicNameExists("Фт"));   // имя занято, завести такое поле нельзя
    }
}
