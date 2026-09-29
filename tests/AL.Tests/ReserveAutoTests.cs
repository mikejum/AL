using System;
using System.Collections.Generic;
using System.Linq;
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
    public void Отрицательный_по_названию_резервирует_равную_часть_тёзки()
    {
        Add("Кирпич", 10);

        NegativeByName("Кирпич", 4, _t0.AddDays(5));

        var reserve = Factual("Кирпич").Single(i => i.Reserved);
        Assert.Equal(4, reserve.Quantity);
        Assert.Equal(6, Factual("Кирпич").Single(i => !i.Reserved).Quantity);
        Assert.Equal(-4, Negative("Кирпич").Single().Quantity);
        AssertPairsEqual("Кирпич");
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
    public void Новый_положительный_резервируется_к_ждущему_необязательству()
    {
        NegativeByName("Кирпич", 4, _t0.AddDays(5));
        Assert.DoesNotContain(LiveAll("Кирпич"), i => i.Reserved);   // резервировать было нечего

        Add("Кирпич", 10);

        Assert.Equal(4, Factual("Кирпич").Single(i => i.Reserved).Quantity);
        Assert.Equal(6, Factual("Кирпич").Single(i => !i.Reserved).Quantity);
        Assert.True(Negative("Кирпич").Single().Reserved);
        AssertPairsEqual("Кирпич");
    }

    [Fact]
    public void Остаток_ищет_следующего_двойника()
    {
        NegativeByName("Кирпич", 2, _t0.AddDays(5));
        NegativeByName("Кирпич", 3, _t0.AddDays(6));

        Add("Кирпич", 10);

        // Ближний срок первым, затем следующий; свободна лишь пятёрка.
        Assert.All(Negative("Кирпич"), n => Assert.True(n.Reserved));
        Assert.Equal(new[] { 2, 3 }, Factual("Кирпич").Where(i => i.Reserved).Select(i => i.Quantity ?? 0).OrderBy(q => q));
        Assert.Equal(5, Factual("Кирпич").Single(i => !i.Reserved).Quantity);
        AssertPairsEqual("Кирпич");
    }

    [Fact]
    public void Одно_необязательство_покрывается_несколькими_тёзками()
    {
        Add("Кирпич", 2);
        NegativeByName("Кирпич", 2, _t0.AddDays(5));   // пара 2↔2
        Add("Кирпич", 3);                               // зарезервированной двойке не тёзка — свободна
        Assert.Single(Factual("Кирпич"), i => !i.Reserved);

        NegativeByName("Кирпич", 4, _t0.AddDays(6));   // −4: тройка целиком, −1 без покрытия

        var negatives = Negative("Кирпич");
        Assert.Equal(-1, negatives.Single(i => !i.Reserved).Quantity);
        Assert.DoesNotContain(Factual("Кирпич"), i => !i.Reserved);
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
