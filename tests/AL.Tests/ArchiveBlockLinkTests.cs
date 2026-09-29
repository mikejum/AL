using System;
using System.Collections.Generic;
using System.Data;
using System.Data.OleDb;
using System.Linq;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ССЫЛКА «АРХИВА ЦЕН» НА БЛОК (решение пользователя, 13.09.2026). Строка, записанная
/// автоматически в результате блока, ссылается на него; вписанная пользователем — пусто, и ручная
/// правка автоматической строки ссылку снимает. Проверяются все пути автоматической записи:
/// «Добавить» (стирание лишнего коэффициента), обмен на деньги — чужой без синхронизации,
/// плановый по названиям, свой фактический и плановый, «Собрать» (цена нового названия),
/// «Изменить» (цена нового названия).
/// </summary>
[Collection("Настройки программы")]
public sealed class ArchiveBlockLinkTests : IDisposable
{
    private const string Currency = "RUB";

    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;
    private readonly bool _wasAutoPrice;
    private readonly string _wasCurrency;

    public ArchiveBlockLinkTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        AppClock.UseSystemTime = true;
        _wasAutoPrice = UserSettings.Current.AutoPrice;
        _wasCurrency = UserSettings.Current.MainCurrency;
        UserSettings.Current.AutoPrice = true;
        UserSettings.Current.MainCurrency = Currency;
    }

    public void Dispose()
    {
        UserSettings.Current.AutoPrice = _wasAutoPrice;
        UserSettings.Current.MainCurrency = _wasCurrency;
        _db.Dispose();
    }

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private sealed class Dialog : IDialogService
    {
        public void ShowMessage(string message, string title = "AL") { }
        public void ShowError(string message, string title = "Ошибка") { }
        public bool Confirm(string message, string title = "Подтверждение") => true;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private sealed class Shell : IShellHost
    {
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) => true;
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    // ---------------- данные ----------------

    private OleDbConnection Open()
    {
        var conn = new OleDbConnection($"Provider={_db.DbOptions.Provider};Data Source={_db.DbOptions.Path}");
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

    /// <summary>Действующая цена названия в справочнике (для автоцены «Собрать»/«Изменить»).</summary>
    private void SetCatalogPrice(string name, decimal price)
        => Run($"UPDATE [{PriceCatalog.OwnerTable}] SET [{PriceCatalog.Price}] = ? WHERE [ID] = ?", price, CatalogRef(name));

    private void MarkMoney(string name)
    {
        CatalogRef(name);
        var table = string.Empty;
        for (var attempt = 0; attempt < 3 && table.Length == 0; attempt++)
        {
            _db.Repo.EnsureObjectCurrencyField();
            using var probe = Open();
            using var find = new OleDbCommand(
                "SELECT [Таблица] FROM [Доп справочники] WHERE [Владелец] = 'Справочник объектов' AND [Поле] = 'Название'", probe);
            table = find.ExecuteScalar() is string t ? t : string.Empty;
        }

        Assert.False(table.Length == 0, "не удалось завести второй уровень «Названия» с «Валютой»");
        Run($"INSERT INTO [{table}] ([Название], [Валюта]) VALUES (?, ?)", name, Currency);
    }

    private int LastBlock()
    {
        using var conn = Open();
        using var cmd = new OleDbCommand("SELECT MAX([ID]) FROM [Операционные блоки]", conn);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    /// <summary>Строки архива названия: (ID, цена, ссылка на блок).</summary>
    private List<(int Id, decimal? Price, int? Block)> Archive(string name)
    {
        using var conn = Open();
        using var cmd = new OleDbCommand(
            $"SELECT [ID], [{PriceCatalog.Price}], [{PriceCatalog.Block}] FROM [{PriceCatalog.Archive}] WHERE [{PriceCatalog.Owner}] = ? ORDER BY [ID]", conn);
        cmd.Parameters.AddWithValue("?", name);
        using var r = cmd.ExecuteReader();
        var rows = new List<(int, decimal?, int?)>();
        while (r.Read())
        {
            rows.Add((Convert.ToInt32(r[0]), r[1] is DBNull ? null : Convert.ToDecimal(r[1]), r[2] is DBNull ? null : Convert.ToInt32(r[2])));
        }

        foreach (var row in rows)
        {
            _out.WriteLine($"«{name}»: строка {row.Item1}, цена {row.Item2?.ToString() ?? "пусто"}, блок {row.Item3?.ToString() ?? "пусто"}");
        }

        return rows;
    }

    /// <summary>Строка с ценой, записанная операцией, ссылается на её блок.</summary>
    private void AssertPriceLinked(string name, int block)
    {
        var priced = Archive(name).Where(a => a.Price is not null).ToList();
        Assert.NotEmpty(priced);
        Assert.All(priced, a => Assert.Equal(block, a.Block));
    }

    // ================= пути автоматической записи =================

    [Fact]
    public void Добавить_стирает_лишний_коэффициент_со_ссылкой()
    {
        // Название заведено заранее, с обоими коэффициентами — строки пользователя, без ссылки.
        CatalogRef("Болт");
        Assert.True(_db.Repo.SetNameFactor("Болт", toMass: true, 0.4d));
        Assert.True(_db.Repo.SetNameFactor("Болт", toMass: false, 2.5d));
        Assert.All(Archive("Болт"), a => Assert.Null(a.Block));

        Add(_db.Me, "Болт", qty: 5);   // первый объект: штучный — «М→К» бессмыслен

        var last = Archive("Болт").Last();
        Assert.Equal(LastBlock(), last.Block);
    }

    [Fact]
    public void Обмен_с_чужим_без_синхронизации()
    {
        MarkMoney("Рубль");
        var rubles = Add(_db.Me, "Рубль", sum: 100m);
        var seller = _db.AddSubject("Пётр");
        var reg = Moment();

        _db.Repo.ExchangeWithoutSync(_db.Me, seller, new[] { new MergePartInput(rubles, true, null, null, null) },
            new ExchangeSideInput(reg, reg, null, NoValues, NoValues, NoValues),
            new[] { new PlannedExchangeItem("Болт", 0, 5m) },
            new ExchangeSideInput(reg, reg, null, NoValues, NoValues, NoValues), Currency);

        AssertPriceLinked("Болт", LastBlock());
    }

    [Fact]
    public void Плановый_обмен_по_названиям()
    {
        MarkMoney("Рубль");
        var seller = _db.AddSubject("Пётр");
        var reg = Moment();
        var side = new ExchangeSideInput(reg, reg.AddDays(7), null, NoValues, NoValues, NoValues);

        _db.Repo.ExchangePlannedByNames(_db.Me, seller, new[] { new PlannedExchangeItem("Рубль", 2, 100m) },
            new[] { new PlannedExchangeItem("Болт", 0, 5m) }, side, side, 12, mainCurrency: Currency);

        AssertPriceLinked("Болт", LastBlock());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Обмен_со_своим(bool planned)
    {
        MarkMoney("Рубль");
        var own = _db.AddSubject("Павел", own: true);
        var rubles = Add(_db.Me, "Рубль", sum: 100m);
        var bolts = Add(own, "Болт", qty: 5);
        var reg = Moment();
        var side = new ExchangeSideInput(reg, planned ? reg.AddDays(7) : reg, null, NoValues, NoValues, NoValues);
        var given = new[] { new MergePartInput(rubles, true, null, null, null) };
        var taken = new[] { new MergePartInput(bolts, true, null, null, null) };

        if (planned)
        {
            _db.Repo.ExchangePlanned(_db.Me, own, given, taken, side, side, 12, Currency);
        }
        else
        {
            _db.Repo.ExchangeObjects(_db.Me, own, given, taken, side, side, 12, Currency);
        }

        AssertPriceLinked("Болт", LastBlock());
    }

    [Fact]
    public void Собрать_пишет_цену_нового_названия_со_ссылкой()
    {
        var bolts = Add(_db.Me, "Болт", qty: 5);
        var boards = Add(_db.Me, "Доска", qty: 2);
        SetCatalogPrice("Болт", 2m);
        SetCatalogPrice("Доска", 30m);
        var moment = Moment();

        var block = _db.Repo.MergeObjectParts(
            new[] { new MergePartInput(bolts, true, null, null, null), new MergePartInput(boards, true, null, null, null) },
            moment, moment, "Ящик", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: false, newSum: null, newQty: 1, newMass: null);

        Assert.Equal(LastBlock(), block);
        AssertPriceLinked("Ящик", block);
    }

    [Fact]
    public void Изменить_пишет_цену_нового_названия_со_ссылкой()
    {
        var bolts = Add(_db.Me, "Болт", qty: 5);
        SetCatalogPrice("Болт", 2m);
        var moment = Moment();

        var block = _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(bolts, 5, 0d, 0m, "Болт оцинкованный") },
            moment, moment, null, NoValues, NoValues, NoValues);

        Assert.Equal(LastBlock(), block);
        AssertPriceLinked("Болт оцинкованный", block);
    }

    // ================= записи пользователя =================

    [Fact]
    public void Запись_пользователя_без_ссылки_и_правка_снимает_ссылку()
    {
        // Вписанное в справочнике (путь ObjectsRefViewModel) — без ссылки.
        _db.Repo.ArchivePrice("Гайка", 3m, null, null, null);
        Assert.Null(Archive("Гайка").Single().Block);

        // Автоматическая строка, затем ручная правка её цены в окне архива.
        MarkMoney("Рубль");
        var rubles = Add(_db.Me, "Рубль", sum: 100m);
        var seller = _db.AddSubject("Пётр");
        var reg = Moment();
        _db.Repo.ExchangeWithoutSync(_db.Me, seller, new[] { new MergePartInput(rubles, true, null, null, null) },
            new ExchangeSideInput(reg, reg, null, NoValues, NoValues, NoValues),
            new[] { new PlannedExchangeItem("Болт", 0, 5m) },
            new ExchangeSideInput(reg, reg, null, NoValues, NoValues, NoValues), Currency);
        var auto = Archive("Болт").Single(a => a.Price is not null);
        Assert.NotNull(auto.Block);

        var window = PriceArchiveViewModel.Create(_db.Repo, new Dialog(), new Shell(), 1);
        window.Load();
        var row = window.View!.Cast<DataRowView>().Single(r => Convert.ToInt32(r["ID"]) == auto.Id);
        Assert.True(window.SaveRecord(row, new[]
        {
            new FieldEntry { Name = PriceCatalog.Owner, Value = "Болт" },
            new FieldEntry { Name = PriceCatalog.Price, Value = "25" }
        }));

        var edited = Archive("Болт").Single(a => a.Id == auto.Id);
        Assert.Equal(25m, edited.Price);
        Assert.Null(edited.Block);
    }
}
