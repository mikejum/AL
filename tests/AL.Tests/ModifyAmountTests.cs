using AL.Data;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ЭТАП 3 (решение пользователя, 11.09.2026): «Изменить» меняет величину удалением излишка и
/// добавлением недостающего, а не перезаписью. Рабочее время сохраняется, «Отменить» снимает всё.
/// </summary>
public sealed class ModifyAmountTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public ModifyAmountTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
    }

    public void Dispose() => _db.Dispose();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = name });

    private int? Find(string name)
        => _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true);

    private int Obj(string name)
        => Find(name) ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");

    private MergeObjectInfo Info(string name) => _db.Repo.GetObjectsInfo(new[] { Obj(name) })[0];

    private void Add(string name, int? qty = null, double? mass = null, double work = 0d)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, mass, null, work) },
            NoValues, NoValues);
    }

    private void Modify(string name, int? qty = null, double? mass = null, string? newName = null,
        DateTime? registration = null, DateTime? operation = null)
    {
        var moment = Moment();
        _db.Repo.ModifyObjects(
            new[] { new ModifyObjectInput(Obj(name), Quantity: qty ?? 0, Mass: mass ?? 0d, Sum: 0m, Name: newName ?? name) },
            registration ?? moment, operation ?? moment, null, NoValues, NoValues, NoValues);
    }

    private void UndoLastOperationOf(string name)
    {
        var created = _db.Repo.FindCreatingOperationOf(Obj(name))
                      ?? throw new InvalidOperationException("не найдена операция-создатель");
        var target = _db.Repo.ResolveUndoOperation(created, out _);
        _db.Repo.UndoOperation(target, null, NoValues, Moment());
    }

    private decimal[] LotValues(string name)
        => _db.Repo.GetLots(Obj(name)).OrderBy(l => l.Created).ThenBy(l => l.Origin).Select(l => l.Value).ToArray();

    [Fact]
    public void Уменьшение_кучи_удаляет_излишек_по_ФИФО()
    {
        Add("Гвоздь", qty: 3);   // партия 1 — старшая
        Add("Гвоздь", qty: 2);   // партия 2

        Modify("Гвоздь", qty: 4);

        Assert.Equal(4, Info("Гвоздь").Quantity);
        // ФИФО: излишек (1 шт.) ушёл из старшей партии.
        Assert.Equal(new[] { 2m, 2m }, LotValues("Гвоздь"));
    }

    [Fact]
    public void Уменьшение_массы_излишек_уносит_долю_Труд()
    {
        Add("Песок", mass: 5d, work: 3d);

        Modify("Песок", mass: 3.5d);

        var info = Info("Песок");
        Assert.Equal(3.5d, info.Mass ?? 0d, 4);
        // Излишек 1,5 из 5 унёс свою долю Труд (решение пользователя, 10.10.2026): 3 × 3,5 / 5.
        Assert.Equal(2.1d, info.WorkTime ?? 0d, 4);
    }

    [Fact]
    public void Увеличение_добавляет_недостающее_и_соединяет_в_один_объект()
    {
        Add("Болт", qty: 3, work: 2d);

        Modify("Болт", qty: 5);

        var info = Info("Болт");
        Assert.Equal(5, info.Quantity);
        Assert.Equal(2d, info.WorkTime ?? 0d, 4);   // добавка пришла без труда
        // Одна куча: прежние 3 и добавленные 2.
        Assert.Equal(new[] { 3m, 2m }, LotValues("Болт"));
    }

    [Fact]
    public void Увеличение_с_новым_названием_даёт_один_объект_нового_названия()
    {
        Add("Болт", qty: 3);

        Modify("Болт", qty: 5, newName: "Винт");

        Assert.Null(Find("Болт"));
        Assert.Equal(5, Info("Винт").Quantity);
        // Переименование – превращение, без служебного «Добавить» (решение пользователя, 22.10.2026; прежде партии 3 и 2).
        Assert.Equal(new[] { 5m }, LotValues("Винт"));
    }

    [Fact]
    public void Отмена_увеличения_возвращает_прежний_объект()
    {
        Add("Болт", qty: 3);
        Modify("Болт", qty: 5, newName: "Винт");

        UndoLastOperationOf("Винт");

        Assert.Null(Find("Винт"));
        Assert.Equal(3, Info("Болт").Quantity);
    }

    [Fact]
    public void Отмена_уменьшения_возвращает_прежнюю_величину()
    {
        Add("Песок", mass: 5d);
        Modify("Песок", mass: 2d);

        UndoLastOperationOf("Песок");

        Assert.Equal(5d, Info("Песок").Mass ?? 0d, 4);
    }

    [Fact]
    public void Плановый_объект_меняет_величину_и_остаётся_плановым()
    {
        var registered = Moment();
        var term = _t0.AddDays(10);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, registered,
            new[] { new ObjectAddData(CatalogRef("Кирпич"), term, 10, null, null) }, NoValues, NoValues);
        Assert.True(Info("Кирпич").Planned);

        Modify("Кирпич", qty: 4, registration: Moment(), operation: term);
        var less = Info("Кирпич");
        Assert.Equal(4, less.Quantity);
        Assert.True(less.Planned);

        Modify("Кирпич", qty: 7, registration: Moment(), operation: term);
        var more = Info("Кирпич");
        Assert.Equal(7, more.Quantity);
        Assert.True(more.Planned);
        Assert.Equal(term, more.ArrivalDate);   // срок сохранён
    }

    [Fact]
    public void Увеличение_обязательства_даёт_один_объект_с_тем_же_контрагентом_и_сроком()
    {
        var petrov = _db.AddSubject("Петров", own: true);
        var term = _t0.AddDays(10);
        var side = new ExchangeSideInput(Moment(), term, null, NoValues, NoValues, NoValues);
        _db.Repo.ExchangePlannedByNames(_db.Me, petrov, Array.Empty<PlannedExchangeItem>(),
            new[] { new PlannedExchangeItem("Сахар", 0, 10m) }, side, side, operationNumber: 12);

        Modify("Сахар", qty: 15, registration: Moment(), operation: term);

        var info = Info("Сахар");
        Assert.Equal(15, info.Quantity);
        Assert.Equal(petrov, info.CounterpartyId);
        Assert.Equal(term, info.ArrivalDate);
        Assert.True(info.Planned);
    }

    [Fact]
    public void Составная_куча_уменьшается_по_количеству()
    {
        Add("Гвоздь", qty: 1);
        Add("Доска", qty: 1);
        Merge("Ящик", "Гвоздь", "Доска");
        Add("Гвоздь", qty: 1);
        Add("Доска", qty: 1);
        Merge("Ящик", "Гвоздь", "Доска");

        Modify("Ящик", qty: 1);

        var info = Info("Ящик");
        Assert.Equal(1, info.Quantity);
        Assert.True(info.Composite);
    }

    [Fact]
    public void Составной_весовой_по_массе_не_уменьшается()
    {
        Add("Мешок", qty: 1);
        Add("Зерно", mass: 5d);
        var moment = Moment();
        _db.Repo.MergeObjectParts(
            new[] { "Мешок", "Зерно" }.Select(s => new MergePartInput(Obj(s), WholeObject: true, null, null, null)).ToList(),
            moment, moment, "Мешок с зерном", new Dictionary<string, object?>(), null,
            NoValues, NoValues, NoValues, mix: false, newSum: null, newQty: 0, newMass: 6d);

        var error = Record.Exception(() => Modify("Мешок с зерном", mass: 5d));
        _out.WriteLine(error is null ? "ПРОШЛО" : error.GetType().Name + ": " + error.Message);

        Assert.IsType<AutoMergeStructureException>(error);
        Assert.Equal(6d, Info("Мешок с зерном").Mass ?? 0d, 4);
    }

    private void Merge(string result, params string[] sources)
    {
        var moment = Moment();
        _db.Repo.MergeObjectParts(
            sources.Select(s => new MergePartInput(Obj(s), WholeObject: true, null, null, null)).ToList(),
            moment, moment, result, new Dictionary<string, object?>(), null,
            NoValues, NoValues, NoValues, mix: false, newSum: null, newQty: 1, newMass: null);
    }
}
