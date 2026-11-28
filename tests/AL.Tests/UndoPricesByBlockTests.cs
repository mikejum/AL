using System.Data;
using AL.Data;
using AL.Services;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// «ОТМЕНИТЬ» УБИРАЕТ ЦЕНЫ СВОЕГО БЛОКА — ПО ССЫЛКЕ (решение пользователя, 13.09.2026). Прежде
/// удалялись строки архива по названию и моменту (все не раньше регистрации отменяемой операции):
/// задевались вписанные пользователем позже, а название, у которого есть и другие объекты, не
/// убиралось вовсе. Теперь удаляются ровно строки отменяемых блоков, а действующие цена и
/// коэффициенты справочника берутся из последней уцелевшей строки (нет её — пусто).
/// </summary>
[Collection("Настройки программы")]
public sealed class UndoPricesByBlockTests : IDisposable
{
    private const string Currency = "RUB";

    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;
    private readonly bool _wasAutoPrice;

    public UndoPricesByBlockTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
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

    private OleDbConnection Open()
    {
        var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        return conn;
    }

    private void Run(string sql, params object[] args)
    {
        using var conn = Open();
        using var cmd = new OleDbCommand(sql, conn);
        foreach (var a in args)
        {
            cmd.Parameters.AddWithValue("?", a);
        }

        cmd.ExecuteNonQuery();
    }

    private object? Scalar(string sql, params object[] args)
    {
        using var conn = Open();
        using var cmd = new OleDbCommand(sql, conn);
        foreach (var a in args)
        {
            cmd.Parameters.AddWithValue("?", a);
        }

        var v = cmd.ExecuteScalar();
        return v is DBNull ? null : v;
    }

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = name });

    private int Add(int subject, string name, int? qty = null, double? mass = null, decimal? sum = null)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(subject, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, mass, sum) }, NoValues, NoValues);
        return _db.Repo.FindCurrentObjectByCatalog(subject, CatalogRef(name), allowNegative: true)
               ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");
    }

    private void MarkMoney(string name)
    {
        CatalogRef(name);

        // «Валюта» – столбец самого справочника объектов (решение пользователя, 05.10.2026).
        _db.Repo.SetObjectCurrency(name, Currency);
    }

    /// <summary>Цена, вписанная пользователем: справочник и строка архива без ссылки.</summary>
    private void UserPrice(string name, decimal price, DateTime moment)
    {
        Run($"UPDATE [{PriceCatalog.OwnerTable}] SET [{PriceCatalog.Price}] = ? WHERE [ID] = ?", price, CatalogRef(name));
        _db.Repo.ArchivePrice(name, price, FactorValues.Empty, moment);
    }

    private decimal? CatalogPrice(string name)
        => Scalar($"SELECT [{PriceCatalog.Price}] FROM [{PriceCatalog.OwnerTable}] WHERE [ID] = ?", CatalogRef(name)) is { } v
            ? Convert.ToDecimal(v) : null;

    private int ArchiveRowsOfBlock(int block)
        => Convert.ToInt32(Scalar($"SELECT COUNT(*) FROM [{PriceCatalog.Archive}] WHERE [{PriceCatalog.Block}] = ?", block));

    private int UserOperationOf(int block)
        => Convert.ToInt32(Scalar("SELECT TOP 1 [ID] FROM [Операции] WHERE [Блок] = ? AND [Создание] = 0 ORDER BY [ID]", block));

    private int LastBlock() => Convert.ToInt32(Scalar("SELECT MAX([ID]) FROM [Операционные блоки]"));

    /// <summary>Купить 5 болтов за 100 рублей у чужого: цена болта 20, строка со ссылкой на блок.</summary>
    private int BuyBolts()
    {
        MarkMoney("Рубль");
        var rubles = Add(_db.Me, "Рубль", sum: 100m);
        var seller = _db.AddSubject("Пётр");
        var reg = Moment();
        _db.Repo.ExchangeWithoutSync(_db.Me, seller, new[] { new MergePartInput(rubles, true, null, null, null) },
            new ExchangeSideInput(reg, reg, null, NoValues, NoValues, NoValues),
            new[] { new PlannedExchangeItem("Болт", 0, 5m) },
            new ExchangeSideInput(reg, reg, null, NoValues, NoValues, NoValues), Currency);

        var block = LastBlock();
        Assert.Equal(20m, CatalogPrice("Болт"));
        Assert.True(ArchiveRowsOfBlock(block) > 0);
        return block;
    }

    [Fact]
    public void Отмена_покупки_убирает_её_цену_и_возвращает_прежнюю_хотя_болты_есть_и_другие()
    {
        // Болты уже были, и цена им задана руками: название живёт и без покупки.
        Add(_db.Me, "Болт", qty: 3);
        UserPrice("Болт", 15m, Moment());

        var block = BuyBolts();
        _db.Repo.UndoOperation(UserOperationOf(block), null, NoValues, AppClock.Now);

        Assert.Equal(0, ArchiveRowsOfBlock(block));
        Assert.Equal(15m, CatalogPrice("Болт"));
    }

    [Fact]
    public void Цена_пользователя_вписанная_после_операции_при_отмене_остаётся()
    {
        var block = BuyBolts();
        UserPrice("Болт", 18m, AppClock.Now);      // вписана руками уже после покупки

        _db.Repo.UndoOperation(UserOperationOf(block), null, NoValues, AppClock.Now);

        Assert.Equal(0, ArchiveRowsOfBlock(block));
        Assert.Equal(18m, CatalogPrice("Болт"));
        Assert.Equal(18m, Convert.ToDecimal(Scalar(
            $"SELECT TOP 1 [{PriceCatalog.Price}] FROM [{PriceCatalog.Archive}] WHERE [{PriceCatalog.Owner}] = 'Болт' ORDER BY [ID] DESC")));
    }

    [Fact]
    public void Отмена_сборки_убирает_коэффициент_записанный_по_вопросу()
    {
        var bolts = Add(_db.Me, "Болт", qty: 5);
        var sand = Add(_db.Me, "Песок", mass: 10d);
        var moment = Moment();
        // 13.10.2026: коэффициенты с количеством – у пар; окно откладывает пару «Болт → Смесь» (масса на штуку:
        // (13 − 10) ÷ 5 = 0,6), операция пишет её своей транзакцией со ссылкой на свой блок.
        _db.Repo.StagePairFactor(bolts, "Болт", "Смесь", Factors.QtyMass, 0.6d);
        var block = _db.Repo.MergeObjectParts(
            new[] { new MergePartInput(bolts, true, null, null, null), new MergePartInput(sand, true, null, null, null) },
            moment, moment, "Смесь", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: true, newSum: null, newQty: 0, newMass: 13d);
        Assert.Equal(0.6d, _db.Repo.PairFactor("Болт", "Смесь", Factors.QtyMass)!.Value, 6);
        Assert.Contains(_db.Repo.GetPairFactorArchive(Factors.QtyMass).Rows.Cast<DataRow>(),
            r => r[PairFactors.Block] is int b && b == block);

        _db.Repo.UndoOperation(UserOperationOf(block), null, NoValues, AppClock.Now);

        Assert.Equal(0, ArchiveRowsOfBlock(block));
        Assert.Null(_db.Repo.PairFactor("Болт", "Смесь", Factors.QtyMass));
        Assert.Empty(_db.Repo.GetPairFactorArchive(Factors.QtyMass).Rows);
    }
}
