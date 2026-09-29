using System;
using System.Collections.Generic;
using System.Linq;
using AL.Data;
using Xunit;

namespace AL.Tests;

/// <summary>
/// СНЯТИЕ И НАСЛЕДОВАНИЕ РЕЗЕРВА (решение пользователя, 12.09.2026, пп. 10–12 ТЗ).
///
/// Половина резерва исчезла — отменена, удалена, актуализирована, — и вторая освобождается тем же
/// порядком, каким резервировалась: авто-изменением в том же блоке. Висячих ссылок не остаётся.
/// А там, где объект просто продолжает себя (остаток после изъятия части, «Рабочее время»,
/// «Изменить»), резерв переходит к преемнику.
/// </summary>
[Collection("Настройки программы")]
public sealed class ReserveReleaseTests : IDisposable
{
    private readonly TestBase _db;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    private readonly bool _wasReserve = AL.Services.UserSettings.Current.ReserveEnabled;

    public ReserveReleaseTests()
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

    private IReadOnlyList<MergeObjectInfo> LiveAll(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name == name).ToList();

    private MergeObjectInfo Reserve(string name) => LiveAll(name).Single(i => !i.Planned);

    private MergeObjectInfo Ground(string name) => LiveAll(name).Single(i => i.Planned);

    /// <summary>Отложить вещь под будущее выбытие: вещь становится резервом, минус — основанием.</summary>
    private int PlanRemoval(string name, int qty, DateTime term)
    {
        var id = Add(name, qty);
        return _db.Repo.DeleteObjectParts(new[] { new MergePartInput(id, true, null, null, null) },
            Moment(), term, null, NoValues, NoValues);
    }

