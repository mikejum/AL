using System;
using System.Collections.Generic;
using System.Data.OleDb;
using AL.Data;
using AL.Services;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ЧАСТИ РАЗРЕЗАННОГО ОБЪЕКТА НАСЛЕДУЮТ ЦЕНУ, ЕСЛИ ИЗМЕРИТЕЛЬ СОХРАНЁН (тест 80, решение
/// пользователя, 23.09.2026). Найдено пользователем: «Жаркое» (весовое, сложное, цена от сплавления)
/// разрезано на две порции с новыми названиями – у порций цены нет, хотя цена за килограмм у них
/// та же, что у целого (Помощь, «Разрезать», п. 4, так и обещает). Прежде разрезание не писало
/// цену вовсе – из-за штучного случая: шкаф в 1 шт. ценой 5000, разрезанный на «Шкаф» и «Дверцу»,
/// давал два объекта по 5000. Правило теперь: цена исходного переносится части того же измерителя
/// (масса → масса, номинал → номинал, количество → количество при «Разделить»), и только если
/// сумма таких частей не превышает исходной величины; иначе (шкаф + дверца) цены нет.
/// </summary>
[Collection("Настройки программы")]
public sealed class SplitInheritsPriceTests : IDisposable
{
    private readonly TestBase _db;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;
    private readonly bool _wasAutoPrice;

    public SplitInheritsPriceTests()
    {
        _db = new TestBase();
        AppClock.UseSystemTime = true;
        _wasAutoPrice = UserSettings.Current.AutoPrice;
        UserSettings.Current.AutoPrice = true;
    }

    public void Dispose()
    {
        UserSettings.Current.AutoPrice = _wasAutoPrice;
        _db.Dispose();
    }

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private object? Scalar(string sql, params object[] args)
    {
        using var conn = new OleDbConnection($"Provider={_db.DbOptions.Provider};Data Source={_db.DbOptions.Path}");
        conn.Open();
        using var cmd = new OleDbCommand(sql, conn);
        foreach (var a in args)
        {
            cmd.Parameters.AddWithValue("?", a);
        }

        var v = cmd.ExecuteScalar();
        return v is DBNull ? null : v;
    }

    private void Run(string sql, params object[] args)
    {
        using var conn = new OleDbConnection($"Provider={_db.DbOptions.Provider};Data Source={_db.DbOptions.Path}");
        conn.Open();
        using var cmd = new OleDbCommand(sql, conn);
        foreach (var a in args)
        {
            cmd.Parameters.AddWithValue("?", a);
        }

        cmd.ExecuteNonQuery();
    }

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = name });

    private int Obj(string name)
        => _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
           ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");

    private void Add(string name, int? qty = null, double? mass = null, decimal? sum = null)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, mass, sum) }, NoValues, NoValues);
    }

    /// <summary>Цена, вписанная пользователем: справочник и строка архива без ссылки на блок.</summary>
    private void UserPrice(string name, decimal price)
    {
        Run($"UPDATE [{PriceCatalog.OwnerTable}] SET [{PriceCatalog.Price}] = ? WHERE [ID] = ?", price, CatalogRef(name));
        _db.Repo.ArchivePrice(name, price, null, null, Moment());
    }

    private decimal? CatalogPrice(string name)
        => Scalar($"SELECT [{PriceCatalog.Price}] FROM [{PriceCatalog.OwnerTable}] WHERE [ID] = ?", CatalogRef(name)) is { } v
            ? Convert.ToDecimal(v) : null;

    private int LastBlock() => Convert.ToInt32(Scalar("SELECT MAX([ID]) FROM [Операционные блоки]"));

    private int ArchiveRowsOfBlock(int block)
        => Convert.ToInt32(Scalar($"SELECT COUNT(*) FROM [{PriceCatalog.Archive}] WHERE [{PriceCatalog.Block}] = ?", block));

    private void Split(string source, bool byCount, params SplitPartInput[] parts)
    {
        var moment = Moment();
        _db.Repo.SplitObjectElementary(Obj(source), parts, moment, moment, null,
            NoValues, NoValues, NoValues, byCount: byCount);
    }

    /// <summary>Сценарий пользователя: жаркое сплавлено из картошки и лука, затем разрезано на порции.</summary>
    [Fact]
    public void Разрезание_весового_части_наследуют_цену_исходного()
    {
        Add("Картошка", mass: 2d);
        UserPrice("Картошка", 30m);
        Add("Лук", mass: 1d);
        UserPrice("Лук", 40m);

        var moment = Moment();
        _db.Repo.MergeObjectParts(
            new[]
            {
                new MergePartInput(Obj("Картошка"), true, null, null, null),
                new MergePartInput(Obj("Лук"), true, null, null, null),
            },
            moment, moment, "Жаркое", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: true, newSum: null, newQty: null, newMass: 3d);
        var whole = CatalogPrice("Жаркое");
        Assert.NotNull(whole);
        Assert.Equal(100m / 3m, whole!.Value, 3);   // (2·30 + 1·40) / 3 кг

        Split("Жаркое", byCount: false,
            new SplitPartInput("Жаркое порция 1", null, 1.5d, null),
            new SplitPartInput("Жаркое порция 2", null, 1.5d, null));

        Assert.Equal(whole, CatalogPrice("Жаркое порция 1"));
        Assert.Equal(whole, CatalogPrice("Жаркое порция 2"));
        Assert.Equal(2, ArchiveRowsOfBlock(LastBlock()));   // обе строки со ссылкой на блок – отмена уберёт
    }

    [Fact]
    public void Разделение_по_количеству_отделённая_штука_наследует_цену()
    {
        Add("Стол", qty: 2);
        UserPrice("Стол", 5000m);

        Split("Стол", byCount: true,
            new SplitPartInput("Стол", 1, null, null),
            new SplitPartInput("Столик", 1, null, null));

        Assert.Equal(5000m, CatalogPrice("Столик"));
        Assert.Equal(5000m, CatalogPrice("Стол"));
        Assert.Equal(1, ArchiveRowsOfBlock(LastBlock()));   // прежнее название не переоценивается
    }

    /// <summary>Штуки не сохранились (1 → 1 + 1): цена целого части не принадлежит.</summary>
    [Fact]
    public void Разрезание_штучного_без_сохранения_количества_цены_не_даёт()
    {
        Add("Шкаф", qty: 1);
        UserPrice("Шкаф", 5000m);

        Split("Шкаф", byCount: false,
            new SplitPartInput("Шкаф", 1, null, null),
            new SplitPartInput("Дверца", 1, null, null));

        Assert.Null(CatalogPrice("Дверца"));
        Assert.Equal(5000m, CatalogPrice("Шкаф"));
        Assert.Equal(0, ArchiveRowsOfBlock(LastBlock()));
    }

    /// <summary>Штучная часть весового объекта: измеритель другой, цена за килограмм ей не подходит.</summary>
    [Fact]
    public void Часть_другого_измерителя_цены_не_получает()
    {
        Add("Фарш", mass: 3d);
        UserPrice("Фарш", 500m);

        Split("Фарш", byCount: false,
            new SplitPartInput("Фарш остаток", null, 2d, null),
            new SplitPartInput("Котлета", 1, null, null));

        Assert.Equal(500m, CatalogPrice("Фарш остаток"));
        Assert.Null(CatalogPrice("Котлета"));
        Assert.Equal(1, ArchiveRowsOfBlock(LastBlock()));
    }
}
