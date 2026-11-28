using AL.Data;
using AL.Services;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ ПОЛЬЗОВАТЕЛЯ № 65 (17.09.2026). Вещественный состав.
/// А (1 шт.) и Б (2 шт.) сплавлены в В (100 кг), от В отрезан Г (20 кг). Состав Г:
/// а) вещества – А и Б;
/// б) коэффициентов К↔М нет – доли не определяются;
/// в) коэффициенты есть (А – 70, Б – 15) – в Г содержится 14 А и 6 Б;
///    13.10.2026: коэффициенты с количеством – у пар «исходный → итоговый» (А → В, Б → В), а не у названий;
/// г) коэффициенты – современные или исторические, по отметке «Считать коэффициенты перевода»
///    в «Остатках и оборотах».
/// </summary>
[Collection("Настройки программы")]
public sealed class CompositionFactorsTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private readonly bool _wasSingleUnit = UserSettings.Current.CompositionForSingleUnit;
    private int _step;

    public CompositionFactorsTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        UserSettings.Current.CompositionForSingleUnit = false;
    }

    public void Dispose()
    {
        UserSettings.Current.CompositionForSingleUnit = _wasSingleUnit;
        _db.Dispose();
    }

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Obj(string name)
        => _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
           ?? throw new InvalidOperationException($"объекта «{name}» нет");

    private void Add(string name, int qty)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null) }, NoValues, NoValues);
    }

    private void Scenario()
    {
        Add("А", 1);
        Add("Б", 2);

        var moment = Moment();
        _db.Repo.MergeObjectParts(
            new[]
            {
                new MergePartInput(Obj("А"), WholeObject: true, null, null, null),
                new MergePartInput(Obj("Б"), WholeObject: true, null, null, null)
            },
            moment, moment, "В", new Dictionary<string, object?>(), null,
            NoValues, NoValues, NoValues, mix: true, newSum: null, newQty: null, newMass: 100d);

        moment = Moment();
        _db.Repo.SplitObjectElementary(Obj("В"),
            new[] { new SplitPartInput("В", null, 80d, null), new SplitPartInput("Г", null, 20d, null) },
            moment, moment, null, NoValues, NoValues, NoValues);
    }

    /// <summary>
    /// Пара «исходный → В» вида «К↔М» (13.10.2026: коэффициенты с количеством – у пар) моментом <paramref name="moment"/>:
    /// журнал пары помечается часами Системы, поэтому на время записи они переводятся.
    /// </summary>
    private void Pair(string source, double value, DateTime moment)
    {
        var (system, custom) = (AppClock.UseSystemTime, AppClock.Custom);
        AppClock.UseSystemTime = false;
        AppClock.Custom = moment;
        try
        {
            var existing = _db.Repo.GetPairFactors(Factors.QtyMass).Rows.Cast<System.Data.DataRow>()
                .FirstOrDefault(r => Equals(r[PairFactors.Source], source));
            Assert.Null(_db.Repo.SavePairFactor(existing is null ? null : (int)existing[PairFactors.Id],
                Factors.QtyMass, source, "В", value));
        }
        finally
        {
            (AppClock.UseSystemTime, AppClock.Custom) = (system, custom);
        }
    }

    private IReadOnlyList<MaterialPart> Composition(string what)
    {
        var result = _db.Repo.GetMaterialComposition(Obj("Г"));
        _out.WriteLine($"{what}: количествам можно верить – {result.QuantityKnown}");
        foreach (var p in result.Parts)
        {
            _out.WriteLine($"  {p.Name}\tК={p.Quantity}\tМ={p.Mass?.ToString("0.####") ?? "?"}");
        }

        return result.Parts;
    }

    [Fact]
    public void Тест65_без_коэффициентов_доли_не_определяются()
    {
        Scenario();
        var parts = Composition("без коэффициентов");

        // а) вещества – А и Б
        Assert.Equal(new[] { "А", "Б" }, parts.Select(p => p.Name).OrderBy(n => n).ToArray());

        // б) доли не определены
        Assert.All(parts, p => Assert.Null(p.Mass));
    }

    [Fact]
    public void Тест65_с_коэффициентами_доли_определяются()
    {
        Scenario();
        Pair("А", 70d, _t0);
        Pair("Б", 15d, _t0);

        var parts = Composition("с коэффициентами");

        // в) 14 А и 6 Б: 20 кг делятся как 1 × 70 : 2 × 15
        Assert.Equal(14d, parts.Single(p => p.Name == "А").Mass!.Value, 4);
        Assert.Equal(6d, parts.Single(p => p.Name == "Б").Mass!.Value, 4);
    }

    [Fact]
    public void Тест65_коэффициенты_современные_и_исторические()
    {
        Scenario();

        // До сплавления у пары А → В коэффициент 70, после – 35; у Б → В всё время 15.
        Pair("А", 70d, _t0);
        Pair("А", 35d, _t0.AddDays(1));
        Pair("Б", 15d, _t0);

        // Момент коэффициентов – параметр системы (перенесён из настройки отчёта, 19.09.2026).
        var saved = UserSettings.Current.FactorAtPeriodEnd;
        try
        {
            // г) исторические – на момент сплавления: 70 и 15 → 14 и 6.
            UserSettings.Current.FactorAtPeriodEnd = true;
            var history = Composition("исторические");
            Assert.Equal(14d, history.Single(p => p.Name == "А").Mass!.Value, 4);
            Assert.Equal(6d, history.Single(p => p.Name == "Б").Mass!.Value, 4);

            // Единственный сплав содержит источники целиком (22.11.2026), кусок – их пятую часть.
            // Современный коэффициент меняет перевод этой доли в массу, без нормирования к прежним 20 кг.
            UserSettings.Current.FactorAtPeriodEnd = false;
            var modern = Composition("современные");
            Assert.Equal(0.2d * 35d, modern.Single(p => p.Name == "А").Mass!.Value, 3);
            Assert.Equal(0.2d * 2d * 15d, modern.Single(p => p.Name == "Б").Mass!.Value, 3);
        }
        finally
        {
            UserSettings.Current.FactorAtPeriodEnd = saved;
        }
    }
}