    [Fact]
    public void Удаление_резерва_освобождает_основание()
    {
        PlanRemoval("Кирпич", 10, _t0.AddDays(7));
        var reserve = Reserve("Кирпич");
        var ground = Ground("Кирпич");
        Assert.True(ground.Reserved);

        // Вещь удалили по-настоящему: откладывать больше нечего.
        var now = Moment();
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(reserve.Id, true, null, null, null) },
            now, now, null, NoValues, NoValues);

        Assert.False(Info(ground.Id).Available);          // прежнее основание заменено
        var free = Ground("Кирпич");
        Assert.Equal(-10, free.Quantity);
        Assert.False(free.Reserved);                      // и стало свободным
    }

    [Fact]
    public void Отмена_выбытия_целиком_освобождает_вещь()
    {
        PlanRemoval("Кирпич", 10, _t0.AddDays(7));
        var ground = Ground("Кирпич");

        _db.Repo.CancelNegativePlan(ground.Id, 10m, null);

        Assert.DoesNotContain(LiveAll("Кирпич"), i => i.Planned);   // основания больше нет
        var free = Reserve("Кирпич");
        Assert.Equal(10, free.Quantity);
        Assert.False(free.Reserved);
    }

    [Fact]
    public void Отмена_части_выбытия_оставляет_резерв_на_остатке()
    {
        PlanRemoval("Кирпич", 10, _t0.AddDays(7));
        var reserve = Reserve("Кирпич");
        var ground = Ground("Кирпич");

        _db.Repo.CancelNegativePlan(ground.Id, 4m, null);

        var rest = Ground("Кирпич");
        Assert.Equal(-6, rest.Quantity);
        Assert.Equal(reserve.Id, rest.ReserveKey);
        Assert.Equal(rest.Id, Info(reserve.Id).ReserveKey);
    }

    [Fact]
    public void Отмена_операции_возвращает_вещь_свободной()
    {
        var opId = PlanRemoval("Кирпич", 10, _t0.AddDays(7));
        Assert.NotEqual(0, opId);

        _db.Repo.UndoOperation(opId, null, NoValues, Moment());

        Assert.DoesNotContain(LiveAll("Кирпич"), i => i.Planned);   // основание снято
        var back = Reserve("Кирпич");
        Assert.Equal(10, back.Quantity);
        Assert.False(back.Reserved);
    }

    [Fact]
    public void Удаление_части_резерва_оставляет_резерв_остатку()
    {
        PlanRemoval("Кирпич", 10, _t0.AddDays(7));
        var reserve = Reserve("Кирпич");
        var ground = Ground("Кирпич");

        // Часть вещи удалили по-настоящему: ушедшая часть свободна, остаток — прежний резерв.
        var now = Moment();
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(reserve.Id, false, 4, null, null) },
            now, now, null, NoValues, NoValues);

        var rest = Reserve("Кирпич");
        Assert.Equal(6, rest.Quantity);
        Assert.True(rest.Reserved);

        // Прежнее основание выбыло: оно обещало 10, а осталось 6 — основание разделено
        // (подробнее это проверяет «Изъятие_части_делит_основание»).
        Assert.False(Info(ground.Id).Available);
        Assert.Equal(-6, Info(rest.ReserveKey).Quantity);
        Assert.Equal(rest.Id, Info(rest.ReserveKey).ReserveKey);
    }

    [Fact]
    public void Изменить_сохраняет_резерв_а_Свободно_снимает()
    {
        PlanRemoval("Кирпич", 10, _t0.AddDays(7));
        var reserve = Reserve("Кирпич");
        var ground = Ground("Кирпич");

        // Обычное «Изменить» (переименование): вещь та же, резерв при ней.
        var now = Moment();
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(reserve.Id, 10, 0d, 0m, "Кирпич красный") },
            now, now, null, NoValues, NoValues, NoValues);

        var renamed = Reserve("Кирпич красный");
        Assert.Equal(ground.Id, renamed.ReserveKey);
        Assert.Equal(renamed.Id, Info(ground.Id).ReserveKey);

        // А теперь пользователь выбрал «Свободно»: резерв снимается у обеих половин.
        var later = Moment();
        _db.Repo.ModifyObjects(
            new[] { new ModifyObjectInput(renamed.Id, 10, 0d, 0m, null, FreeReserve: true) },
            later, later, null, NoValues, NoValues, NoValues);

        Assert.False(Reserve("Кирпич красный").Reserved);
        Assert.False(LiveAll("Кирпич").Single(i => i.Planned).Reserved);
    }

    [Fact]
    public void Рабочее_время_резерв_сохраняет()
    {
        PlanRemoval("Кирпич", 10, _t0.AddDays(7));
        var reserve = Reserve("Кирпич");
        var ground = Ground("Кирпич");

        var now = Moment();
        _db.Repo.SetWorkTime(new[] { new WorkTimeInput(reserve.Id, 2.5) },
            now, now, null, NoValues, NoValues, NoValues);

        var after = Reserve("Кирпич");
        Assert.Equal(2.5, after.WorkTime);
        Assert.Equal(ground.Id, after.ReserveKey);
        Assert.Equal(after.Id, Info(ground.Id).ReserveKey);
    }

    [Fact]
    public void Изъятие_части_делит_основание()
    {
        PlanRemoval("Кирпич", 10, _t0.AddDays(7));
        var reserve = Reserve("Кирпич");

        // Часть отложенной вещи ушла в другую операцию: обещано было 10, осталось 6.
        var now = Moment();
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(reserve.Id, false, 4, null, null) },
            now, now, null, NoValues, NoValues);

        var rest = Reserve("Кирпич");
        Assert.Equal(6, rest.Quantity);
        Assert.True(rest.Reserved);

        // Основание разделено: под уцелевший резерв — своя половина, остальное свободно.
        var grounds = LiveAll("Кирпич").Where(i => i.Planned).ToList();
        Assert.Equal(2, grounds.Count);

        var covered = grounds.Single(i => i.Reserved);
        var free = grounds.Single(i => !i.Reserved);
        Assert.Equal(-6, covered.Quantity);
        Assert.Equal(-4, free.Quantity);
        Assert.Equal(rest.Id, covered.ReserveKey);
        Assert.Equal(covered.Id, rest.ReserveKey);

        // ДВЕ РАЗНЫЕ СЛУЖЕБНЫЕ ОПЕРАЦИИ (решение пользователя, 12.09.2026): делить основание и
        // вписывать в него резерв — не одно действие. Сперва авто-разделение (кирпич штучный, а
        // значит «Разделить», 4) даёт две свободные половины, затем авто-изменение («Изменить», 9)
        // ставит на место покрытой такую же, и вот она-то и несёт ссылку.
        Assert.Equal(4, _db.OperationThatCreated(free.Id));
        Assert.Equal(9, _db.OperationThatCreated(covered.Id));
    }

    [Fact]
    public void Участие_в_другой_операции_снимает_резерв()
    {
        PlanRemoval("Кирпич", 10, _t0.AddDays(7));
        var reserve = Reserve("Кирпич");
        var ground = Ground("Кирпич");

        // Отложенную вещь разрезали надвое: вещи, которую откладывали, больше нет.
        var now = Moment();
        _db.Repo.SplitObjectElementary(reserve.Id,
            new[]
            {
                new SplitPartInput("Кирпич половинка", 4, null, null),
                new SplitPartInput("Кирпич обломок", 6, null, null)
            },
            now, now, null, NoValues, NoValues, NoValues, byCount: true);

        Assert.False(Info(reserve.Id).Available);
        Assert.DoesNotContain(LiveAll("Кирпич половинка"), i => i.Reserved);
        Assert.DoesNotContain(LiveAll("Кирпич обломок"), i => i.Reserved);

        // Основание осталось, но освободилось — прежняя запись заменена свободной.
        Assert.False(Info(ground.Id).Available);
        var free = Ground("Кирпич");
        Assert.Equal(-10, free.Quantity);
        Assert.False(free.Reserved);
    }

    [Fact]
    public void Актуализация_основания_списывает_свой_резерв()
    {
        // Сперва отложим вещь, а потом положим рядом тёзку покрупнее: он свободен и с резервом
        // не сливается. Списать актуализация должна именно отложенную вещь.
        PlanRemoval("Кирпич", 10, _t0.AddDays(7));
        Add("Кирпич", 50);

        var ground = Ground("Кирпич");
        var reserve = LiveAll("Кирпич").Single(i => !i.Planned && i.Reserved);
        var bigger = LiveAll("Кирпич").Single(i => !i.Planned && !i.Reserved);

        _db.Repo.ActualizeNegativePlan(ground.Id, out _, null, Moment());

        Assert.True(Info(bigger.Id).Available);          // крупный тёзка не тронут
        Assert.Equal(50, Info(bigger.Id).Quantity);
        Assert.False(Info(reserve.Id).Available);        // списана отложенная вещь
        Assert.DoesNotContain(LiveAll("Кирпич"), i => i.Planned);
    }
}
