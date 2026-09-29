using System;
using System.Collections.Generic;
using System.Linq;
using AL.Data;
using AL.Services;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// МЕТОДЫ ФИФО–ЛИФО (тест пользователя № 26, 14.09.2026).
/// В разное время добавлены объекты 1–4 (по 1 шт.). Соединены попарно: 1 и 2 — в 1-2, 3 и 4 — в 3-4
/// (по 1 шт.). 1-2 переименован в 5, затем 3-4 — в 5: авто-соединение, объектов 5 стало 2 шт. Одна штука
/// изъята и удалена. У оставшейся смотрят «Составные части»:
/// а) ФИФО — осталась штука из 3-4 (части 3 и 4);
/// б) ЛИФО — осталась штука из 1-2 (части 1 и 2).
/// </summary>
[Collection("Настройки программы")]
public sealed class WriteOffMethodCompositionTests : IDisposable
{
    /// <summary>Те же обрывы, что у окна «Составные части» (ComplectViewModel.StopOperations).</summary>
    private static readonly int[] StopOperations = { 3, 4, 6, 7, 8 };

    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;
    private readonly bool _wasSingleUnit;
    private readonly string _wasMethod;

    public WriteOffMethodCompositionTests(ITestOutputHelper output)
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

    /// <summary>«В разное время»: каждое действие на час позже предыдущего.</summary>
    private DateTime Moment() => _t0.AddHours(++_step);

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

    private void Dump(ObjectHistoryItem item, int level = 0)
    {
        _out.WriteLine($"{new string(' ', level * 2)}{item.Name} ({item.Quantity}) — операция {item.OperationNumber}");
        foreach (var c in item.Children)
        {
            Dump(c, level + 1);
        }
    }

    [Theory]
    [InlineData("ФИФО", false, "Объект 3, Объект 4")]   // а)
    [InlineData("ФИФО", true, "Объект 3, Объект 4")]
    [InlineData("ЛИФО", false, "Объект 1, Объект 2")]   // б)
    [InlineData("ЛИФО", true, "Объект 1, Объект 2")]
    public void Тест26_после_удаления_штуки_остаётся_штука_по_методу(string method, bool singleUnit, string expected)
    {
        Assert.Contains(method, new[] { Lots.Fifo, Lots.Lifo });
        UserSettings.Current.WriteOffMethod = method;
        UserSettings.Current.CompositionForSingleUnit = singleUnit;

        foreach (var i in Enumerable.Range(1, 4))
        {
            Add(N(i));
        }

        Merge(N(1), N(2), "Объект 1-2");
        Merge(N(3), N(4), "Объект 3-4");
        Rename("Объект 1-2", N(5));
        Rename("Объект 3-4", N(5));
        Assert.Equal(2, _db.Repo.GetObjectsInfo(new[] { Obj(N(5)) })[0].Quantity);

        // Изъяли одну штуку и удалили.
        var moment = Moment();
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(Obj(N(5)), WholeObject: false, 1, null, null) },
            moment, moment, null, NoValues, NoValues);

        var rest = Obj(N(5));
        Assert.Equal(1, _db.Repo.GetObjectsInfo(new[] { rest })[0].Quantity);

        // «Составные части» оставшейся штуки — тот же вызов, что у окна (ComplectViewModel.Load).
        var tree = _db.Repo.GetObjectHistory(rest, forward: false,
            UserSettings.ClampTreeDepth(UserSettings.Current.TreeDepth), StopOperations);
        Assert.NotNull(tree);
        Dump(tree!);

        Assert.Equal(N(5), tree!.Name.Trim());
        Assert.Equal(expected, string.Join(", ", tree.Children.Select(c => c.Name.Trim()).OrderBy(n => n)));
    }
}
