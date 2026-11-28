using AL.Data;
using AL.Services;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class TraceLaborSharedPathsTests : IDisposable
{
    private readonly TestBase _db = new();
    private static readonly DateTime Moment = new(2026, 5, 1, 10, 0, 0);
    private static readonly IReadOnlyList<PhaseValueData> Empty = Array.Empty<PhaseValueData>();

    public void Dispose() => _db.Dispose();

    private MergeObjectInfo Live(string name) => _db.Repo.GetObjectsInfo(_db.LiveObjectIds())
        .Single(o => !o.Planned && o.Name.Trim() == name);

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void Труд_проходит_через_кусок_составного_с_неизвестной_структурой(bool upward, bool shares, bool toTools)
    {
        _db.Repo.EnsureSubjectObject(_db.AddSubject("Работник", SubjectSide.WorkerTab), Moment);
        foreach (var (name, mass) in new[] { ("Основа", 4d), ("Крепление", 6d) })
        {
            var catalog = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
            _db.Repo.AddObjectsWithMerge(_db.Me, null, Moment,
                new[] { new ObjectAddData(catalog, Moment, 1, mass, null) }, Empty, Empty);
        }
        var at = Moment.AddMinutes(1);
        _db.Repo.PerformWork(new WorkDoneInput(_db.Me, new[] { new WorkToolInput(Live("Работник").Id, 8d) },
            new[] { Live("Основа").Id }, Array.Empty<WorkPayment>(),
            new ExchangeSideInput(at, at, null, Empty, Empty, Empty), at), new[] { 8d });
        var source = Live("Основа").Id;
        at = Moment.AddMinutes(2);
        _db.Repo.MergeObjectParts(new[]
        {
            new MergePartInput(source, true, null, null, null),
            new MergePartInput(Live("Крепление").Id, true, null, null, null)
        }, at, at, "Составной", new Dictionary<string, object?>(), null, Empty, Empty, Empty,
            mix: false, newQty: 1, newMass: null);
        var whole = Live("Составной").Id;
        at = Moment.AddMinutes(3);
        _db.Repo.SplitObjectElementary(whole,
            new[] { new SplitPartInput("Кусок А", 1, 4d, null), new SplitPartInput("Кусок Б", 1, 6d, null) },
            at, at, null, Empty, Empty, Empty, byCount: false);
        var piece = Live("Кусок А");
        Assert.True(_db.Repo.GetComposition(piece.Id, 50, false)!.PartsUnknown);
        Assert.Equal(3.2d, piece.Labor.Consumed, 4);

        var result = _db.Repo.Trace(new TraceRequest(upward ? source : piece.Id, false,
            new Dictionary<TraceRuleKey, TraceWay>(), 50, Array.Empty<TraceCondition>(), shares, true, true,
            Upward: upward, Labor: true, StopConditions: Array.Empty<TraceCondition>(),
            RootWay: TraceWay.Node, LaborToTools: toTools));

        Assert.Empty(result.Messages);
        Assert.NotEmpty(result.Root!.Children);
        Assert.Contains(result.Finds, n => n.ObjectId == whole && n.IsFind);
        var reached = Assert.Single(result.Finds, n => n.ObjectId == (upward ? piece.Id : source) && !n.OtherSide);
        Assert.True(reached.IsFind);
        if (shares)
        {
            Assert.Null(reached.Share);
            Assert.Null(reached.ConsumedShown(false));
            Assert.Null(reached.SpentShown(false));
        }
        else Assert.NotNull(reached.Share);
        Assert.All(result.Finds, n =>
        {
            Assert.Null(n.Impossible);
            Assert.Null(n.NotFound);
        });
        if (!upward && toTools)
            Assert.Contains(result.Finds, n => n.Name.Trim() == "Работник" && n.OtherSide);
    }

    private (int Root, int Source, int WorkerBefore, int WorkerAfter, int Left) Diamond(bool longerLeft = false, int layers = 1, int quantity = 2)
    {
        _db.Repo.EnsureSubjectObject(_db.AddSubject("Работник", SubjectSide.WorkerTab), Moment);
        var workerBefore = Live("Работник").Id;
        var name = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Основа" });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, Moment,
            new[] { new ObjectAddData(name, Moment, quantity, null, null) }, Empty, Empty);
        var at = Moment.AddMinutes(1);
        _db.Repo.PerformWork(new WorkDoneInput(_db.Me, new[] { new WorkToolInput(workerBefore, 8d) }, new[] { Live("Основа").Id },
            Array.Empty<WorkPayment>(), new ExchangeSideInput(at, at, null, Empty, Empty, Empty), at), new[] { 8d });
        var source = Live("Основа").Id;
        var workerAfter = Live("Работник").Id;
        at = Moment.AddMinutes(2);
        _db.Repo.SplitObjectElementary(source, new[] { new SplitPartInput("Левая", 1, null, null), new SplitPartInput("Правая", quantity - 1, null, null) },
            at, at, null, Empty, Empty, Empty, byCount: true);
        if (longerLeft)
        {
            at = Moment.AddMinutes(3);
            _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(Live("Левая").Id, 1, null, null, "Левая длинная") },
                at, at, null, Empty, Empty, Empty);
        }
        var left = Live(longerLeft ? "Левая длинная" : "Левая").Id;
        at = Moment.AddMinutes(4);
        _db.Repo.MergeObjectParts(new[]
        {
            new MergePartInput(Live(longerLeft ? "Левая длинная" : "Левая").Id, true, null, null, null),
            new MergePartInput(Live("Правая").Id, true, null, null, null)
        }, at, at, "Изделие", new Dictionary<string, object?>(), null, Empty, Empty, Empty, mix: false, newQty: layers > 1 ? 2 : 1, newMass: null);
        Assert.Equal(8d, Live("Изделие").Labor.Consumed, 6);
        var root = Live("Изделие").Id;
        for (var layer = 1; layer < layers; layer++)
        {
            at = Moment.AddMinutes(4 + 2 * layer);
            _db.Repo.SplitObjectElementary(root, new[] { new SplitPartInput($"Левая {layer}", 1, null, null), new SplitPartInput($"Правая {layer}", 1, null, null) },
                at, at, null, Empty, Empty, Empty, byCount: true);
            at = at.AddMinutes(1);
            _db.Repo.MergeObjectParts(new[]
            {
                new MergePartInput(Live($"Левая {layer}").Id, true, null, null, null),
                new MergePartInput(Live($"Правая {layer}").Id, true, null, null, null)
            }, at, at, $"Изделие {layer}", new Dictionary<string, object?>(), null, Empty, Empty, Empty, mix: false, newQty: 2, newMass: null);
            root = Live($"Изделие {layer}").Id;
        }
        return (root, source, workerBefore, workerAfter, left);
    }

    private TraceResult Trace(int root, string name, bool upward = false, bool labor = true, bool shares = true, bool all = false, int depth = 0,
        TraceFormula? formula = null, bool stopAfterTake = false)
        => _db.Repo.Trace(new TraceRequest(root, false, new Dictionary<TraceRuleKey, TraceWay>(), depth,
            new[] { new TraceCondition("Название", new[] { name }, new CharacteristicKey("Объект", "Название")) },
            shares, true, false, Upward: upward, Labor: labor, StopConditions: Array.Empty<TraceCondition>(),
            RootWay: TraceWay.Node, LaborToTools: !upward, AllDirections: all, Formula: formula, StopAfterTake: stopAfterTake));

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void Общий_труд_по_сходящимся_путям_учитывается_один_раз(bool upward, bool shares, bool all)
    {
        var graph = Diamond();
        var result = Trace(upward ? graph.WorkerBefore : graph.Root, upward ? "Изделие" : "Основа", upward, shares: shares, all: all);
        var find = Assert.Single(result.Finds, f => f.ObjectId == (upward ? graph.Root : graph.Source));
        Assert.Equal(8d, (upward ? find.SpentShown(false) : find.ConsumedShown(false))!.Value, 6);
        if (!upward) Assert.Equal(8d, find.ConsumedShown(true)!.Value, 6);
        Assert.Equal(result.Finds.Count, result.Finds.Select(f => (f.ObjectId, f.OtherSide)).Distinct().Count());
        Assert.Empty(result.Messages);
        Assert.True(result.Visited.Count <= result.Visited.Select(v => v.ObjectId).Distinct().Count() * 4);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Вещественные_доли_по_двум_путям_суммируются(bool stopAfterTake)
    {
        var graph = Diamond();
        var result = Trace(graph.Root, "Основа", labor: false, stopAfterTake: stopAfterTake);
        var finds = result.Finds.Where(f => f.ObjectId == graph.Source).ToList();
        Assert.Equal(2, finds.Count);
        Assert.Equal(1d, finds.Sum(f => f.Share ?? 0), 6);
        Assert.Equal(8d, finds.Sum(f => f.ConsumedShown(false) ?? 0), 6);
    }

    [Fact]
    public void Более_короткий_путь_открывает_продолжение_за_пределом_первого_пути()
    {
        var graph = Diamond(longerLeft: true);
        var result = Trace(graph.Root, "Работник", depth: 3);
        var worker = Assert.Single(result.Finds, f => f.ObjectId == graph.WorkerAfter);
        Assert.Equal(8d, worker.ConsumedShown(true)!.Value, 6);
    }

    [Fact]
    public void Доля_общего_предка_пересчитывается_для_каждого_корня()
    {
        var graph = Diamond();
        using (_db.Repo.ReadMemo())
        {
            foreach (var (root, hours) in new[] { (graph.Root, 8d), (graph.Left, 4d), (graph.Root, 8d) })
            {
                var result = Trace(root, "Основа");
                var source = Assert.Single(result.Finds, f => f.ObjectId == graph.Source);
                Assert.Equal(hours, source.ConsumedShown(true)!.Value, 6);
                Assert.Empty(result.Messages);
            }
        }
    }

    [Fact]
    public void Тысячи_путей_не_превращаются_в_тысячи_учтённых_вкладов()
    {
        var graph = Diamond(layers: 13); // 8192 пути к одной исходной работе.
        var result = Trace(graph.Root, "Основа");
        var source = Assert.Single(result.Finds, f => f.ObjectId == graph.Source);
        Assert.Equal(8d, source.ConsumedShown(true)!.Value, 6);
        Assert.Equal(result.Visited.Count, result.Visited.Select(v => v.ObjectId).Distinct().Count());
        Assert.Empty(result.Messages);
    }

    [Fact]
    public void Формула_с_долей_проверяет_оба_пути_но_не_дублирует_труд()
    {
        var graph = Diamond(quantity: 4);
        var formula = TraceFormula.Parse("1 и \"К\" > 2", 1, out var error);
        Assert.Null(error);
        var result = Trace(graph.Root, "Основа", formula: formula);
        var source = Assert.Single(result.Finds, f => f.ObjectId == graph.Source);
        Assert.Equal(0.75d, source.Share!.Value, 6);
        Assert.Equal(8d, source.ConsumedShown(true)!.Value, 6);
        Assert.Empty(result.Messages);
    }

    [Fact]
    public void Останов_после_забора_не_проходит_за_общего_предка()
    {
        var graph = Diamond();
        var result = Trace(graph.Root, "Основа", stopAfterTake: true);
        Assert.Single(result.Finds, f => f.ObjectId == graph.Source);
        Assert.DoesNotContain(result.Visited, v => v.ObjectId == graph.WorkerAfter);
        Assert.Empty(result.Messages);
    }
}
