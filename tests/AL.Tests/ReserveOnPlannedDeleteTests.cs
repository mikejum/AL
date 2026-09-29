using System;
using System.Collections.Generic;
using System.Linq;
using AL.Data;
using Xunit;

namespace AL.Tests;

/// <summary>
/// РЕЗЕРВ ПОД БУДУЩЕЕ ВЫБЫТИЕ (решение пользователя, 12.09.2026). «Удалить» плановой операцией
/// оставляет, как и прежде, отрицательное необязательство, но теперь связывает его с самой вещью:
/// вещь становится РЕЗЕРВОМ, необязательство — ОСНОВАНИЕМ, и ссылаются они друг на друга.
///
/// Резерв не вписывается в живущий объект: при выбытии целиком прежняя вещь заменяется такой же
/// (авто-изменение), при выбытии части делится (авто-разрезание) — зарезервирована лишь нужная
/// часть, остаток свободен. Уже зарезервированная вещь не трогается вовсе, и основание остаётся
/// без связи.
/// </summary>
[Collection("Настройки программы")]
public sealed class ReserveOnPlannedDeleteTests : IDisposable
{
    private readonly TestBase _db;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    private readonly bool _wasReserve = AL.Services.UserSettings.Current.ReserveEnabled;

    public ReserveOnPlannedDeleteTests()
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

