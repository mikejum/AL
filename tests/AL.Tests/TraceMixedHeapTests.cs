using AL.Data;
using AL.Services;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 495 – ЧАСТЬ СМЕШАННОЙ КУЧИ В «ТРАССИРОВКЕ» ИДЁТ ЧЕРЕЗ ПРОМЕЖУТОЧНЫЕ ВЕРСИИ, ПРИ СОЕДИНЕНИИ ДЕЛИТСЯ ПО ПАРТИЯМ (вариант «В», решение
/// пользователя, 26.10.2026; случай «Лимона» его базы). «Лимон» 5 кг добавлен, 2 кг получено от чужого, авто-соединение в кучу 7 кг, над
/// кучей «Изменить» (Труд 3 ч), удалён 1 кг (по ФИФО – из добавленных). Прежде обход от остатка 6 кг шёл прямо к истокам партий и версий
/// кучи (соединение, «Изменить») не видел; теперь видит, а доли истоков – прежние, по партиям: добавленный 4 из 5 (0,8), полученный 2 из 2.
/// Вверх – зеркально: от добавленного «Лимона» остаток 6 кг – доля 4/6, удалённый 1 кг – целиком (1).
/// </summary>
[Collection("Настройки программы")]
public sealed class TraceMixedHeapTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;
    private static readonly DateTime T0 = new(2026, 5, 1, 10, 0, 0);
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public TraceMixedHeapTests(ITestOutputHelper output)
    {
        _out = output;
        AppClock.UseSystemTime = false;
        AppClock.Custom = T0.AddDays(10);
    }

    public void Dispose()
    {
        AppClock.UseSystemTime = true;
        _db.Dispose();
    }

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Live(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name && !i.Planned).Max(i => i.Id);

    private TraceResult Run(int root, bool upward)
        => _db.Repo.Trace(new TraceRequest(root, false, new Dictionary<TraceRuleKey, TraceWay>(), 50,
            Array.Empty<AL.Data.TraceCondition>(), true, true, false, Upward: upward, StopConditions: Array.Empty<AL.Data.TraceCondition>(),
            RootWay: TraceWay.Node));

    private int OperationOf(int id) => _db.OperationThatCreated(id);

    [Fact]
    public void Тест495_часть_смешанной_кучи_через_версии_доли_по_партиям()
    {
        var other = _db.AddSubject("Кургузов");
        var t1 = T0.AddHours(1);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, t1, new[] { new ObjectAddData(CatalogRef("Лимон"), t1, null, 5.0, null) }, NoValues, NoValues);
        var added = Live("Лимон");
        var t2 = T0.AddHours(2);
        _db.Repo.ReceiveObjects(_db.Me, other, new[] { new PlannedExchangeItem("Лимон", Measures.Mass.Code, 2m) },
            new ExchangeSideInput(t2, t2, null, NoValues, NoValues, NoValues));
        var heap = Live("Лимон");
        Assert.Equal(20, OperationOf(heap));                 // куча 7 кг – авто-соединение
        var t3 = T0.AddHours(3);
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(heap, null, 7.0, null, WorkTime: 3d) }, t3, t3, null, NoValues, NoValues, NoValues);
        var changed = Live("Лимон");
        Assert.Equal(9, OperationOf(changed));
        var t4 = T0.AddHours(4);
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(changed, false, null, 1.0, null) }, t4, t4, null, NoValues, NoValues);
        var rest = Live("Лимон");

        // Вниз: версии кучи пройдены, доли истоков – по партиям.
        var down = Run(rest, upward: false);
        var shares = down.Visited.GroupBy(v => v.ObjectId).ToDictionary(g => g.Key, g => g.First().Share);
        _out.WriteLine("вниз: " + string.Join("; ", down.Visited.Select(v => $"#{v.ObjectId} {OperationOf(v.ObjectId)} {v.Share:0.####}")));
        Assert.Contains(changed, shares.Keys);             // «Изменить» над кучей – прежде пропускался
        Assert.Contains(heap, shares.Keys);                // само соединение – тоже
        Assert.Equal(6d / 7d, shares[changed]!.Value, 4);
        Assert.Equal(0.8, shares[added]!.Value, 4);         // 4 кг из 5 добавленных (ФИФО)
        var received = shares.Keys.Single(id => OperationOf(id) is 11 or 22 && id != rest);
        Assert.Equal(1d, shares[received]!.Value, 4);      // 2 кг из 2 полученных

        // Вверх от добавленного: остаток 6 кг – 4/6 его, удалённый 1 кг – целиком его.
        var up = Run(added, upward: true);
        var upShares = up.Visited.GroupBy(v => v.ObjectId).ToDictionary(g => g.Key, g => g.First().Share);
        _out.WriteLine("вверх: " + string.Join("; ", up.Visited.Select(v => $"#{v.ObjectId} {OperationOf(v.ObjectId)} {v.Share:0.####}")));
        Assert.Contains(changed, upShares.Keys);
        Assert.Equal(4d / 6d, upShares[rest]!.Value, 4);
        var removed = upShares.Keys.Single(id => id != rest && OperationOf(id) is 3 or 4 && _db.Repo.GetObjectsInfo(new[] { id }).Single().Amounts.Value(Measures.Mass) == 1m);
        Assert.Equal(1d, upShares[removed]!.Value, 4);

        // Таблица и сеть используют общую память чтения. Прогрев другого корня и направления
        // не должен менять партии, доли, порядок посещений или пути находок.
        using (_db.Repo.ReadMemo())
        {
            foreach (var (root, upward, expected) in new[] { (rest, false, down), (added, true, up), (rest, false, down) })
            {
                var repeated = Run(root, upward);
                Assert.Equal(expected.Visited, repeated.Visited);
                Assert.Equal(expected.Finds.Select(f => (f.ObjectId, f.Share, f.Path)),
                    repeated.Finds.Select(f => (f.ObjectId, f.Share, f.Path)));
                Assert.Equal(expected.Messages, repeated.Messages);
            }
        }
    }
}
