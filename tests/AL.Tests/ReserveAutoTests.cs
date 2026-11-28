using AL.Data;
using AL.Services;
using Xunit;

namespace AL.Tests;

/// <summary>
/// АВТО-РЕЗЕРВИРОВАНИЕ (решение пользователя, 17.09.2026).
/// • Резервирование включается параметром системы (по умолчанию нет); выключено — не ставится нигде.
/// • Новый отрицательный (необязательство либо обязательство отдать) ищет одноимённый фактический
///   объект, новый положительный фактический — одноимённый отрицательный; резервируются РАВНЫЕ
///   величины, большая половина делится, непокрытое ищет следующего двойника.
/// • Положительный годится, только если появился не позже срока отрицательного.
/// </summary>
[Collection("Настройки программы")]
public sealed class ReserveAutoTests : IDisposable
{
    private readonly TestBase _db;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private readonly bool _wasReserve = UserSettings.Current.ReserveEnabled;
    private int _step;

    public ReserveAutoTests()
    {
        _db = new TestBase();
        UserSettings.Current.ReserveEnabled = true;
    }

    public void Dispose()
    {
        UserSettings.Current.ReserveEnabled = _wasReserve;
        _db.Dispose();
    }

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = name });

    private void Add(string name, int qty)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null) }, NoValues, NoValues);
    }

    /// <summary>«Удалить» по названию (плановое выбытие без выбора объекта).</summary>
    private void NegativeByName(string name, int qty, DateTime term)
        => _db.Repo.RegisterPlannedDeparture(_db.Me, name, 0, qty, term, null);

    private IReadOnlyList<MergeObjectInfo> LiveAll(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name == name).ToList();

    private IReadOnlyList<MergeObjectInfo> Factual(string name) => LiveAll(name).Where(i => !i.Planned).ToList();

    private IReadOnlyList<MergeObjectInfo> Negative(string name) => LiveAll(name).Where(i => i.Planned).ToList();

    /// <summary>Необеспеченное ОБЯЗАТЕЛЬСТВО отдать по названию (плановая передача Ивану без выбора вещи).</summary>
    private void ObligationByName(int mate, string name, int qty, DateTime term)
    {
        var reg = Moment();
        var side = new ExchangeSideInput(reg, term, null, NoValues, NoValues, NoValues);
        _db.Repo.ExchangePlannedByNames(_db.Me, mate, new[] { new PlannedExchangeItem(name, 0, qty) },
            Array.Empty<PlannedExchangeItem>(), side, side, operationNumber: 11);
    }

    private IReadOnlyList<MergeObjectInfo> MyNegative(string name)
        => LiveAll(name).Where(i => i.Planned && i.SubjectId == _db.Me && (i.Quantity ?? 0) < 0).ToList();

    private IReadOnlyList<MergeObjectInfo> MyFactual(string name)
        => LiveAll(name).Where(i => !i.Planned && i.SubjectId == _db.Me).ToList();

    /// <summary>Пары взаимны, величины равны.</summary>
    private void AssertPairsEqual(string name)
    {
        var all = LiveAll(name);
        foreach (var r in all.Where(i => i.Reserved))
        {
            var partner = Assert.Single(all, i => i.Id == r.ReserveKey);
            Assert.Equal(r.Id, partner.ReserveKey);
            Assert.Equal(Math.Abs(r.Quantity ?? 0), Math.Abs(partner.Quantity ?? 0));
        }
    }

    [Fact]
    public void Выключено_резерв_не_ставится_нигде()
    {
        UserSettings.Current.ReserveEnabled = false;
        Add("Кирпич", 10);
        NegativeByName("Кирпич", 10, _t0.AddDays(5));
        var fact = Factual("Кирпич").Single();
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(fact.Id, true, null, null, null) },
            Moment(), _t0.AddDays(6), null, NoValues, NoValues);
        Add("Кирпич", 3);

        Assert.DoesNotContain(LiveAll("Кирпич"), i => i.Reserved);
    }

    [Fact]
    public void Отрицательный_по_названию_не_резервирует_тёзку()
    {
        // НЕОБЯЗАТЕЛЬСТВО АВТОМАТИЧЕСКИ НЕ РЕЗЕРВИРУЕТСЯ (решение пользователя, 01.10.2026; прежде
        // резервировалась равная часть тёзки): созданное без привязки к вещи живёт само по себе.
        Add("Кирпич", 10);

        NegativeByName("Кирпич", 4, _t0.AddDays(5));

        Assert.DoesNotContain(LiveAll("Кирпич"), i => i.Reserved);
        Assert.Equal(10, Factual("Кирпич").Single().Quantity);
    }

    [Fact]
    public void Выбытие_больше_наличного_делит_необязательство()
    {
        Add("Кирпич", 3);
        var fact = Factual("Кирпич").Single();

        // Замыслили выбытие пятёрки при тройке в наличии: прежде тройка резервировалась под −5.
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(fact.Id, false, 5, null, null) },
            Moment(), _t0.AddDays(5), null, NoValues, NoValues);

        Assert.Equal(3, Factual("Кирпич").Single(i => i.Reserved).Quantity);
        var negatives = Negative("Кирпич");
        Assert.Equal(-3, negatives.Single(i => i.Reserved).Quantity);
        Assert.Equal(-2, negatives.Single(i => !i.Reserved).Quantity);
        AssertPairsEqual("Кирпич");
    }

    [Fact]
    public void Новый_положительный_не_резервируется_к_необязательству()
    {
        // Решение пользователя, 01.10.2026: к необязательству новый тёзка не привязывается.
        NegativeByName("Кирпич", 4, _t0.AddDays(5));

        Add("Кирпич", 10);

        Assert.DoesNotContain(LiveAll("Кирпич"), i => i.Reserved);
    }

    [Fact]
    public void Положительный_плановый_пары_не_ищет_и_в_пару_не_берётся()
    {
        // ПРОВЕРКА ПРАВИЛА (просьба пользователя, 04.10.2026): ожидаемое поступление (положительный плановый, создан
        // без выбора объекта – «Добавить» будущим моментом) резерва не несёт: пары не ищет и сам двойником не служит.
        // Пару ему могли бы составить лишь отрицательные – свободное обязательство отдать Ивану здесь есть.
        var mate = _db.AddSubject("Иван", own: true);
        ObligationByName(mate, "Кирпич", 4, _t0.AddDays(5));
        Assert.DoesNotContain(LiveAll("Кирпич"), i => i.Reserved);

        _db.Repo.AddObjectsWithMerge(_db.Me, null, Moment(),
            new[] { new ObjectAddData(CatalogRef("Кирпич"), _t0.AddDays(3), 10, null, null) }, NoValues, NoValues);
        Assert.Contains(LiveAll("Кирпич"), i => i.Planned && i.SubjectId == _db.Me && (i.Quantity ?? 0) > 0);
        Assert.DoesNotContain(LiveAll("Кирпич"), i => i.Reserved);

        // И новое обязательство отдать положительного планового в пару не берёт.
        ObligationByName(mate, "Кирпич", 2, _t0.AddDays(6));
        Assert.DoesNotContain(LiveAll("Кирпич"), i => i.Reserved);
    }

    [Fact]
    public void Остаток_ищет_следующего_двойника()
    {
        // На обязательствах: необязательства автоматически не резервируются (решение пользователя, 01.10.2026).
        var mate = _db.AddSubject("Иван", own: true);
        ObligationByName(mate, "Кирпич", 2, _t0.AddDays(5));
        ObligationByName(mate, "Кирпич", 3, _t0.AddDays(6));

        Add("Кирпич", 10);

        // Ближний срок первым, затем следующий; свободна лишь пятёрка.
        Assert.All(MyNegative("Кирпич"), n => Assert.True(n.Reserved));
        Assert.Equal(new[] { 2, 3 }, MyFactual("Кирпич").Where(i => i.Reserved).Select(i => i.Quantity ?? 0).OrderBy(q => q));
        Assert.Equal(5, MyFactual("Кирпич").Single(i => !i.Reserved).Quantity);
        AssertPairsEqual("Кирпич");
    }

    [Fact]
    public void Одно_обязательство_покрывается_несколькими_тёзками()
    {
        // На обязательствах (решение пользователя, 01.10.2026: необязательства сами не резервируются).
        var mate = _db.AddSubject("Иван", own: true);
        Add("Кирпич", 2);
        ObligationByName(mate, "Кирпич", 2, _t0.AddDays(5));   // пара 2↔2
        Add("Кирпич", 3);                                        // зарезервированной двойке не тёзка — свободна
        Assert.Single(MyFactual("Кирпич"), i => !i.Reserved);

        ObligationByName(mate, "Кирпич", 4, _t0.AddDays(6));   // −4: тройка целиком, −1 без покрытия

        var negatives = MyNegative("Кирпич");
        Assert.Equal(-1, negatives.Single(i => !i.Reserved).Quantity);
        Assert.DoesNotContain(MyFactual("Кирпич"), i => !i.Reserved);
        AssertPairsEqual("Кирпич");
    }

    [Fact]
    public void Появившийся_после_срока_не_резервируется()
    {
        // Срок — раньше момента добавления.
        NegativeByName("Кирпич", 4, _t0);

        Add("Кирпич", 10);

        Assert.DoesNotContain(LiveAll("Кирпич"), i => i.Reserved);
    }

    [Fact]
    public void Необеспеченное_обязательство_отдать_резервируется_новым_тёзкой()
    {
        var mate = _db.AddSubject("Иван", own: true);
        Add("Кирпич", 5);
        var brick = Factual("Кирпич").Single();
        var reg = Moment();
        var term = _t0.AddDays(5);

        // Первая плановая передача резервирует вещь; вторая — той же вещи — остаётся без резерва.
        _db.Repo.ExchangePlanned(_db.Me, mate,
            new[] { new MergePartInput(brick.Id, true, null, null, null) }, Array.Empty<MergePartInput>(),
            new ExchangeSideInput(reg, term, null, NoValues, NoValues, NoValues),
            new ExchangeSideInput(reg, term, null, NoValues, NoValues, NoValues), operationNumber: 11);
        var reserved = Factual("Кирпич").Single();
        var reg2 = Moment();
        _db.Repo.ExchangePlanned(_db.Me, mate,
            new[] { new MergePartInput(reserved.Id, true, null, null, null) }, Array.Empty<MergePartInput>(),
            new ExchangeSideInput(reg2, term.AddDays(1), null, NoValues, NoValues, NoValues),
            new ExchangeSideInput(reg2, term.AddDays(1), null, NoValues, NoValues, NoValues), operationNumber: 11);

        var mine = LiveAll("Кирпич").Where(i => i.SubjectId == _db.Me).ToList();
        Assert.Single(mine, i => i.Planned && !i.Reserved);

        Add("Кирпич", 5);

        mine = LiveAll("Кирпич").Where(i => i.SubjectId == _db.Me).ToList();
        Assert.All(mine, i => Assert.True(i.Reserved));
        AssertPairsEqual("Кирпич");
    }
}
