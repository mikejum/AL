using System;
using System.Collections.Generic;
using System.Linq;
using AL.Data;
using Xunit;

namespace AL.Tests;

/// <summary>
/// РЕЗЕРВ КАК СВОЙСТВО (решение пользователя, 12.09.2026): одноимённые объекты соединяются
/// только оба свободными. Зарезервированный объект тёзку не ищет, и свободный не берёт в тёзки
/// зарезервированного, — иначе резерв, у которого своя ссылка на основание, слипся бы с чужим.
/// Здесь же проверяется, что столбец «Зарезервировано» в эталоне есть и читается пустым.
/// </summary>
[Collection("Настройки программы")]
public sealed class ReserveMergeTests : IDisposable
{
    private readonly TestBase _db;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    private readonly bool _wasReserve = AL.Services.UserSettings.Current.ReserveEnabled;

    public ReserveMergeTests()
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

    /// <summary>Фактическое «Добавить»: срок совпадает с моментом операции.</summary>
    private void Add(string name, int qty)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null) }, NoValues, NoValues);
    }

    /// <summary>Плановое «Добавить» на срок: объект будущий, без контрагента.</summary>
    private void AddPlanned(string name, int qty, DateTime term)
        => _db.Repo.AddObjectsWithMerge(_db.Me, null, Moment(),
            new[] { new ObjectAddData(CatalogRef(name), term, qty, null, null) }, NoValues, NoValues);

    /// <summary>Живые ФАКТИЧЕСКИЕ объекты этого названия.</summary>
    private IReadOnlyList<int> Live(string name) => _db.Repo.FindCurrentObjectsByName(_db.Me, name);

    /// <summary>Последний живой объект этого названия, в том числе ПЛАНОВЫЙ.</summary>
    private int Any(string name)
        => _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
           ?? throw new InvalidOperationException($"объекта «{name}» нет среди живых");

    private MergeObjectInfo Info(int id) => _db.Repo.GetObjectsInfo(new[] { id })[0];

    /// <summary>Зарезервировать объект вручную: на этом этапе операций резервирования ещё нет.</summary>
    private void Reserve(int objectId, int groundId)
        => _db.Repo.UpdateRow("Объекты", objectId,
            new Dictionary<string, object?> { [ObjectReserve.Column] = groundId });

    private int ReserveKeyOf(int objectId) => Info(objectId).ReserveKey;

    [Fact]
    public void Новый_объект_свободен()
    {
        Add("Кирпич", 10);
        var id = Live("Кирпич").Single();

        Assert.Equal(ObjectReserve.Free, ReserveKeyOf(id));
        Assert.False(ObjectReserve.IsReserved(null));
    }

    [Fact]
    public void Свободные_тёзки_соединяются()
    {
        Add("Кирпич", 10);
        Add("Кирпич", 5);

        var live = Live("Кирпич");
        Assert.Single(live);
        Assert.Equal(15, Info(live[0]).Quantity);
    }

    [Fact]
    public void Зарезервированный_с_тёзкой_не_соединяется()
    {
        Add("Кирпич", 10);
        var reserved = Live("Кирпич").Single();

        // Основание — любой другой объект: правилу важно, что ссылка есть.
        Add("Доска", 1);
        Reserve(reserved, Live("Доска").Single());

        Add("Кирпич", 5);

        var live = Live("Кирпич").OrderBy(id => id).ToList();
        Assert.Equal(2, live.Count);
        Assert.Equal(10, Info(reserved).Quantity);
        Assert.Equal(5, Info(live.Single(id => id != reserved)).Quantity);
    }

    [Fact]
    public void Плановые_свободные_тёзки_одного_срока_соединяются()
    {
        var term = _t0.AddDays(10);
        AddPlanned("Кирпич", 10, term);
        var first = Any("Кирпич");
        AddPlanned("Кирпич", 5, term);

        Assert.False(Info(first).Available);       // слит с тёзкой
        Assert.Equal(15, Info(Any("Кирпич")).Quantity);
    }

    [Fact]
    public void Зарезервированный_плановый_с_тёзкой_того_же_срока_не_соединяется()
    {
        var term = _t0.AddDays(10);
        AddPlanned("Кирпич", 10, term);
        var reserved = Any("Кирпич");

        // Основание — любой другой объект: правилу важно, что ссылка есть.
        Add("Доска", 1);
        Reserve(reserved, Live("Доска").Single());

        AddPlanned("Кирпич", 5, term);
        var second = Any("Кирпич");

        Assert.NotEqual(reserved, second);
        Assert.True(Info(reserved).Available);
        Assert.Equal(10, Info(reserved).Quantity);
        Assert.Equal(5, Info(second).Quantity);
    }
}
