using System;
using System.Collections.Generic;
using System.Linq;
using AL.Data;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// СВОЙСТВА НОВОГО НАЗВАНИЯ ЗАДАЁТ ПОЛЬЗОВАТЕЛЬ (решение пользователя, 11.09.2026): «Добавить»,
/// плановое выбытие по названию, «Изменить» (исключение — может объявить составным, но не понижает),
/// запись в «Справочнике объектов», составной из одной части в «Составных частях», число частей для
/// «Разобрать».
/// </summary>
public sealed class TraitChoiceTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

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

    private ObjectTraitValues Etalon(string name) => _db.Repo.GetObjectTraits(CatalogRef(name));

    private void Add(string name, int? qty = null, double? mass = null, ObjectTraitValues traits = default)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, mass, null, Traits: traits) },
            NoValues, NoValues);
    }

    private void Modify(string name, int qty, string newName, ObjectTraitValues traits)
    {
        var moment = Moment();
        _db.Repo.ModifyObjects(
            new[] { new ModifyObjectInput(Obj(name), qty, 0d, 0m, Name: newName, Traits: traits) },
            moment, moment, null, NoValues, NoValues, NoValues);
    }

    private void Merge(string result, params string[] sources)
    {
        var moment = Moment();
        _db.Repo.MergeObjectParts(
            sources.Select(s => new MergePartInput(Obj(s), WholeObject: true, null, null, null)).ToList(),
            moment, moment, result, new Dictionary<string, object?>(), null,
            NoValues, NoValues, NoValues, mix: false, newSum: null, newQty: 1, newMass: null);
    }

    [Fact]
    public void Добавить_составной_записывает_составной_и_сложный()
    {
        Add("Шкаф", qty: 1, traits: new ObjectTraitValues(0, 2, 0));

        Assert.Equal(new ObjectTraitValues(1, 2, 2), Etalon("Шкаф"));
        Assert.True(_db.Repo.GetObjectsInfo(new[] { Obj("Шкаф") })[0].Composite);
    }

    [Fact]
    public void Добавить_без_выбора_записывает_элементарный_и_простой()
    {
        Add("Гвоздь", qty: 1);

        Assert.Equal(new ObjectTraitValues(1, 1, 1), Etalon("Гвоздь"));
    }

    [Fact]
    public void Добавить_к_составному_названию_без_выбора_берёт_эталон()
    {
        Add("Шкаф", qty: 1, traits: new ObjectTraitValues(0, 2, 0));
        Add("Шкаф", qty: 1);

        Assert.Equal(2, _db.Repo.GetObjectsInfo(new[] { Obj("Шкаф") })[0].Quantity);
    }

    [Fact]
    public void Формат_выбранный_при_нулевом_количестве_записывается()
    {
        Add("Образец", qty: 0, traits: new ObjectTraitValues(1, 0, 0));

        Assert.Equal(1, Etalon("Образец").Format);
    }

    [Fact]
    public void Плановое_выбытие_нового_названия_записывает_выбранное()
    {
        _db.Repo.RegisterPlannedDeparture(_db.Me, "Сейф", 0, 1m, _t0.AddDays(5), null, null, null,
            new ObjectTraitValues(0, 2, 0));

        Assert.Equal(new ObjectTraitValues(1, 2, 2), Etalon("Сейф"));
    }

    [Fact]
    public void Изменить_объявляет_элементарный_составным_из_одной_части()
    {
        Add("Доска", qty: 1);

        Modify("Доска", 1, "Полка", new ObjectTraitValues(0, 2, 0));

        Assert.Equal(new ObjectTraitValues(1, 2, 2), Etalon("Полка"));

        // «Составные части»: единственная часть — прежний объект.
        var tree = _db.Repo.GetObjectHistory(Obj("Полка"), forward: false, 12, new[] { 3 });
        Assert.NotNull(tree);
        var part = Assert.Single(tree!.Children);
        Assert.Equal("Доска", part.Name.Trim());

        // «Разобрать» такой объект не берёт.
        Assert.Equal(0, _db.Repo.CountDisassemblyParts(Obj("Полка")));
    }

    [Fact]
    public void Изменить_не_делает_составной_элементарным()
    {
        Add("Гвоздь", qty: 1);
        Add("Доска", qty: 1);
        Merge("Ящик", "Гвоздь", "Доска");

        var error = Record.Exception(() => Modify("Ящик", 1, "Короб", new ObjectTraitValues(0, 1, 1)));

        Assert.IsType<AutoMergeStructureException>(error);
        Assert.Equal(2, _db.Repo.CountDisassemblyParts(Obj("Ящик")));
    }

    [Fact]
    public void Добавленный_составной_частей_не_имеет()
    {
        Add("Шкаф", qty: 1, traits: new ObjectTraitValues(0, 2, 0));

        Assert.Equal(0, _db.Repo.CountDisassemblyParts(Obj("Шкаф")));
    }

    [Fact]
    public void Справочник_пишет_только_неизвестные_свойства()
    {
        var id = CatalogRef("Стол");

        _db.Repo.SetObjectTraitsIfUnknown(id, new ObjectTraitValues(0, 2, 0));
        Assert.Equal(new ObjectTraitValues(0, 2, 2), _db.Repo.GetObjectTraits(id));

        _db.Repo.SetObjectTraitsIfUnknown(id, new ObjectTraitValues(1, 1, 1));
        Assert.Equal(new ObjectTraitValues(1, 2, 2), _db.Repo.GetObjectTraits(id));
        Assert.Equal(new ObjectTraitValues(1, 2, 2), _db.Repo.GetObjectTraitsByName("Стол"));
    }

    [Fact]
    public void Справочник_не_делает_простое_название_составным()
    {
        var id = CatalogRef("Пыль");
        _db.Repo.SetObjectTraitsIfUnknown(id, new ObjectTraitValues(0, 0, 1));

        var error = Record.Exception(() => _db.Repo.SetObjectTraitsIfUnknown(id, new ObjectTraitValues(0, 2, 0)));

        Assert.IsType<AutoMergeStructureException>(error);
    }

    [Fact]
    public void Поля_свойств_составной_запирает_сложный_а_понижение_не_предлагается()
    {
        var add = new ObjectTraitFields();
        add.Structure.IconValue = 2;
        Assert.Equal(2, add.Values.Matter);
        Assert.True(add.Matter.IsReadOnly);

        // «СОСТАВНОЙ» И «СЛОЖНЫЙ» НЕ РЕДАКТИРУЮТСЯ (решение пользователя, 14.09.2026): нижняя
        // граница запирает поле на своём значении — понизить его нечем, в том числе «не известен».
        var modify = new ObjectTraitFields(new[] { 1, 2 }, new ObjectTraitValues(0, 2, 2));
        Assert.True(modify.Structure.IsReadOnly);
        Assert.True(modify.Matter.IsReadOnly);
        Assert.Equal(new ObjectTraitValues(0, 2, 2), modify.Values);
        Assert.DoesNotContain(modify.Format.TraitChoices!, c => c.Value == 3);

        modify.SetEtalon(new ObjectTraitValues(1, 2, 2));
        Assert.True(modify.Format.IsReadOnly);
        Assert.True(modify.Structure.IsReadOnly);

        // Новое название: формат прежнего названия сброшен в «не известен», а Сч/Вщ заперты по-прежнему.
        modify.SetEtalon(default);
        Assert.False(modify.Format.IsReadOnly);
        Assert.True(modify.Structure.IsReadOnly);
        Assert.Equal(new ObjectTraitValues(0, 2, 2), modify.Values);

        // Нижней границы нет (элементарный простой) — поля открыты.
        var open = new ObjectTraitFields(new[] { 1, 2 }, new ObjectTraitValues(0, 0, 0));
        Assert.False(open.Structure.IsReadOnly);
        Assert.False(open.Matter.IsReadOnly);
    }
}
