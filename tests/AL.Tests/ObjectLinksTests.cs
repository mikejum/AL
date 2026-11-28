using AL.Data;
using AL.Services;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 240 – КЛАССИФИКАТОР СВЯЗЕЙ (модель «Трассировки», решение пользователя 12.10.2026; GetObjectLinks): на каждый тип
/// связи – сценарий операций и ожидаемые предок, тип и доля w (какая часть предка ушла в объект).
/// </summary>
[Collection("Настройки программы")]
public sealed class ObjectLinksTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public ObjectLinksTests(ITestOutputHelper output)
    {
        _out = output;
        _db = new TestBase();
        AppClock.UseSystemTime = true;
    }

    public void Dispose() => _db.Dispose();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Obj(string name, int? subject = null)
        => _db.Repo.FindCurrentObjectByCatalog(subject ?? _db.Me, CatalogRef(name), allowNegative: true)
           ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");

    private int Add(string name, int? qty = null, double? mass = null, int? subject = null)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(subject ?? _db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, mass, null) }, NoValues, NoValues);
        return Obj(name, subject);
    }

    private void Merge(string result, bool mix, int? newQty, double? newMass, params MergePartInput[] parts)
    {
        var m = Moment();
        _db.Repo.MergeObjectParts(parts, m, m, result, new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: mix, newSum: null, newQty: newQty, newMass: newMass);
    }

    private static MergePartInput Whole(int id) => new(id, true, null, null, null);

    private ExchangeSideInput Side(DateTime? op = null)
    {
        var m = Moment();
        return new ExchangeSideInput(m, op ?? m, null, NoValues, NoValues, NoValues);
    }

    private ObjectLinks Links(int id)
    {
        var l = _db.Repo.GetObjectLinks(id);
        _out.WriteLine($"объект {id}: операция {l.OperationNumber} (служебная: {l.ServiceOperation}), граница {l.Boundary}, отправитель {l.SenderId}");
        foreach (var x in l.Links)
        {
            _out.WriteLine($"  ← {x.ParentId} {x.Kind} w={x.Weight?.ToString("0.####") ?? "?"} {x.Note}");
        }

        return l;
    }

    private static ObjectLink One(ObjectLinks l) => Assert.Single(l.Links);

    [Fact]
    public void а_Добавить_граница()
    {
        var l = Links(Add("Доска", qty: 2));
        Assert.Equal(LinkBoundary.Added, l.Boundary);
        Assert.Empty(l.Links);
    }

    [Fact]
    public void б_Изменить_продолжение()
    {
        var board = Add("Доска", qty: 2);
        var m = Moment();
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(board, 2, null, null, Name: "Полка") }, m, m, null, NoValues, NoValues, NoValues);
        var link = One(Links(Obj("Полка")));
        Assert.Equal((board, LinkKind.Continuation, 1d), (link.ParentId, link.Kind, link.Weight!.Value));
    }

    [Fact]
    public void в_Разделить_доля_по_штукам()
    {
        var bolts = Add("Болт", qty: 5);
        var m = Moment();
        _db.Repo.SplitObjectElementary(bolts,
            new[] { new SplitPartInput("Болт малый", 2, null, null), new SplitPartInput("Болт", 3, null, null) },
            m, m, null, NoValues, NoValues, NoValues, byCount: true);
        var link = One(Links(Obj("Болт малый")));
        Assert.Equal(bolts, link.ParentId);
        Assert.Equal(LinkKind.Share, link.Kind);
        Assert.Equal(0.4d, link.Weight!.Value, 6);
    }

    [Fact]
    public void г_Разрезать_элементарного_доля_по_массе()
    {
        var bar = Add("Пруток", mass: 10d);
        var m = Moment();
        _db.Repo.SplitObjectElementary(bar,
            new[] { new SplitPartInput("Пруток короткий", null, 2.5d, null), new SplitPartInput("Пруток", null, 7.5d, null) },
            m, m, null, NoValues, NoValues, NoValues, byCount: false);
        var link = One(Links(Obj("Пруток короткий")));
        Assert.Equal((bar, LinkKind.Share), (link.ParentId, link.Kind));
        Assert.Equal(0.25d, link.Weight!.Value, 6);
    }

    [Fact]
    public void д_Собрать_сборка()
    {
        var leg = Add("Ножка", qty: 4);
        var top = Add("Доска", qty: 1);
        Merge("Стол", mix: false, newQty: 1, newMass: null, Whole(leg), Whole(top));
        var table = Obj("Стол");

        var assembled = Links(table);
        Assert.Equal(new[] { leg, top }.OrderBy(x => x), assembled.Links.Select(x => x.ParentId).OrderBy(x => x));
        Assert.All(assembled.Links, x => Assert.Equal((LinkKind.Assembly, 1d), (x.Kind, x.Weight!.Value)));
    }

    [Fact]
    public void ж_Сплавить_плавка()
    {
        var copper = Add("Медь", mass: 3d);
        var tin = Add("Олово", mass: 1d);
        Merge("Бронза", mix: true, newQty: null, newMass: 4d, Whole(copper), Whole(tin));
        var l = Links(Obj("Бронза"));
        Assert.Equal(new[] { copper, tin }.OrderBy(x => x), l.Links.Select(x => x.ParentId).OrderBy(x => x));
        Assert.All(l.Links, x => Assert.Equal(LinkKind.Melt, x.Kind));
    }

    [Fact]
    public void з_Авто_соединение_штуки_кучи()
    {
        var first = Add("Гвоздь", qty: 3);
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef("Гвоздь"), moment, 2, null, null) }, NoValues, NoValues);
        var heap = Obj("Гвоздь");
        Assert.NotEqual(first, heap);

        var l = Links(heap);
        Assert.Contains(l.Links, x => x.ParentId == first);
        Assert.All(l.Links, x => Assert.Equal(LinkKind.HeapTerm, x.Kind));
    }

    [Fact]
    public void и_Разобрать_прежнее_я()
    {
        var leg = Add("Ножка", qty: 4);
        var top = Add("Доска", qty: 1);
        Merge("Стол", mix: false, newQty: 1, newMass: null, Whole(leg), Whole(top));
        var m = Moment();
        _db.Repo.DisassembleObject(Obj("Стол"), new[] { new DisassemblePartInput(new[] { 1 }, "Доска", 0m) },
            "Стол", 0m, m, m, null, NoValues, NoValues, NoValues);

        var link = One(Links(Obj("Доска")));
        Assert.Equal((top, LinkKind.PreviousSelf, 1d), (link.ParentId, link.Kind, link.Weight!.Value));
    }

    [Fact]
    public void к_Разложить_извлечение()
    {
        var copper = Add("Медь", mass: 3d);
        var tin = Add("Олово", mass: 1d);
        Merge("Бронза", mix: true, newQty: null, newMass: 4d, Whole(copper), Whole(tin));
        var bronze = Obj("Бронза");
        var m = Moment();
        _db.Repo.DecomposeObject(bronze,
            new[]
            {
                new DecomposePartInput(CatalogRef("Медь"), "Медь", 3d, null, Chosen: true),
                new DecomposePartInput(CatalogRef("Олово"), "Олово", 1d, null, Chosen: false)
            },
            Whole(bronze), null, m, m, null, NoValues, NoValues, NoValues);

        var link = One(Links(Obj("Медь")));
        Assert.Equal((bronze, LinkKind.Extraction), (link.ParentId, link.Kind));
        Assert.Equal(0.75d, link.Weight!.Value, 6);
    }

    [Fact]
    public void л_Передача_своему_продолжение_от_чужого_граница()
    {
        var second = _db.AddSubject("Второй", own: true);
        var stranger = _db.AddSubject("Пётр");
        var board = Add("Доска", qty: 2);
        _db.Repo.ExchangeObjects(_db.Me, second, new[] { Whole(board) }, Array.Empty<MergePartInput>(), Side(), Side(),
            OperationVerbs.Transfer);
        var link = One(Links(Obj("Доска", second)));
        Assert.Equal((board, LinkKind.Continuation), (link.ParentId, link.Kind));

        _db.Repo.ReceiveObjects(_db.Me, stranger, new[] { new PlannedExchangeItem("Кирпич", 0, 10m) }, Side());
        var received = Links(Obj("Кирпич"));
        Assert.Equal(LinkBoundary.Received, received.Boundary);
        Assert.Equal(stranger, received.SenderId);
    }

    [Fact]
    public void м_Актуализация_исполнение_плана()
    {
        var stranger = _db.AddSubject("Пётр");
        var side = Side(AppClock.Now.AddDays(5));
        _db.Repo.ReceiveObjects(_db.Me, stranger, new[] { new PlannedExchangeItem("Кирпич", 0, 10m) }, side);
        var plan = Obj("Кирпич");
        Assert.True(_db.Repo.GetObjectsInfo(new[] { plan })[0].Planned);

        _db.Repo.ActualizeObject(plan);
        var fact = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == "Кирпич" && !i.Planned).Id;
        var link = One(Links(fact));
        Assert.Equal((plan, LinkKind.PlanFulfilment), (link.ParentId, link.Kind));
    }

    [Fact]
    public void н_Разрезать_составного_кусок()
    {
        var leg = Add("Ножка", qty: 4);
        var top = Add("Доска", qty: 1, mass: 10d);
        Merge("Стол", mix: false, newQty: 1, newMass: null, Whole(leg), Whole(top));
        var table = Obj("Стол");
        var m = Moment();
        _db.Repo.SplitObjectElementary(table,
            new[] { new SplitPartInput("Обломок А", 1, 4d, null), new SplitPartInput("Обломок Б", 1, 6d, null) },
            m, m, null, NoValues, NoValues, NoValues, byCount: false);

        // Доля куска составного – по массе (решение пользователя, 12.10.2026): 4 кг из 10.
        var link = One(Links(Obj("Обломок А")));
        Assert.Equal((table, LinkKind.CompositePiece), (link.ParentId, link.Kind));
        Assert.Equal(0.4d, link.Weight!.Value, 6);
    }
}
