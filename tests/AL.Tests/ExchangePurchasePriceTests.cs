using System.Data.OleDb;
using AL.Data;
using AL.Services;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ЗАПИСЬ ЦЕН В СПРАВОЧНИК ПРИ ОБМЕНЕ (тесты пользователя № 7–10, 13.09.2026; № 13–15, 14.09.2026).
///
/// № 7–10: деньги — ОСНОВНАЯ валюта («Рубль», RUB).
/// № 7–9: отдаём деньги, получаем неденежное — цена единицы = сумма денег / числовой измеритель
/// полученного; пишется в «Справочник объектов» и строкой в «Архив цен».
///   № 7 — чужой без синхронизации, № 8 — чужой с синхронизацией (исполнение документа),
///   № 9 — свой контрагент.
/// № 10: те же условия, но состав сторон иной — цена НЕ пишется:
///   а) с одной стороны деньги вместе с неденежным (отдаём либо получаем), б) с обеих сторон
///   деньги вместе с неденежным, в) с обеих сторон только неденежное.
///   ⚠️ «Отдали только деньги, получили деньги и товар» — СДАЧА (решение пользователя: правило
///   сдачи остаётся), там цена пишется; поэтому в а) неденежное всегда есть среди уплаченного.
/// № 13–15: то же, что 7–9, но платим НЕОСНОВНОЙ валютой («Доллар», USD): № 13 — чужой без
///   синхронизации, № 14 — с синхронизацией, № 15 — свой. Цена доллара не вписана — цены нет,
///   операция идёт штатно; вписана — цена в основной = сумма × цена валюты / измеритель.
///
/// Комбинации: передача фактическая/плановая × получение фактическое/плановое × штучный/весовой.
/// Запись идёт ТЕМ ЖЕ ПУТЁМ, КАКИМ ЕЁ ВЕДУТ ОКНА: у обмена по объектам и по названиям пути
/// разные (плановое по названиям — отдельная запись), и проверять надо оба.
/// </summary>
[Collection("Настройки программы")]
public sealed class ExchangePurchasePriceTests : IDisposable
{
    private readonly bool _wasSync = UserSettings.Current.SyncWithCounterparties;
    private const string Currency = "RUB";

    /// <summary>Наши деньги.</summary>
    private const decimal Paid = 100m;

    /// <summary>Деньги контрагента (в получаемом).</summary>
    private const decimal Change = 20m;

    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    private readonly bool _wasAutoPrice;
    private readonly string _wasCurrency;

    public ExchangePurchasePriceTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;

