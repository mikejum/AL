using System;
using System.Collections.Generic;
using System.Linq;
using AL.Data;
using AL.Services;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// СОСТАВ МНОЖЕСТВЕННОГО ОБЪЕКТА (тесты пользователя № 24–25, 14.09.2026).
/// Добавлены объекты 1–4. Соединены попарно: 1 и 2 — в 1-2, 3 и 4 — в 3-4. 1-2 переименован в 5,
/// затем 3-4 переименован в 5 — авто-соединение. Смотрится состав объекта 5:
/// а) для множественного объекта в целом — объекты 1–4;
/// б) для единичного объекта, метод ФИФО — объекты 1 и 2;
/// в) для единичного объекта, метод ЛИФО — объекты 3 и 4.
/// № 24 — «Вещественный состав», № 25 — «Составные части».
/// </summary>
[Collection("Настройки программы")]
public sealed class MultipleObjectCompositionTests : IDisposable
{
    /// <summary>Те же обрывы, что у окна «Составные части» (ComplectViewModel.StopOperations).</summary>
    private static readonly int[] StopOperations = { 3, 4, 6, 7, 8 };

    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;
    private readonly bool _wasSingleUnit;
    private readonly string _wasMethod;

    public MultipleObjectCompositionTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        _wasSingleUnit = UserSettings.Current.CompositionForSingleUnit;
        _wasMethod = UserSettings.Current.WriteOffMethod;
    }

    public void Dispose()
    {
        UserSettings.Current.CompositionForSingleUnit = _wasSingleUnit;
        UserSettings.Current.WriteOffMethod = _wasMethod;
        _db.Dispose();
    }

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private static string N(int i) => $"Объект {i}";

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Obj(string name)
        => _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
           ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");

    private void Add(string name)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, 1, null, null) }, NoValues, NoValues);
    }

    private void Merge(string first, string second, string result)
    {
        var moment = Moment();
        _db.Repo.MergeObjectParts(
            new[] { new MergePartInput(Obj(first), true, null, null, null), new MergePartInput(Obj(second), true, null, null, null) },
            moment, moment, result, new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: false, newSum: null, newQty: 1, newMass: null);
    }

    private void Rename(string name, string newName)
    {
        var moment = Moment();
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(Obj(name), 1, null, null, newName) },
            moment, moment, null, NoValues, NoValues, NoValues);
    }

    /// <summary>Сценарий пользователя; возвращает объект 5 (2 шт.).</summary>
    private int Five()
    {
        foreach (var i in Enumerable.Range(1, 4))
        {
            Add(N(i));
        }

        Merge(N(1), N(2), "Объект 1-2");
        Merge(N(3), N(4), "Объект 3-4");
        Rename("Объект 1-2", N(5));
        Rename("Объект 3-4", N(5));

        var five = Obj(N(5));
        Assert.Equal(2, _db.Repo.GetObjectsInfo(new[] { five })[0].Quantity);   // авто-соединение состоялось
        return five;
    }

    private void Setup(bool singleUnit, string method)
    {
        UserSettings.Current.CompositionForSingleUnit = singleUnit;
        UserSettings.Current.WriteOffMethod = method;
    }

    public static IEnumerable<object[]> Cases => new[]
    {
        new object[] { false, Lots.Fifo, "Объект 1, Объект 2, Объект 3, Объект 4" },   // а) в целом
        new object[] { true, Lots.Fifo, "Объект 1, Объект 2" },                          // б) единичный, ФИФО
        new object[] { true, Lots.Lifo, "Объект 3, Объект 4" },                          // в) единичный, ЛИФО
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Тест24_вещественный_состав_объекта_5(bool singleUnit, string method, string expected)
    {
        var five = Five();
        Setup(singleUnit, method);

        var composition = _db.Repo.GetMaterialComposition(five);
        var names = string.Join(", ", composition.Parts.Select(p => p.Name.Trim()).OrderBy(n => n));
        _out.WriteLine($"вещественный состав: {names}");

        Assert.Equal(expected, names);

        // Дерево — про объект 5 под нынешним названием, а не про его прежнее «я» (уточнение 14.09.2026).
        Assert.Equal(N(5), composition.Tree?.Name.Trim());
    }

    private void Dump(ObjectHistoryItem item, int level = 0)
    {
        _out.WriteLine($"{new string(' ', level * 2)}{item.Name} ({item.Quantity}) — операция {item.OperationNumber}");
        foreach (var c in item.Children)
        {
            Dump(c, level + 1);
        }
    }

    private static IEnumerable<ObjectHistoryItem> Descendants(ObjectHistoryItem item)
        => item.Children.SelectMany(c => new[] { c }.Concat(Descendants(c)));

    [Theory]
    [MemberData(nameof(Cases))]
    public void Тест25_составные_части_объекта_5(bool singleUnit, string method, string expected)
    {
        var five = Five();
        Setup(singleUnit, method);

        // Тот же вызов, что у окна «Составные части» (ComplectViewModel.Load).
        var tree = _db.Repo.GetObjectHistory(five, forward: false,
            UserSettings.ClampTreeDepth(UserSettings.Current.TreeDepth), StopOperations);
        Assert.NotNull(tree);
        Dump(tree!);

        // УТОЧНЕНО ПОЛЬЗОВАТЕЛЕМ (14.09.2026): штуки кучи, у которых есть состав, уровня не образуют —
        // под объектом 5 сразу его части; у единичного объекта верхний узел — «Объект 5 (1)».
        Assert.Equal(N(5), tree!.Name.Trim());
        Assert.Equal(singleUnit ? 1 : 2, tree.Quantity);
        var parts = string.Join(", ", tree.Children.Select(d => d.Name.Trim()).OrderBy(n => n));
        Assert.Equal(expected, parts);
        Assert.All(tree.Children, c => Assert.Empty(c.Children));
    }
}
