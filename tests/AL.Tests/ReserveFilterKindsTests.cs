using AL.Data;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ОТБОР «Рз» – НОВЫЕ ЗНАЧЕНИЯ (тест 108, решение пользователя, 01.10.2026): «Зарезервировано
/// обязательством» (основание – плановый с контрагентом) и «Зарезервировано необязательством»
/// (основание – плановый без контрагента), под «Свободно»; «Зарезервировано» – любым основанием.
/// Проверяется условие отбора (ObjectReserve.Where) – оно общее для окон объектов и отчёта.
/// </summary>
[Collection("Настройки программы")]
public sealed class ReserveFilterKindsTests : IDisposable
{
    private readonly TestBase _db;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;
    private readonly bool _wasReserve = AL.Services.UserSettings.Current.ReserveEnabled;

    public ReserveFilterKindsTests()
    {
        _db = new TestBase();
        AL.Services.UserSettings.Current.ReserveEnabled = true;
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
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Add(string name, int qty)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null) }, NoValues, NoValues);
        return _db.Repo.FindCurrentObjectsByName(_db.Me, name).Max();
    }

    /// <summary>Живые объекты текущего субъекта под отбором «Рз»: (название, плановый).</summary>
    private List<(string Name, bool Planned)> Filtered(int? code)
    {
        var where = ObjectReserve.Where(code, "o");
        var sql = $"SELECT o.[ID] FROM [Объекты] AS o WHERE o.[Дата выбытия] IS NULL AND o.[Субъект] = {_db.Me}"
                  + (where is null ? string.Empty : " AND " + where);
        var ids = _db.Repo.Query(sql, Array.Empty<object?>()).Rows.Cast<System.Data.DataRow>()
            .Select(r => Convert.ToInt32(r[0])).ToList();
        return _db.Repo.GetObjectsInfo(ids).Select(i => (i.Name, i.Planned)).OrderBy(x => x.Name).ThenBy(x => x.Planned).ToList();
    }

    [Fact]
    public void Отбор_по_виду_основания()
    {
        var mate = _db.AddSubject("Иван", own: true);
        var brick = Add("Кирпич", 10);
        var board = Add("Доска", 5);
        Add("Гвоздь", 7);

        // «Кирпич» обещан Ивану – резерв под ОБЯЗАТЕЛЬСТВО.
        var reg = Moment();
        var side = new ExchangeSideInput(reg, _t0.AddDays(5), null, NoValues, NoValues, NoValues);
        _db.Repo.ExchangePlanned(_db.Me, mate, new[] { new MergePartInput(brick, true, null, null, null) },
            Array.Empty<MergePartInput>(), side, side, operationNumber: 11);

        // «Доска» – будущее «Удалить»: резерв под НЕОБЯЗАТЕЛЬСТВО.
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(board, true, null, null, null) },
            Moment(), _t0.AddDays(7), null, NoValues, NoValues);

        Assert.Equal(new[] { ("Гвоздь", false) }, Filtered(ObjectReserve.FilterFree));
        Assert.Equal(new[] { ("Кирпич", false), ("Кирпич", true) }, Filtered(ObjectReserve.FilterObligation));
        Assert.Equal(new[] { ("Доска", false), ("Доска", true) }, Filtered(ObjectReserve.FilterNonObligation));
        Assert.Equal(new[] { ("Доска", false), ("Доска", true), ("Кирпич", false), ("Кирпич", true) },
            Filtered(ObjectReserve.FilterReserved));
        Assert.Equal(5, Filtered(null).Count);

        // Тот же отбор в отчёте (код уходит в запрос данных).
        var data = _db.Repo.GetBalanceData(new[] { _db.Me }, _t0.AddDays(30),
            new[] { new CharacteristicKey("Объект", "Название") }, planned: null,
            reserve: ObjectReserve.FilterNonObligation);
        var names = data.Rows.Cast<System.Data.DataRow>().Select(r => r[CharacteristicKey.ColumnKey("Объект", "Название")]?.ToString())
            .Distinct().ToList();
        Assert.Equal(new[] { "Доска" }, names);

    }
}
