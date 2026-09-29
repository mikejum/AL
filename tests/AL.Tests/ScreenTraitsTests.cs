using System;
using System.Collections.Generic;
using System.Linq;
using AL.Data;
using Xunit;

namespace AL.Tests;

/// <summary>
/// СНЯТИЕ ЧТЕНИЙ «Составной»/«Сложный» ИЗ «ОБЪЕКТОВ», ШАГ 1 (решение пользователя, 11.09.2026):
/// экраны и отчёты берут признаки из эталона названия.
/// </summary>
public sealed class ScreenTraitsTests : IDisposable
{
    private readonly TestBase _db;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public ScreenTraitsTests() => _db = new TestBase();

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

    private void Add(string name, int qty)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null) }, NoValues, NoValues);
    }

    /// <summary>«Ящик» (составной, из «Гвоздя» и «Доски») и отдельный «Гвоздь».</summary>
    private void Build()
    {
        Add("Гвоздь", 1);
        Add("Доска", 1);
        var moment = Moment();
        _db.Repo.MergeObjectParts(
            new[] { "Гвоздь", "Доска" }.Select(s => new MergePartInput(Obj(s), WholeObject: true, null, null, null)).ToList(),
            moment, moment, "Ящик", new Dictionary<string, object?>(), null,
            NoValues, NoValues, NoValues, mix: false, newSum: null, newQty: 1, newMass: null);
        Add("Гвоздь", 3);
    }

    [Fact]
    public void Признаки_в_таблице_экрана_по_эталону_приходят_как_да_нет()
    {
        Build();

        var dt = _db.Repo.Query(
            $"SELECT so.[Название], {ObjectTraits.CompositeSql("so")} AS [Составной], " +
            $"{ObjectTraits.ComplexSql("so")} AS [Сложный] " +
            "FROM [Объекты] AS o INNER JOIN [Справочник объектов] AS so ON o.[Объект] = so.[ID] " +
            "WHERE o.[Дата выбытия] IS NULL",
            Array.Empty<object?>());
        ObjectTraits.FlagColumnsToBool(dt);

        Assert.Equal(typeof(bool), dt.Columns["Составной"]!.DataType);
        Assert.Equal(1, dt.Columns["Составной"]!.Ordinal);   // место прежнее
        var box = dt.Rows.Cast<System.Data.DataRow>().Single(r => (string)r["Название"] == "Ящик");
        var nail = dt.Rows.Cast<System.Data.DataRow>().Single(r => (string)r["Название"] == "Гвоздь");
        Assert.True((bool)box["Составной"]);
        Assert.False((bool)nail["Составной"]);
        Assert.False((bool)nail["Сложный"]);
    }

    [Fact]
    public void Справочник_объектов_берёт_составность_из_эталона()
    {
        Build();

        var traits = _db.Repo.GetCatalogObjectTraits();
        Assert.Equal(1, traits[CatalogRef("Ящик")].Composite);
        Assert.Equal(0, traits[CatalogRef("Гвоздь")].Composite);
        Assert.Equal(0, traits[CatalogRef("Гвоздь")].Complex);
    }

    [Fact]
    public void Отбор_составных_в_остатках_и_оборотах_по_эталону()
    {
        Build();

        var nameKey = new CharacteristicKey("Объект", "Название");
        var column = CharacteristicKey.ColumnKey(nameKey.Category, nameKey.Name);

        var composite = _db.Repo.GetBalanceData(new[] { _db.Me }, _t0.AddDays(1), new[] { nameKey },
            planned: null, composite: true);
        var names = composite.Rows.Cast<System.Data.DataRow>().Select(r => r[column]?.ToString()).Distinct().ToList();
        Assert.Contains("Ящик", names);
        Assert.DoesNotContain("Гвоздь", names);

        var elementary = _db.Repo.GetBalanceData(new[] { _db.Me }, _t0.AddDays(1), new[] { nameKey },
            planned: null, composite: false);
        var others = elementary.Rows.Cast<System.Data.DataRow>().Select(r => r[column]?.ToString()).Distinct().ToList();
        Assert.Contains("Гвоздь", others);
        Assert.DoesNotContain("Ящик", others);
    }
}
