using System.Data.OleDb;
using AL.Data;
using AL.Services;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ШТУЧНАЯ КУЧА С МАССОЙ И БЕЗ НЕЁ (найдено при тестах 53–54, 17.09.2026).
/// 1. Партии («Фифо») узнавали меру объекта по числам: штучный сплав несёт и массу частей и сходил
///    за весовой. «Разделить» раздавал тогда партии по массе — все доставались одной части, а
///    остаток кучи оставался без партий. Мера — по эталону названия («Фт»).
/// 2. «Вещественный состав» считал долю части только по массам: у штучной кучи без массы доля
///    выходила нулевой, и массы веществ пропадали. Доля — по мере делившегося объекта.
/// </summary>
[Collection("Настройки программы")]
public sealed class PieceHeapShareTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private readonly bool _wasSingleUnit = UserSettings.Current.CompositionForSingleUnit;
    private int _step;

    public PieceHeapShareTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        UserSettings.Current.CompositionForSingleUnit = false;   // состав кучи целиком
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
            : _db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = name });

    private int Obj(string name)
        => _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
           ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");

    private void Add(string name, int? qty, double? mass)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, mass, null) }, NoValues, NoValues);
    }

    /// <summary>А (2 кг) и Б (4 шт.) сплавлены в штучный В (6 шт.), затем В разделён на В и Г по 3 шт.</summary>
    private void MeltAndDivide(double? meltMass, double? partMass)
    {
        Add("А", null, 2d);
        Add("Б", 4, null);

        var moment = Moment();
        _db.Repo.MergeObjectParts(
            new[]
            {
                new MergePartInput(Obj("А"), WholeObject: true, null, null, null),
                new MergePartInput(Obj("Б"), WholeObject: true, null, null, null)
            },
            moment, moment, "В", new Dictionary<string, object?>(), null,
            NoValues, NoValues, NoValues, mix: true, newSum: null, newQty: 6, newMass: meltMass);

        moment = Moment();
        _db.Repo.SplitObjectElementary(Obj("В"),
            new[] { new SplitPartInput("В", 3, partMass, null), new SplitPartInput("Г", 3, partMass, null) },
            moment, moment, null, NoValues, NoValues, NoValues, byCount: true);
    }

    /// <summary>Живые партии объекта: (количество, масса).</summary>
    private List<(int Qty, double Mass)> LiveLots(int owner)
    {
        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        using var cmd = new OleDbCommand(
            $"SELECT [{Lots.Quantity}], [{Lots.Mass}] FROM [{Lots.Table}] WHERE [{Lots.Owner}] = ? AND [Выбыл] IS NULL", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = owner;
        using var r = cmd.ExecuteReader();
        var list = new List<(int, double)>();
        while (r.Read())
        {
            list.Add((r[0] is DBNull ? 0 : Convert.ToInt32(r[0]), r[1] is DBNull ? 0d : Convert.ToDouble(r[1])));
        }

        return list;
    }

    [Fact]
    public void Разделение_штучного_сплава_с_массой_делит_партии_по_количеству()
    {
        MeltAndDivide(meltMass: null, partMass: 1d);

        foreach (var name in new[] { "В", "Г" })
        {
            var lots = LiveLots(Obj(name));
            _out.WriteLine($"«{name}»: " + string.Join("; ", lots.Select(l => $"К={l.Qty} М={l.Mass}")));
            Assert.NotEmpty(lots);
            Assert.Equal(3, lots.Sum(l => l.Qty));
            Assert.All(lots, l => Assert.Equal(0d, l.Mass));
        }
    }

    /// <remarks>
    /// Единственный штучный итог сохраняет источники целиком (22.11.2026). Половина кучи содержит половину
    /// известной массы источника «А»: 1 кг, даже если собственная масса штучного итога не задана.
    /// </remarks>
    [Fact]
    public void Состав_половины_штучной_кучи_без_массы()
    {
        MeltAndDivide(meltMass: 0d, partMass: null);

        foreach (var name in new[] { "В", "Г" })
        {
            var parts = _db.Repo.GetMaterialComposition(Obj(name)).Parts;
            _out.WriteLine($"«{name}»: " + string.Join("; ", parts.Select(p => $"{p.Name} К={p.Quantity} М={p.Mass}")));
            Assert.Equal(1d, parts.Single(p => p.Name == "А").Mass);
        }
    }
}