        // Параметры системы, от которых зависит цена: считать автоматически, основная валюта.
        AppClock.UseSystemTime = true;
        _wasAutoPrice = UserSettings.Current.AutoPrice;
        _wasCurrency = UserSettings.Current.MainCurrency;
        UserSettings.Current.AutoPrice = true;
        UserSettings.Current.MainCurrency = Currency;
    }

    public void Dispose()
    {
        UserSettings.Current.SyncWithCounterparties = _wasSync;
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

    // ---------------- варианты ----------------

    /// <summary>Вид обмена.</summary>
    public enum Kind
    {
        ЧужойБезСинхронизации,
        ЧужойССинхронизацией,
        Свой
    }

    /// <summary>Каким окном ведётся обмен.</summary>
    public enum Route
    {
        ПоОбъектам,
        ПоНазваниям
    }

    /// <summary>Получаемый неденежный объект: штучный (5 шт.) либо весовой (12,5 кг).</summary>
    public enum Goods
    {
        Штучный,
        Весовой
    }

    /// <summary>Состав сторон (от нашего лица: что отдаём → что получаем).</summary>
    public enum Content
    {
        /// <summary>Тесты 7–9: деньги → неденежное.</summary>
        ДеньгиЗаТовар,

        /// <summary>Тест 10 а): деньги и доска → неденежное.</summary>
        СмешаннаяОтдача,

        /// <summary>Тест 10 а): доска → деньги и неденежное.</summary>
        СмешанноеПолучение,

        /// <summary>Тест 10 б): деньги и доска → деньги и неденежное.</summary>
        ОбеСмешанные,

        /// <summary>Тест 10 в): доска → неденежное.</summary>
        ТолькоНеденежные,

        ДеньгиЗаДваТовара
    }

    private static readonly Content[] NoPriceContents =
        { Content.СмешаннаяОтдача, Content.СмешанноеПолучение, Content.ОбеСмешанные, Content.ТолькоНеденежные };

    private static IEnumerable<object[]> Cases(Kind kind, IEnumerable<Content> contents)
    {
        var routes = kind == Kind.ЧужойССинхронизацией ? new[] { Route.ПоОбъектам } : new[] { Route.ПоОбъектам, Route.ПоНазваниям };
        foreach (var content in contents)
        foreach (var route in routes)
        foreach (var givePlanned in new[] { false, true })
        foreach (var takePlanned in new[] { false, true })
        foreach (var goods in new[] { Goods.Штучный, Goods.Весовой })
        {
            yield return kind == Kind.ЧужойССинхронизацией
                ? new object[] { content, givePlanned, takePlanned, goods }
                : new object[] { content, route, givePlanned, takePlanned, goods };
        }
    }

    public static IEnumerable<object[]> Price7 => Cases(Kind.ЧужойБезСинхронизации, new[] { Content.ДеньгиЗаТовар });
    public static IEnumerable<object[]> Price8 => Cases(Kind.ЧужойССинхронизацией, new[] { Content.ДеньгиЗаТовар });
    public static IEnumerable<object[]> Price9 => Cases(Kind.Свой, new[] { Content.ДеньгиЗаТовар });
    public static IEnumerable<object[]> NoPrice7 => Cases(Kind.ЧужойБезСинхронизации, NoPriceContents.Append(Content.ДеньгиЗаДваТовара));
    public static IEnumerable<object[]> NoPrice8 => Cases(Kind.ЧужойССинхронизацией, NoPriceContents.Append(Content.ДеньгиЗаДваТовара));
    public static IEnumerable<object[]> NoPrice9 => Cases(Kind.Свой, NoPriceContents);

    private static bool GivesMoney(Content c) => c is Content.ДеньгиЗаТовар or Content.СмешаннаяОтдача or Content.ОбеСмешанные or Content.ДеньгиЗаДваТовара;

    private static bool GivesBoard(Content c) => c is not (Content.ДеньгиЗаТовар or Content.ДеньгиЗаДваТовара);

    private static bool TakesMoney(Content c) => c is Content.СмешанноеПолучение or Content.ОбеСмешанные;

    // ---------------- данные ----------------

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

    private OleDbConnection Open()
    {
        var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        return conn;
    }

    /// <summary>Пометить название деньгами: «Валюта» справочника объектов.</summary>
    private void MarkMoney(string name, string currency)
    {
        CatalogRef(name);

        // «Валюта» – столбец самого справочника объектов (решение пользователя, 05.10.2026).
        _db.Repo.SetObjectCurrency(name, currency);
    }

    private const string Rubles = "Рубль";
    private const string Dollars = "Доллар";
    private const string ForeignCurrency = "USD";

    /// <summary>Цена доллара в основной валюте (тесты 13–15, когда она вписана).</summary>
    private const decimal DollarPrice = 90m;

    private const string Board = "Доска";

    private static PlannedExchangeItem ItemOf(Goods g)
        => g == Goods.Штучный ? new PlannedExchangeItem("Болт", 0, 5m) : new PlannedExchangeItem("Песок", 1, 12.5m);

    private static readonly PlannedExchangeItem BoardItem = new(Board, 0, 3m);

    /// <summary>
    /// Цена по условию задачи: сумма денег (в основной валюте — умноженная на цену валюты) /
    /// числовой измеритель полученного.
    /// </summary>
    private static decimal Expected(Goods g, decimal rate = 1m)
        => Math.Round(Paid * rate / ItemOf(g).Magnitude, 4, MidpointRounding.AwayFromZero);

    /// <summary>Вписать цену денежному названию в «Справочник объектов» (курс неосновной валюты).</summary>
    private void SetCatalogPrice(string name, decimal price)
    {
        using var conn = Open();
        using var cmd = new OleDbCommand($"UPDATE [{PriceCatalog.OwnerTable}] SET [{PriceCatalog.Price}] = ? WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Currency).Value = price;
        cmd.Parameters.Add("?", OleDbType.Integer).Value = CatalogRef(name);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Стороны обмена: регистрация общая, «плановая» — момент операции на неделю позже.</summary>
    private (ExchangeSideInput Give, ExchangeSideInput Take) Sides(bool givePlanned, bool takePlanned)
    {
        var reg = Moment();
        ExchangeSideInput Side(bool planned) => new(reg, planned ? reg.AddDays(7) : reg, null, NoValues, NoValues, NoValues);
        return (Side(givePlanned), Side(takePlanned));
    }

    /// <summary>
    /// ОКНО ПО НАЗВАНИЯМ (ManualExchangeViewModel): обе стороны «сейчас» — фактическая запись; иначе
    /// плановый обмен по названиям, и сторона без будущей даты перенимает срок другой.
    /// </summary>
    private static (ExchangeSideInput Give, ExchangeSideInput Take) Inherit(ExchangeSideInput give, ExchangeSideInput take)
    {
        var giveFuture = give.OperationTime > give.RegistrationDate;
        var takeFuture = take.OperationTime > take.RegistrationDate;
        return (giveFuture ? give : give with { OperationTime = take.OperationTime },
                takeFuture ? take : take with { OperationTime = give.OperationTime });
    }

    // ---------------- обмен ----------------

    /// <summary>
    /// Провести обмен заданного вида и состава тем путём, каким его ведёт окно. Наше: 100 рублей и
    /// 3 доски; у контрагента: товар и 20 рублей (у чужого они только названы).
    /// </summary>
    private void Exchange(Kind kind, Route route, Content content, bool givePlanned, bool takePlanned, Goods goods,
        string money = Rubles, decimal? moneyPrice = null)
    {
        MarkMoney(money, money == Rubles ? Currency : ForeignCurrency);
        if (moneyPrice is decimal rate)
        {
            SetCatalogPrice(money, rate);
        }

        var item = ItemOf(goods);
        var paidItem = new PlannedExchangeItem(money, 2, Paid);
        var changeItem = new PlannedExchangeItem(money, 2, Change);

        var giveItems = new List<PlannedExchangeItem>();
        var takeItems = new List<PlannedExchangeItem>();
        var given = new List<MergePartInput>();
        if (GivesMoney(content))
        {
            giveItems.Add(paidItem);
            given.Add(new MergePartInput(Add(_db.Me, money, sum: Paid), true, null, null, null));
        }

        if (GivesBoard(content))
        {
            giveItems.Add(BoardItem);
            given.Add(new MergePartInput(Add(_db.Me, Board, qty: 3), true, null, null, null));
        }

        if (TakesMoney(content))
        {
            takeItems.Add(changeItem);
        }

        takeItems.Add(item);
        if (content == Content.ДеньгиЗаДваТовара)
        {
            takeItems.Add(BoardItem);
        }

        var (give, take) = Sides(givePlanned, takePlanned);
        var planned = givePlanned || takePlanned;

        // С ОБМЕНОМ ИЗВЕЩЕНИЯМИ (12.10.2026; прежде – синхронизация документами сделки) учёт тот же, что без него: извещение
        // лишь сообщает отданное. Тест 8 пользователя идёт тем же путём при включённом обмене извещениями.
        if (kind == Kind.ЧужойССинхронизацией)
        {
            UserSettings.Current.SyncWithCounterparties = true;
            kind = Kind.ЧужойБезСинхронизации;
        }

        switch (kind)
        {
            case Kind.ЧужойБезСинхронизации:
            {
                var seller = _db.AddSubject("Пётр");
                if (route == Route.ПоОбъектам || !planned)
                {
                    // Окно по объектам (ExchangeObjectsViewModel) и фактическое по названиям — одна запись.
                    _db.Repo.ExchangeWithoutSync(_db.Me, seller, given, give, takeItems, take, Currency);
                }
                else
                {
                    var (g, t) = Inherit(give, take);
                    _db.Repo.ExchangePlannedByNames(_db.Me, seller, giveItems, takeItems, g, t, 12,
                        mainCurrency: UserSettings.Current.MainCurrency);
                }

                break;
            }

            case Kind.Свой:
            {
                var own = _db.AddSubject("Павел", own: true);
                var taken = new List<MergePartInput>();
                if (TakesMoney(content))
                {
                    taken.Add(new MergePartInput(Add(own, money, sum: Change), true, null, null, null));
                }

                taken.Add(new MergePartInput(goods == Goods.Штучный
                    ? Add(own, item.Name, qty: (int)item.Magnitude)
                    : Add(own, item.Name, mass: (double)item.Magnitude), true, null, null, null));

                if (!planned)
                {
                    // Фактический обмен — одинаково из обоих окон (по названиям — из наличия).
                    _db.Repo.ExchangeObjects(_db.Me, own, given, taken, give, take, 12, Currency);
                }
                else if (route == Route.ПоОбъектам)
                {
                    // Окно «Обменять» (ExchangeOperationViewModel): есть будущая дата — плановый обмен.
                    _db.Repo.ExchangePlanned(_db.Me, own, given, taken, give, take, 12, UserSettings.Current.MainCurrency);
                }
                else
                {
                    var (g, t) = Inherit(give, take);
                    _db.Repo.ExchangePlannedByNames(_db.Me, own, giveItems, takeItems, g, t, 12,
                        mainCurrency: UserSettings.Current.MainCurrency);
                }

                break;
            }
        }
    }

    // ---------------- проверка ----------------

    /// <summary>Цена названия в справочнике и все цены его строк в архиве.</summary>
    private (decimal? Catalog, List<decimal?> Archive) Prices(string name)
    {
        using var conn = Open();
        decimal? catalog;
        using (var cmd = new OleDbCommand($"SELECT [{PriceCatalog.Price}] FROM [{PriceCatalog.OwnerTable}] WHERE [ID] = ?", conn))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = CatalogRef(name);
            var v = cmd.ExecuteScalar();
            catalog = v is null or DBNull ? null : Convert.ToDecimal(v);
        }

        var archive = new List<decimal?>();
        using (var cmd = new OleDbCommand(
                   $"SELECT [{PriceCatalog.Price}] FROM [{PriceCatalog.Archive}] WHERE [{PriceCatalog.Owner}] = ?", conn))
        {
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = name;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                archive.Add(r[0] is null or DBNull ? null : Convert.ToDecimal(r[0]));
            }
        }

        _out.WriteLine($"«{name}»: справочник {catalog?.ToString() ?? "пусто"}; "
                       + $"архив [{string.Join("; ", archive.Select(a => a?.ToString() ?? "пусто"))}]");
        return (catalog, archive);
    }

    private void AssertPriceWritten(Goods goods, decimal rate = 1m)
    {
        var expected = Expected(goods, rate);
        _out.WriteLine($"ожидается {expected}");
        var (catalog, archive) = Prices(ItemOf(goods).Name);

        Assert.Equal(expected, catalog);                    // а) и б): справочник
        Assert.Contains(archive, a => a == expected);       // б): архив цен
    }

    /// <summary>Ни одно участвовавшее неденежное название цены не получило — ни в справочнике, ни в архиве.</summary>
    private void AssertNoPrice(Goods goods)
    {
        foreach (var name in new[] { ItemOf(goods).Name, Board })
        {
            var (catalog, archive) = Prices(name);
            Assert.Null(catalog);
            Assert.DoesNotContain(archive, a => a is not null);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ОбменВалют_ЗаписываетКурсНеосновнойВалюты(bool planned, bool givesForeign)
    {
        MarkMoney(Rubles, Currency);
        MarkMoney(Dollars, ForeignCurrency);
        var seller = _db.AddSubject("Пётр");
        var paidName = givesForeign ? Dollars : Rubles;
        var receivedName = givesForeign ? Rubles : Dollars;
        var paidSum = givesForeign ? 20m : 1800m;
        var receivedSum = givesForeign ? 1800m : 20m;
        var paid = new PlannedExchangeItem(paidName, 2, paidSum);
        var received = new PlannedExchangeItem(receivedName, 2, receivedSum);
        var (give, take) = Sides(planned, planned);

        if (planned)
        {
            _db.Repo.ExchangePlannedByNames(_db.Me, seller, new[] { paid }, new[] { received },
                give, take, 12, mainCurrency: Currency);
        }
        else
        {
            var source = Add(_db.Me, paidName, sum: paidSum);
            var given = new[] { new MergePartInput(source, true, null, null, null) };
            _db.Repo.ExchangeWithoutSync(_db.Me, seller, given, give, new[] { received }, take, Currency);
        }

        var (catalog, archive) = Prices(Dollars);
        Assert.Equal(DollarPrice, catalog);
        Assert.Equal(DollarPrice, Assert.Single(archive));
        Assert.Null(Prices(Rubles).Catalog);
    }

    // ================= Тесты 7–9: деньги за товар — цена пишется =================

    [Theory]
    [MemberData(nameof(Price7))]
    public void Тест7_Чужой_без_синхронизации(Content content, Route route, bool givePlanned, bool takePlanned, Goods goods)
    {
        Exchange(Kind.ЧужойБезСинхронизации, route, content, givePlanned, takePlanned, goods);
        AssertPriceWritten(goods);
    }

    [Theory]
    [MemberData(nameof(Price8))]
    public void Тест8_Чужой_с_синхронизацией(Content content, bool givePlanned, bool takePlanned, Goods goods)
    {
        Exchange(Kind.ЧужойССинхронизацией, Route.ПоОбъектам, content, givePlanned, takePlanned, goods);
        AssertPriceWritten(goods);
    }

    [Theory]
    [MemberData(nameof(Price9))]
    public void Тест9_Свой_контрагент(Content content, Route route, bool givePlanned, bool takePlanned, Goods goods)
    {
        OwnRefused(() => Exchange(Kind.Свой, route, content, givePlanned, takePlanned, goods));
    }

    // ================= Тест 10: смешанные и неденежные стороны — цены нет =================

    [Theory]
    [MemberData(nameof(NoPrice7))]
    public void Тест10_Чужой_без_синхронизации(Content content, Route route, bool givePlanned, bool takePlanned, Goods goods)
    {
        Exchange(Kind.ЧужойБезСинхронизации, route, content, givePlanned, takePlanned, goods);
        AssertNoPrice(goods);
    }

    [Theory]
    [MemberData(nameof(NoPrice8))]
    public void Тест10_Чужой_с_синхронизацией(Content content, bool givePlanned, bool takePlanned, Goods goods)
    {
        Exchange(Kind.ЧужойССинхронизацией, Route.ПоОбъектам, content, givePlanned, takePlanned, goods);
        AssertNoPrice(goods);
    }

    [Theory]
    [MemberData(nameof(NoPrice9))]
    public void Тест10_Свой_контрагент(Content content, Route route, bool givePlanned, bool takePlanned, Goods goods)
    {
        OwnRefused(() => Exchange(Kind.Свой, route, content, givePlanned, takePlanned, goods));
    }

    // ================= Тесты 13–15: платим неосновной валютой =================

    /// <summary>Варианты тестов 7–9 плюс признак «цена доллара вписана».</summary>
    private static IEnumerable<object[]> WithDollarPrice(IEnumerable<object[]> cases)
        => cases.SelectMany(c => new[] { c.Append(false).ToArray(), c.Append(true).ToArray() });

    public static IEnumerable<object[]> Foreign13 => WithDollarPrice(Price7);
    public static IEnumerable<object[]> Foreign14 => WithDollarPrice(Price8);
    public static IEnumerable<object[]> Foreign15 => WithDollarPrice(Price9);

    /// <summary>
    /// Цена доллара вписана — цена покупки в основной валюте; не вписана — цены нет, а операция
    /// прошла штатно (доллары ушли).
    /// </summary>
    private void AssertForeign(Goods goods, bool priced)
    {
        if (priced)
        {
            AssertPriceWritten(goods, DollarPrice);
            return;
        }

        var (catalog, archive) = Prices(ItemOf(goods).Name);
        Assert.Null(catalog);
        Assert.DoesNotContain(archive, a => a is not null);
    }

    [Theory]
    [MemberData(nameof(Foreign13))]
    public void Тест13_Неосновная_валюта_чужой_без_синхронизации(Content content, Route route, bool givePlanned,
        bool takePlanned, Goods goods, bool priced)
    {
        Exchange(Kind.ЧужойБезСинхронизации, route, content, givePlanned, takePlanned, goods,
            Dollars, priced ? DollarPrice : null);
        AssertForeign(goods, priced);
    }

    [Theory]
    [MemberData(nameof(Foreign14))]
    public void Тест14_Неосновная_валюта_чужой_с_синхронизацией(Content content, bool givePlanned, bool takePlanned,
        Goods goods, bool priced)
    {
        Exchange(Kind.ЧужойССинхронизацией, Route.ПоОбъектам, content, givePlanned, takePlanned, goods,
            Dollars, priced ? DollarPrice : null);
        AssertForeign(goods, priced);
    }

    [Theory]
    [MemberData(nameof(Foreign15))]
    public void Тест15_Неосновная_валюта_свой_контрагент(Content content, Route route, bool givePlanned,
        bool takePlanned, Goods goods, bool priced)
    {
        OwnRefused(() => Exchange(Kind.Свой, route, content, givePlanned, takePlanned, goods, Dollars,
            priced ? DollarPrice : null));
    }

    /// <summary>
    /// ОБМЕН СО СВОИМ ЗАПРЕЩЁН (решение пользователя, 12.10.2026; прежде тесты 9, 10, 15 проверяли цену покупки при таком
    /// обмене): запись отклонена текстом <see cref="SubjectSide.OwnSwapRefusal"/>.
    /// </summary>
    private static void OwnRefused(Action exchange)
    {
        var ex = Assert.ThrowsAny<Exception>(exchange);
        Assert.Contains(SubjectSide.OwnSwapRefusal, ex.ToString());
    }
}
