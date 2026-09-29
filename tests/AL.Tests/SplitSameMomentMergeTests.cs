using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 90 (найдено пользователем, 25.09.2026). ЧАСТЬ, ОТДЕЛЁННАЯ В ТУ ЖЕ МИНУТУ ДРУГОЙ ОПЕРАЦИЕЙ,
/// – ТЁЗКА, И С НЕЙ НАДО СОЕДИНЯТЬСЯ. «Разделить» дважды подряд под одним «Новое название» давало
/// два одноимённых объекта: авто-соединение частей искало тёзок «строго раньше по дате создания»,
/// а обе операции легли в одну минуту. Исключаться должны только объекты самого блока (части
/// одной операции), а не всё, что создано в ту же минуту.
/// </summary>
public sealed class SplitSameMomentMergeTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;

    public SplitSameMomentMergeTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        AppClock.UseSystemTime = true;
    }

    public void Dispose() => _db.Dispose();

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private static DateTime Now() { var n = DateTime.Now; return new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, n.Second); }

    private int Add(string name, int qty)
    {
        var m = Now().AddMinutes(-3);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m,
            new[] { new ObjectAddData(CatalogRef(name), m, qty, (double?)null, (decimal?)null) }, NoValues, NoValues);
        return _db.LiveObjectIds().Max();
    }

    /// <summary>Текущие объекты субъекта: название и количество.</summary>
    private List<(string Name, int Qty)> Live()
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds())
            .Select(i => (i.Name.Trim(), i.Quantity ?? 0))
            .OrderBy(x => x.Item1).ThenBy(x => x.Item2)
            .ToList();

    private int ObjectNamed(string name)
        => _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: false)
           ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");

    /// <summary>«Разделить» по количеству одним моментом: часть под новым названием и остаток под прежним.</summary>
    private void Divide(int source, string sourceName, int takeQty, int restQty, DateTime moment)
        => _db.Repo.SplitObjectElementary(source,
            new[]
            {
                new SplitPartInput("Новое название", takeQty, null, null),
                new SplitPartInput(sourceName, restQty, null, null),
            },
            moment, moment, null, NoValues, NoValues, NoValues, byCount: true);

    [Fact]
    public void Второе_разделение_в_ту_же_минуту_соединяется_с_первой_частью()
    {
        var axe = Add("Топор", 10);
        var moment = Now();

        Divide(axe, "Топор", 1, 9, moment);
        _out.WriteLine($"после 1-го: {string.Join(", ", Live().Select(x => $"{x.Name} {x.Qty}"))}");

        Divide(ObjectNamed("Топор"), "Топор", 1, 8, moment);
        _out.WriteLine($"после 2-го: {string.Join(", ", Live().Select(x => $"{x.Name} {x.Qty}"))}");

        var live = Live();
        var named = live.Where(x => x.Name == "Новое название").ToList();
        Assert.True(named.Count == 1, $"«Новое название» осталось в {named.Count} объектах, а должно быть одно (2 шт.)");
        Assert.Equal(2, named[0].Qty);
        Assert.Contains(("Топор", 8), live);

        // Части ОДНОЙ операции под одним названием по-прежнему не сливаются между собой.
        Divide(ObjectNamed("Топор"), "Топор", 3, 5, moment);
        var after = Live();
        _out.WriteLine($"после 3-го: {string.Join(", ", after.Select(x => $"{x.Name} {x.Qty}"))}");
        Assert.Single(after, x => x.Name == "Новое название" && x.Qty == 5);
        Assert.Contains(("Топор", 5), after);
    }
}
