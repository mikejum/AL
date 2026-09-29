using System;
using System.Collections.Generic;
using System.Linq;
using AL.Data;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ОБМЕН С ЧУЖИМ КОНТРАГЕНТОМ БЕЗ СИНХРОНИЗАЦИИ. Отдача «сейчас» — выбытие вещи; отдача будущим
/// моментом — ОБЯЗАТЕЛЬСТВО отдать (решение пользователя, 12.09.2026): отрицательный плановый
/// объект с контрагентом и сроком, а сама вещь стои́т на месте до актуализации. Прежде плановость
/// в этой ветви не значила ничего: заводилась и тут же гасилась плановая копия, вещь оставалась
/// свободной, и отдать её можно было ещё раз.
/// </summary>
[Collection("Настройки программы")]
public sealed class ExchangeWithoutSyncTests : IDisposable
{
    private readonly TestBase _db;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public ExchangeWithoutSyncTests() => _db = new TestBase();

    public void Dispose() => _db.Dispose();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = name });

    private int Add(string name, int qty)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null) }, NoValues, NoValues);
        return _db.Repo.FindCurrentObjectsByName(_db.Me, name).Single();
    }

    private MergeObjectInfo Info(int id) => _db.Repo.GetObjectsInfo(new[] { id })[0];

    private ExchangeSideInput Side(DateTime reg, DateTime op)
        => new(reg, op, null, NoValues, NoValues, NoValues);

    /// <summary>Все живые объекты этого названия — плановые и отрицательные тоже.</summary>
    private IReadOnlyList<MergeObjectInfo> LiveAll(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name == name).ToList();

    [Fact]
    public void Отдача_сейчас_выбывает()
    {
        var other = _db.AddSubject("Пётр");
        var brick = Add("Кирпич", 10);
        var reg = Moment();

        _db.Repo.ExchangeWithoutSync(_db.Me, other,
            new[] { new MergePartInput(brick, true, null, null, null) }, Side(reg, reg),
            new[] { new PlannedExchangeItem("Гвозди", 0, 5) }, Side(reg, reg));

        Assert.False(Info(brick).Available);          // вещь ушла
        Assert.Empty(LiveAll("Кирпич"));              // и обязательства не возникло
        Assert.Single(LiveAll("Гвозди"));             // полученное на месте
    }

    [Fact]
    public void Будущая_отдача_даёт_обязательство_а_вещь_остаётся()
    {
        using var reserveOn = TestBase.ReserveOn();
        var other = _db.AddSubject("Пётр");
        var brick = Add("Кирпич", 10);
        var reg = Moment();
        var term = reg.AddDays(7);

        _db.Repo.ExchangeWithoutSync(_db.Me, other,
            new[] { new MergePartInput(brick, true, null, null, null) }, Side(reg, term),
            new[] { new PlannedExchangeItem("Гвозди", 0, 5) }, Side(reg, reg));

        // Вещь на месте: отдать её только предстоит. Но она отложена под обещание, а резерв не
        // вписывается в живущий объект (решение пользователя, 12.09.2026) — прежняя запись выбыла,
        // вместо неё встала такая же, зарезервированная.
        Assert.False(Info(brick).Available);
        var kept = LiveAll("Кирпич").Single(i => !i.Planned);
        Assert.Equal(10, kept.Quantity);
        Assert.True(kept.Reserved);

        // Рядом — обязательство отдать: минус, плановый, с контрагентом и сроком; ссылки взаимные.
        var obligation = LiveAll("Кирпич").Single(i => i.Planned);
        Assert.True(obligation.Obligation);
        Assert.Equal(other, obligation.CounterpartyId);
        Assert.Equal(-10, obligation.Quantity);
        Assert.Equal(term, obligation.ArrivalDate);
        Assert.Equal(obligation.Id, kept.ReserveKey);
        Assert.Equal(kept.Id, obligation.ReserveKey);
    }
}
