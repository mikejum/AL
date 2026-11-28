using AL.Data;
using AL.Services;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 245 – ДОЛЯ ПОТОМКА k × w ПО КАЖДОЙ СВЯЗИ (решения пользователя, 12.10.2026).
/// а) ПЛАВКА – ПРОПОРЦИОНАЛЬНО ВЕЗДЕ: медь 2 кг (от Анны) + олово 3 шт. (от Петра, пара «Олово → Бронза» «К↔М» 0,5 – с 13.10.2026 коэффициенты с количеством у пар) → бронза 3,5 кг; позже
///    коэффициент олова переписан на 0,4. После исправления 22.11.2026 единственный итог содержит оба источника целиком:
///    доля каждого равна 1 при современных и исторических коэффициентах. Изменение коэффициента не добавляет
///    к использованному источнику несуществующее количество. «Трассировка» – те же доли.
/// б) ЧАСТЬ СМЕШАННОЙ КУЧИ ИЗ ДВУХ СЛАГАЕМЫХ: куча «Доска» 4 шт. (2 от Анны, 2 добавлены), отделено 3 шт. (ФИФО: 2 Анны и 1
///    добавленная) – «Вещественный состав» 3 доски, «Поставщики» – Анна 2 (прежде каждое слагаемое целиком – 4 доски).
/// </summary>
[Collection("Настройки программы")]
public sealed class MeltProportionalTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly bool _atEnd = UserSettings.Current.FactorAtPeriodEnd;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public MeltProportionalTests()
    {
        AppClock.UseSystemTime = true;
    }

    public void Dispose()
    {
        UserSettings.Current.FactorAtPeriodEnd = _atEnd;
        _db.Dispose();
    }

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Obj(string name)
        => _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
           ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");

    private ExchangeSideInput Side()
    {
        var m = Moment();
        return new ExchangeSideInput(m, m, null, NoValues, NoValues, NoValues);
    }

    private int Bronze()
    {
        var anna = _db.AddSubject("Анна");
        var petr = _db.AddSubject("Пётр");
        _db.Repo.ReceiveObjects(_db.Me, anna, new[] { new PlannedExchangeItem("Медь", Measures.Mass.Code, 2m) }, Side());
        _db.Repo.ReceiveObjects(_db.Me, petr, new[] { new PlannedExchangeItem("Олово", Measures.Qty.Code, 3m) }, Side());
        // 13.10.2026: коэффициенты с количеством – у пар: «К↔М» олова – пара «Олово → Бронза». Название итога заведено
        // заранее, пара записана моментом до плавки (журнал пары помечается часами Системы, а сценарий идёт в январе).
        CatalogRef("Бронза");
        AtMoment(_t0, () => Assert.Null(_db.Repo.SavePairFactor(null, Factors.QtyMass, "Олово", "Бронза", 0.5d)));
        var m = Moment();
        _db.Repo.MergeObjectParts(new[] { Obj("Медь"), Obj("Олово") }.Select(i => new MergePartInput(i, true, null, null, null)).ToList(),
            m, m, "Бронза", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: true, newSum: null, newQty: null, newMass: 3.5d);
        var bronze = Obj("Бронза");
        var pair = (int)_db.Repo.GetPairFactors(Factors.QtyMass).Rows[0][PairFactors.Id];
        Assert.Null(_db.Repo.SavePairFactor(pair, Factors.QtyMass, "Олово", "Бронза", 0.4d));   // переписан позже плавки
        Assert.Equal(0.4d, _db.Repo.PairFactor("Олово", "Бронза", Factors.QtyMass)!.Value, 6);
        return bronze;
    }

    private static void AtMoment(DateTime moment, Action action)
    {
        var (system, custom) = (AppClock.UseSystemTime, AppClock.Custom);
        AppClock.UseSystemTime = false;
        AppClock.Custom = moment;
        try
        {
            action();
        }
        finally
        {
            (AppClock.UseSystemTime, AppClock.Custom) = (system, custom);
        }
    }

    [Fact]
    public void а_Плавка_пропорционально_по_современным_коэффициентам()
    {
        UserSettings.Current.FactorAtPeriodEnd = false;
        var bronze = Bronze();
        const double share = 1d; // единственный результат плавки содержит все взятые источники

        var links = _db.Repo.GetObjectLinks(bronze).Links;
        Assert.Equal(2, links.Count);
        Assert.All(links, l => Assert.Equal(share, l.Weight!.Value, 6));

        // «Трассировка»: доли узлов те же.
        var ways = TraceOperations.ByKind(Enum.GetValues<LinkKind>().ToDictionary(k => k, _ => TraceWay.Through));
        var result = _db.Repo.Trace(new TraceRequest(bronze, false, ways, 50,
            new[] { new TraceCondition("Получен снаружи", new[] { "Да" }) }, true, true, false));
        var copper = result.Finds.Single(f => f.IsFind && f.Name.Trim() == "Медь");
        Assert.Equal(share, copper.Share!.Value, 6);
    }

    [Fact]
    public void а2_Плавка_по_историческим_коэффициентам_доля_единица()
    {
        UserSettings.Current.FactorAtPeriodEnd = true;
        var bronze = Bronze();

        Assert.All(_db.Repo.GetObjectLinks(bronze).Links, l => Assert.Equal(1d, l.Weight!.Value, 6));    }

    [Fact]
    public void б_Часть_смешанной_кучи_из_двух_слагаемых()
    {
        var anna = _db.AddSubject("Анна");
        _db.Repo.ReceiveObjects(_db.Me, anna, new[] { new PlannedExchangeItem("Доска", Measures.Qty.Code, 2m) }, Side());
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef("Доска"), moment, 2, null, null) }, NoValues, NoValues);

        var m = Moment();
        _db.Repo.SplitObjectElementary(Obj("Доска"),
            new[] { new SplitPartInput("Доски три", 3, null, null), new SplitPartInput("Доска", 1, null, null) },
            m, m, null, NoValues, NoValues, NoValues, byCount: true);
        var part = Obj("Доски три");

        var material = _db.Repo.GetMaterialComposition(part).Parts;
        Assert.Equal(3d, material.Sum(p => (double)p.Quantity), 6);
    }
}
