using System;
using System.Collections.Generic;
using System.Linq;
using AL.Data;
using Xunit;

namespace AL.Tests;

/// <summary>
/// СНЯТИЕ ЧТЕНИЙ «Составной»/«Сложный» ИЗ «ОБЪЕКТОВ», ШАГИ 2–5 (решение пользователя, 11.09.2026):
/// операции, прежде тестами не охваченные, проходят по одному разу — их запросы берут признаки из
/// эталона (самих столбцов у «Объектов» больше нет).
/// </summary>
[Collection("Настройки программы")]
public sealed class TraitsFromEtalonOperationsTests : IDisposable
{
    private readonly TestBase _db;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public TraitsFromEtalonOperationsTests() => _db = new TestBase();

    public void Dispose() => _db.Dispose();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private DateTime Term => _t0.AddDays(10);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = name });

    private int? Find(string name, int? subject = null)
        => _db.Repo.FindCurrentObjectByCatalog(subject ?? _db.Me, CatalogRef(name), allowNegative: true);

    private int Obj(string name, int? subject = null)
        => Find(name, subject) ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");

    private MergeObjectInfo Info(int id) => _db.Repo.GetObjectsInfo(new[] { id })[0];

    private void Add(string name, int? qty = null, double? mass = null, int? subject = null, DateTime? term = null)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(subject ?? _db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), term ?? moment, qty, mass, null) }, NoValues, NoValues);
    }

    private ExchangeSideInput Side(DateTime registration, DateTime operation)
        => new(registration, operation, null, NoValues, NoValues, NoValues);

    private static MergePartInput Whole(int id) => new(id, WholeObject: true, null, null, null);

    private void Assemble(string result, DateTime? operation = null, params string[] sources)
    {
        var moment = Moment();
        _db.Repo.MergeObjectParts(sources.Select(s => Whole(Obj(s))).ToList(),
            moment, operation ?? moment, result, new Dictionary<string, object?>(), null,
            NoValues, NoValues, NoValues, mix: false, newSum: null, newQty: 1, newMass: null);
    }

    [Fact]
    public void Разобрать_вынимает_часть_и_оставляет_составной()
    {
        Add("Гвоздь", qty: 1);
        Add("Доска", qty: 1);
        Add("Ручка", qty: 1);
        Assemble("Ящик", null, "Гвоздь", "Доска", "Ручка");
        Assert.NotNull(_db.Repo.GetSplitSource(Obj("Ящик")));

        var moment = Moment();
        _db.Repo.DisassembleObject(Obj("Ящик"), new[] { new DisassemblePartInput(new[] { 0 }, "Гвоздь", 0m) },
            "Ящик", 0m, moment, moment, null, NoValues, NoValues, NoValues);

        Assert.True(Info(Obj("Гвоздь")).Available);
        Assert.True(Info(Obj("Ящик")).Composite);
    }

    [Fact]
    public void Расплавить_даёт_элементарный_сложный()
    {
        Add("Гвоздь", qty: 1);
        Add("Доска", qty: 1);
        Assemble("Ящик", null, "Гвоздь", "Доска");

        var moment = Moment();
        _db.Repo.RemeltObject(Obj("Ящик"), "Лом", null, moment, moment, null, NoValues, NoValues, NoValues,
            resultMass: 2d);

        Assert.Equal(new ObjectTraitValues(2, 1, 2), _db.Repo.GetObjectTraits(CatalogRef("Лом")));
    }

    [Fact]
    public void Сплавить_кучу()
    {
        Add("Проволока", qty: 3);

        var moment = Moment();
        _db.Repo.MeltUnits(Obj("Проволока"), "Моток", null, moment, moment, null, NoValues, NoValues, NoValues,
            resultMass: 3d);

        Assert.Equal(3d, Info(Obj("Моток")).Mass ?? 0d, 4);
        Assert.NotNull(_db.Repo.GetDecomposeSource(Obj("Моток")));
    }

    [Fact]
    public void Рабочее_время()
    {
        Add("Болт", qty: 2);

        var moment = Moment();
        _db.Repo.SetWorkTime(new[] { new WorkTimeInput(Obj("Болт"), 2.5d) }, moment, moment, null,
            NoValues, NoValues, NoValues);

        Assert.Equal(2.5d, Info(Obj("Болт")).WorkTime ?? 0d, 4);
    }

    [Fact]
    public void Актуализация_объектов()
    {
        Add("Кирпич", qty: 5, term: Term);
        var planned = Obj("Кирпич");
        Assert.NotNull(_db.Repo.GetActualizationSource(planned));

        _db.Repo.ActualizeObjectsEdited(new[] { Whole(planned) }, Moment(), Term, null, NoValues, NoValues);

        var fact = Info(Obj("Кирпич"));
        Assert.False(fact.Planned);
        Assert.Equal(5, fact.Quantity);
    }

    [Fact]
    public void Актуализация_одного_объекта()
    {
        Add("Кирпич", qty: 5, term: Term);

        _db.Repo.ActualizeObject(Obj("Кирпич"));

        Assert.False(Info(Obj("Кирпич")).Planned);
    }

    [Fact]
    public void Фактический_обмен()
    {
        var petrov = _db.AddSubject("Петров", own: true);
        Add("Гвоздь", qty: 3);
        Add("Доска", qty: 2, subject: petrov);

        var moment = Moment();
        _db.Repo.ExchangeObjects(_db.Me, petrov, new[] { Whole(Obj("Гвоздь")) },
            new[] { Whole(Obj("Доска", petrov)) }, Side(moment, moment), Side(moment, moment), 12);

        Assert.Equal(2, Info(Obj("Доска")).Quantity);
        Assert.Equal(3, Info(Obj("Гвоздь", petrov)).Quantity);
    }

    [Fact]
    public void Плановая_передача_существующего_объекта()
    {
        var petrov = _db.AddSubject("Петров", own: true);
        Add("Гвоздь", qty: 3);

        _db.Repo.ExchangePlanned(_db.Me, petrov, new[] { Whole(Obj("Гвоздь")) }, Array.Empty<MergePartInput>(),
            Side(Moment(), Term), Side(Moment(), Term), 11);

        var promised = Info(Obj("Гвоздь", petrov));
        Assert.True(promised.Planned);
        Assert.Equal(3, promised.Quantity);
    }

    [Fact]
    public void Правка_и_частичная_отмена_планового_выбытия()
    {
        _db.Repo.RegisterPlannedDeparture(_db.Me, "Сахар", 0, 5m, Term, null);
        Assert.NotNull(_db.Repo.GetNegativePlanPreview(Obj("Сахар")));

        _db.Repo.ModifyNegativePlan(Obj("Сахар"), "Сахар", Term.AddDays(1), null);
        _db.Repo.CancelNegativePlan(Obj("Сахар"), 2m, null);

        Assert.Equal(-3, Info(Obj("Сахар")).Quantity);
    }

    [Fact]
    public void Получение_от_чужого()
    {
        var stranger = _db.AddSubject("Сидоров");
        var moment = Moment();

        _db.Repo.ReceiveObjects(_db.Me, stranger, new[] { new PlannedExchangeItem("Мука", 1, 2m) },
            Side(moment, moment));

        Assert.Equal(2d, Info(Obj("Мука")).Mass ?? 0d, 4);
    }

    [Fact]
    public void Сборка_будущей_датой_через_плановые_копии()
    {
        Add("Гвоздь", qty: 1);
        Add("Доска", qty: 1);

        Assemble("Ящик", Term, "Гвоздь", "Доска");

        var box = Info(Obj("Ящик"));
        Assert.True(box.Planned);
        Assert.True(box.Composite);
    }

    [Fact]
    public void Удаление_будущей_датой()
    {
        using var reserveOn = TestBase.ReserveOn();
        Add("Болт", qty: 5);

        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(Obj("Болт"), WholeObject: false, 2, null, null) },
            Moment(), Term, null, NoValues, NoValues);

        // Выбытие по-прежнему ПЛАНОВОЕ: болты никуда не ушли, всего их те же 5. Но с 12.09.2026
        // вещь под будущее выбытие РЕЗЕРВИРУЕТСЯ (решение пользователя), а резерв не вписывается в
        // живущий объект: куча делится авто-разрезанием — 2 в резерв под основание, 3 свободны.
        var live = _db.Repo.GetObjectsInfo(_db.LiveObjectIds())
            .Where(i => i.Name == "Болт" && !i.Planned)
            .ToList();

        Assert.Equal(5, live.Sum(i => i.Quantity ?? 0));
        Assert.Equal(2, live.Single(i => i.Reserved).Quantity);
        Assert.Equal(3, live.Single(i => !i.Reserved).Quantity);
    }
}
