using System;
using System.Collections.Generic;
using System.Linq;
using AL.Data;
using Xunit;

namespace AL.Tests;

/// <summary>
/// РЕЗЕРВ ПОД ОБЯЗАТЕЛЬСТВО ОТДАТЬ (решение пользователя, 12.09.2026). Плановая передача (а также
/// обмен и одалживание) оставляет вещь у владельца и пишет обязательство отдать. Теперь вещь при
/// этом становится РЕЗЕРВОМ, а обязательство — её ОСНОВАНИЕМ: ссылки взаимные. Резерв не
/// вписывается в живущий объект — вещь заменяется такой же (авто-изменение), а при передаче части
/// делится (авто-разрезание). Половина получателя резерва не получает: у него не вещь, а ожидание.
/// </summary>
[Collection("Настройки программы")]
public sealed class ReserveOnPlannedTransferTests : IDisposable
{
    private readonly TestBase _db;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    private readonly bool _wasReserve = AL.Services.UserSettings.Current.ReserveEnabled;

    public ReserveOnPlannedTransferTests()
    {
        _db = new TestBase();
        AL.Services.UserSettings.Current.ReserveEnabled = true;   // резервирование — по параметру системы
    }

    public void Dispose()
    {
        AL.Services.UserSettings.Current.ReserveEnabled = _wasReserve;
        _db.Dispose();
    }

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
        return _db.Repo.FindCurrentObjectsByName(_db.Me, name).Max();
    }

    private MergeObjectInfo Info(int id) => _db.Repo.GetObjectsInfo(new[] { id })[0];

    private ExchangeSideInput Side(DateTime reg, DateTime op)
        => new(reg, op, null, NoValues, NoValues, NoValues);

    /// <summary>Все живые объекты этого названия — у любого субъекта, плановые тоже.</summary>
    private IReadOnlyList<MergeObjectInfo> LiveAll(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name == name).ToList();

    /// <summary>Плановая передача: срок — в будущем, поэтому вещь остаётся у владельца.</summary>
    private void TransferLater(int mate, MergePartInput part, DateTime term)
    {
        var reg = Moment();
        _db.Repo.ExchangePlanned(_db.Me, mate, new[] { part }, Array.Empty<MergePartInput>(),
            Side(reg, term), Side(reg, term), operationNumber: 11);
    }

    [Fact]
    public void Обещанная_целиком_вещь_становится_резервом()
    {
        var mate = _db.AddSubject("Иван", own: true);
        var brick = Add("Кирпич", 10);
        var term = _t0.AddDays(5);

        TransferLater(mate, new MergePartInput(brick, true, null, null, null), term);

        // Прежняя запись выбыла, вместо неё — такая же, но зарезервированная.
        Assert.False(Info(brick).Available);
        var reserve = LiveAll("Кирпич").Single(i => i.SubjectId == _db.Me && !i.Planned);
        Assert.Equal(10, reserve.Quantity);
        Assert.True(reserve.Reserved);

        // Основание — наше обязательство отдать: минус, контрагент, срок.
        var obligation = LiveAll("Кирпич").Single(i => i.SubjectId == _db.Me && i.Planned);
        Assert.Equal(-10, obligation.Quantity);
        Assert.Equal(mate, obligation.CounterpartyId);
        Assert.Equal(term, obligation.ArrivalDate);
        Assert.Equal(obligation.Id, reserve.ReserveKey);
        Assert.Equal(reserve.Id, obligation.ReserveKey);

        // Половина контрагента — ожидание получить, и резерва у неё нет.
        var waiting = LiveAll("Кирпич").Single(i => i.SubjectId == mate);
        Assert.Equal(10, waiting.Quantity);
        Assert.True(waiting.Planned);
        Assert.Equal(ObjectReserve.Free, waiting.ReserveKey);
    }

    [Fact]
    public void Обещанная_часть_резервируется_частью()
    {
        var mate = _db.AddSubject("Иван", own: true);
        var brick = Add("Кирпич", 10);
        var term = _t0.AddDays(5);

        TransferLater(mate, new MergePartInput(brick, false, 4, null, null), term);

        var mine = LiveAll("Кирпич").Where(i => i.SubjectId == _db.Me && !i.Planned).ToList();
        Assert.Equal(2, mine.Count);

        var reserve = mine.Single(i => i.Reserved);
        var free = mine.Single(i => !i.Reserved);
        var obligation = LiveAll("Кирпич").Single(i => i.SubjectId == _db.Me && i.Planned);

        Assert.Equal(4, reserve.Quantity);
        Assert.Equal(6, free.Quantity);
        Assert.Equal(-4, obligation.Quantity);
        Assert.Equal(obligation.Id, reserve.ReserveKey);
        Assert.Equal(reserve.Id, obligation.ReserveKey);
    }

    [Fact]
    public void Уже_зарезервированная_вещь_обещается_без_связи()
    {
        var mate = _db.AddSubject("Иван", own: true);
        var brick = Add("Кирпич", 10);

        // Сперва отложим вещь под будущее выбытие — она станет зарезервированной.
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(brick, true, null, null, null) },
            Moment(), _t0.AddDays(3), null, NoValues, NoValues);
        var reserve = LiveAll("Кирпич").Single(i => i.SubjectId == _db.Me && !i.Planned);

        // Теперь обещаем её же контрагенту: второго резерва не бывает.
        TransferLater(mate, new MergePartInput(reserve.Id, true, null, null, null), _t0.AddDays(5));

        var after = Info(reserve.Id);
        Assert.True(after.Available);
        Assert.Equal(reserve.ReserveKey, after.ReserveKey);   // резерв прежний, вещь не тронута

        var obligation = LiveAll("Кирпич")
            .Single(i => i.SubjectId == _db.Me && i.Planned && i.CounterpartyId == mate);
        Assert.Equal(ObjectReserve.Free, obligation.ReserveKey);
    }
}
