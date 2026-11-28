using AL.Data;
using AL.Services;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 243 – ПАРТИИ СМЕШАННОЙ КУЧИ ПРИ ИЗЪЯТИИ ЧАСТИ (найдено сверкой «Трассировки», тест 242, 12.10.2026): куча «Доска» 4 шт.
/// сложена из 2 досок, полученных от Анны, и 2 добавленных; сборки берут по одной доске. Партии остатка обязаны сохранять обе
/// партии – сумма партий кучи равна её количеству, исток каждой доски известен.
/// </summary>
[Collection("Настройки программы")]
public sealed class LotsMixedHeapTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public LotsMixedHeapTests(ITestOutputHelper output)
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

    private int Obj(string name)
        => _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
           ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");

    private void Add(string name, int qty)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null) }, NoValues, NoValues);
    }

    private void Merge(string result, params MergePartInput[] parts)
    {
        var m = Moment();
        _db.Repo.MergeObjectParts(parts, m, m, result, new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: false, newSum: null, newQty: 1, newMass: null);
    }

    private static MergePartInput Pieces(int id, decimal qty) => MergePartInput.Of(id, false, Amounts.Single(Measures.Qty, qty));

    private ExchangeSideInput Side()
    {
        var m = Moment();
        return new ExchangeSideInput(m, m, null, NoValues, NoValues, NoValues);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void AcceptMergePreservesStoredLotValuesDatesAndOrder(int measureCode)
    {
        using var reserveDisabled = TestBase.Reserve(false);
        const string name = "Проверка партий";
        var objRef = CatalogRef(name);
        var measure = Measures.ByCode(measureCode);
        var first = Moment();
        var later = Moment();
        var dates = new[] { first, later, later };
        var values = new[] { 1.23455m, 2.34565m, 3.45675m };
        for (var i = 0; i < dates.Length; i++)
        {
            _db.Repo.AddObjectsWithMerge(_db.Me, null, dates[i],
                new[] { new ObjectAddData(objRef, dates[i], null, null, null,
                    Values: Amounts.Single(measure, values[i])) }, NoValues, NoValues);
        }

        using var connection = new OleDbConnection(_db.ConnectionString);
        connection.Open();
        using var command = new OleDbCommand(
            $"SELECT [ID], [Дата создания], [{measure.Column}] FROM [Объекты] WHERE [Объект] = ? ORDER BY [ID]", connection);
        command.Parameters.AddWithValue("?", objRef);
        using var reader = command.ExecuteReader();
        var stored = new List<(int Id, DateTime Created, decimal Value)>();
        while (reader.Read())
        {
            stored.Add((Convert.ToInt32(reader[0]), Convert.ToDateTime(reader[1]), measure.Read(reader)!.Value));
        }

        Assert.Equal(5, stored.Count);
        var expected = new[] { stored[0], stored[1], stored[3] };
        Assert.Equal(dates, expected.Select(row => row.Created));
        var lots = _db.Repo.GetLots(stored[4].Id);
        Assert.Equal(expected, lots.Select(lot => (lot.Origin, lot.Created, lot.Value)).ToArray());
        Assert.Equal(lots.Select(lot => lot.Id).OrderBy(id => id), lots.Select(lot => lot.Id));
    }

    /// <summary>Живые партии объекта: исток → количество.</summary>
    private List<(int Origin, decimal Qty)> LiveLots(int objectId)
    {
        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        using var cmd = new OleDbCommand(
            "SELECT [Исток], [Количество] FROM [Фифо] WHERE [Объект] = ? AND [Выбыл] IS NULL ORDER BY [ID]", conn);
        cmd.Parameters.AddWithValue("?", objectId);
        using var r = cmd.ExecuteReader();
        var list = new List<(int, decimal)>();
        while (r.Read())
        {
            list.Add((Convert.ToInt32(r[0]), Convert.ToDecimal(r[1])));
        }

        return list;
    }

    [Fact]
    public void а_Остаток_смешанной_кучи_хранит_обе_партии()
    {
        var anna = _db.AddSubject("Анна");
        _db.Repo.ReceiveObjects(_db.Me, anna, new[] { new PlannedExchangeItem("Доска", 0, 2m) }, Side());
        var received = Obj("Доска");
        Add("Доска", 2);
        Add("Ножка", 8);
        var heap = Obj("Доска");
        Assert.Equal(4m, LiveLots(heap).Sum(l => l.Qty));

        Merge("Стол", Pieces(Obj("Ножка"), 4), Pieces(Obj("Доска"), 1));
        var rest1 = Obj("Доска");
        var lots1 = LiveLots(rest1);
        Assert.Equal(3m, lots1.Sum(l => l.Qty));
        Assert.Equal(1m, lots1.Where(l => l.Origin == received).Sum(l => l.Qty));

        Merge("Стол", Pieces(Obj("Ножка"), 4), Pieces(Obj("Доска"), 1));
        var rest2 = Obj("Доска");
        var lots2 = LiveLots(rest2);
        Assert.Equal(2m, lots2.Sum(l => l.Qty));
        Assert.DoesNotContain(lots2, l => l.Origin == received);
    }

    /// <summary>
    /// ВЫБЫВШАЯ КУЧА – ПАРТИИ ЗА ВСЮ ЖИЗНЬ (ошибка, 12.10.2026): изъятие части помечает выбывшими только взятые партии, нетронутые
    /// остаются живыми строками выбывшей кучи. Классификатор связей читал лишь живые – куча 3 шт. (1 доска Анны и 2 добавленные)
    /// после второго стола казалась однородной, остаток 2 шт. шёл её долей 2/3, и в гарнитуре выходило 1⅓ добавленной доски вместо 2.
    /// </summary>
    [Fact]
    public void б_Связи_выбывшей_кучи_по_всем_её_партиям()
    {
        var anna = _db.AddSubject("Анна");
        _db.Repo.ReceiveObjects(_db.Me, anna, new[] { new PlannedExchangeItem("Доска", 0, 2m) }, Side());
        var received = Obj("Доска");
        Add("Доска", 2);
        var added = LiveLots(Obj("Доска")).Single(l => l.Origin != received).Origin;
        Add("Ножка", 8);
        Merge("Стол", Pieces(Obj("Ножка"), 4), Pieces(Obj("Доска"), 1));
        var rest1 = Obj("Доска");
        Merge("Стол", Pieces(Obj("Ножка"), 4), Pieces(Obj("Доска"), 1));
        var rest2 = Obj("Доска");
        Merge("Гарнитур", new MergePartInput(rest2, true, null, null, null), new MergePartInput(Obj("Стол"), true, null, null, null));

        var links1 = _db.Repo.GetObjectLinks(rest1).Links;
        Assert.All(links1, l => Assert.Equal(LinkKind.HeapTerm, l.Kind));
        Assert.Equal(0.5d, links1.Single(l => l.ParentId == received).Weight!.Value, 6);
        Assert.Equal(1d, links1.Single(l => l.ParentId == added).Weight!.Value, 6);

        var links2 = _db.Repo.GetObjectLinks(rest2).Links;
        var only = Assert.Single(links2);
        Assert.Equal(LinkKind.HeapTerm, only.Kind);
        Assert.Equal(added, only.ParentId);
        Assert.Equal(1d, only.Weight!.Value, 6);
    }
}
