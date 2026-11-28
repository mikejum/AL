using AL.Data;
using AL.Services;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 309 (решение пользователя, 16.10.2026): в правилах обхода «Трассировки» «Актуализировать» разделено на «Актуализировать
/// обязательства» (план с контрагентом) и «Актуализировать необязательства» (план без контрагента); строки «Отработать» (15) нет –
/// её писало прежнее «Отработать самому», прежние записи не учитываются.
/// </summary>
[Collection("Настройки программы")]
public sealed class TraceActualizeVariantTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public TraceActualizeVariantTests() => AppClock.UseSystemTime = true;

    public void Dispose() => _db.Dispose();

    [Fact]
    public void Строки_правил()
    {
        var rows = TraceOperations.All.Where(r => r.Operation == 10).ToList();
        Assert.Equal(new[] { "Актуализировать обязательства", "Актуализировать необязательства" }, rows.Select(r => r.Caption));
        Assert.Equal(new[] { 0, TraceRuleKey.NonObligation }, rows.Select(r => r.Variant));
        Assert.DoesNotContain(TraceOperations.All, r => r.Operation == 15);
        Assert.Equal("10:PlanFulfilment", new TraceRuleKey(10, LinkKind.PlanFulfilment).ToString());   // прежний ключ сохранённых
        Assert.Equal("10:PlanFulfilment:1", new TraceRuleKey(10, LinkKind.PlanFulfilment, 1).ToString());
    }

    [Fact]
    public void Необязательство_по_своему_правилу()
    {
        var name = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Песок" });
        var term = _t0.AddDays(30);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, _t0,
            new[] { new ObjectAddData(name, term, null, null, null, Values: Amounts.Single(Measures.Mass, 3m)) }, NoValues, NoValues);
        var plan = _db.LiveObjectIds().Single();
        _db.Repo.ActualizeObjectsEdited(new[] { new MergePartInput(plan, true, null, null, null) }, _t0.AddMinutes(1), term, null,
            NoValues, NoValues);
        var fact = _db.LiveObjectIds().Single();

        TraceResult Run(int variant) => _db.Repo.Trace(new TraceRequest(fact, false,
            new Dictionary<TraceRuleKey, TraceWay> { [new TraceRuleKey(10, LinkKind.PlanFulfilment, variant)] = TraceWay.Stop }, 50,
            Array.Empty<AL.Data.TraceCondition>(), true, true, false));

        // Остановка на обязательствах необязательство не трогает – обход доходит до плана.
        Assert.Contains(Run(0).Finds, n => n.ObjectId == plan);
        // Остановка на необязательствах – ветвь кончается на факте.
        var stopped = Run(TraceRuleKey.NonObligation);
        Assert.DoesNotContain(stopped.Finds, n => n.ObjectId == plan);
        Assert.Contains(stopped.Finds, n => n.ObjectId == fact);
    }
}