    /// <summary>
    /// Фактическое «Добавить»; возвращает ключ появившегося объекта — самый поздний из живых
    /// тёзок: рядом может стоять зарезервированный, с которым добавленное не соединяется.
    /// </summary>
    private int Add(string name, int qty)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null) }, NoValues, NoValues);
        return _db.Repo.FindCurrentObjectsByName(_db.Me, name).Max();
    }

    /// <summary>Плановое «Удалить»: момент операции — в будущем, поэтому объект не выбывает.</summary>
    private void DeleteLater(int objectId, bool whole, int? takenQty, DateTime term)
        => _db.Repo.DeleteObjectParts(
            new[] { new MergePartInput(objectId, whole, takenQty, null, null) },
            Moment(), term, null, NoValues, NoValues);

    private MergeObjectInfo Info(int id) => _db.Repo.GetObjectsInfo(new[] { id })[0];

    /// <summary>Все живые объекты этого названия — плановые и отрицательные тоже.</summary>
    private IReadOnlyList<MergeObjectInfo> LiveAll(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name == name).ToList();

    /// <summary>Основание — живое отрицательное плановое той же вещи.</summary>
    private MergeObjectInfo Ground(string name)
        => LiveAll(name).Single(i => i.Planned && (i.Quantity ?? 0) < 0);

    /// <summary>Фактические живые записи этой вещи.</summary>
    private IReadOnlyList<MergeObjectInfo> Factual(string name)
        => LiveAll(name).Where(i => !i.Planned).ToList();

    [Fact]
    public void Выбытие_целиком_резервирует_вещь_целиком()
    {
        var brick = Add("Кирпич", 10);
        var term = _t0.AddDays(7);

        DeleteLater(brick, whole: true, takenQty: null, term);

        // Прежняя запись выбыла: резерв не вписывается в живущий объект.
        Assert.False(Info(brick).Available);

        // Вместо неё — такая же вещь, но зарезервированная.
        var reserve = Assert.Single(Factual("Кирпич"));
        Assert.NotEqual(brick, reserve.Id);
        Assert.Equal(10, reserve.Quantity);
        Assert.True(reserve.Reserved);

        // Основание — отрицательное необязательство со сроком; ссылки взаимные.
        var ground = Ground("Кирпич");
        Assert.Equal(-10, ground.Quantity);
        Assert.Equal(term, ground.ArrivalDate);
        Assert.Equal(0, ground.CounterpartyId);
        Assert.Equal(ground.Id, reserve.ReserveKey);
        Assert.Equal(reserve.Id, ground.ReserveKey);
    }

    [Fact]
    public void Выбытие_части_резервирует_часть_а_остаток_свободен()
    {
        var brick = Add("Кирпич", 10);
        var term = _t0.AddDays(7);

        DeleteLater(brick, whole: false, takenQty: 4, term);

        Assert.False(Info(brick).Available);

        var factual = Factual("Кирпич");
        Assert.Equal(2, factual.Count);

        var ground = Ground("Кирпич");
        var reserve = factual.Single(i => i.Reserved);
        var free = factual.Single(i => !i.Reserved);

        Assert.Equal(4, reserve.Quantity);
        Assert.Equal(6, free.Quantity);
        Assert.Equal(-4, ground.Quantity);
        Assert.Equal(ground.Id, reserve.ReserveKey);
        Assert.Equal(reserve.Id, ground.ReserveKey);
        Assert.Equal(ObjectReserve.Free, free.ReserveKey);

        // ДВЕ РАЗНЫЕ СЛУЖЕБНЫЕ ОПЕРАЦИИ (решение пользователя, 12.09.2026): при разрезании «Рз»
        // меняться не может. Сперва авто-разделение (кирпич штучный, а значит «Разделить», 4) даёт
        // две свободные половины, и лишь затем авто-изменение («Изменить», 9) ставит на место
        // нужной такую же — вот она-то и несёт ссылку.
        Assert.Equal(4, _db.OperationThatCreated(free.Id));
        Assert.Equal(9, _db.OperationThatCreated(reserve.Id));
    }

    [Fact]
    public void Уже_зарезервированная_вещь_второй_раз_не_резервируется()
    {
        var brick = Add("Кирпич", 10);
        DeleteLater(brick, whole: true, takenQty: null, _t0.AddDays(7));
        var reserve = Assert.Single(Factual("Кирпич"));

        // Второе будущее выбытие той же вещи: она уже отложена под первое основание.
        DeleteLater(reserve.Id, whole: true, takenQty: null, _t0.AddDays(9));

        // Вещь не изменилась — та же запись, тот же резерв.
        var after = Info(reserve.Id);
        Assert.True(after.Available);
        Assert.Equal(reserve.ReserveKey, after.ReserveKey);
        Assert.Single(Factual("Кирпич"));

        // Второе основание записано, но без связи.
        var grounds = LiveAll("Кирпич").Where(i => i.Planned && (i.Quantity ?? 0) < 0).ToList();
        Assert.Equal(2, grounds.Count);
        var second = grounds.Single(g => g.Id != reserve.ReserveKey);
        Assert.Equal(ObjectReserve.Free, second.ReserveKey);
    }

    [Fact]
    public void Каждое_основание_ссылается_на_свой_резерв()
    {
        var brick = Add("Кирпич", 10);
        var board = Add("Доска", 3);
        var term = _t0.AddDays(7);

        _db.Repo.DeleteObjectParts(
            new[]
            {
                new MergePartInput(brick, true, null, null, null),
                new MergePartInput(board, true, null, null, null)
            },
            Moment(), term, null, NoValues, NoValues);

        var brickReserve = Assert.Single(Factual("Кирпич"));
        var boardReserve = Assert.Single(Factual("Доска"));

        Assert.Equal(Ground("Кирпич").Id, brickReserve.ReserveKey);
        Assert.Equal(Ground("Доска").Id, boardReserve.ReserveKey);
        Assert.Equal(brickReserve.Id, Ground("Кирпич").ReserveKey);
        Assert.Equal(boardReserve.Id, Ground("Доска").ReserveKey);
    }

    [Fact]
    public void Зарезервированная_вещь_не_соединяется_с_тёзкой()
    {
        var brick = Add("Кирпич", 10);
        DeleteLater(brick, whole: true, takenQty: null, _t0.AddDays(7));
        var reserve = Assert.Single(Factual("Кирпич"));

        // Тот же «Кирпич» добавляем ещё раз: с зарезервированным он не сливается.
        Add("Кирпич", 5);

        var factual = Factual("Кирпич");
        Assert.Equal(2, factual.Count);
        Assert.Equal(10, factual.Single(i => i.Id == reserve.Id).Quantity);
        Assert.Equal(5, factual.Single(i => i.Id != reserve.Id).Quantity);
    }
}
