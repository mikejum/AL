using AL.Data;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 232 (решение пользователя, 12.10.2026): «Остатки и обороты» – числовое поле «Число одноименных объектов (куч)». Одно
/// название – один объект, независимо от прочего (куч, мест, количества, плана). Остаток – число различных названий в наличии,
/// у итога группы – по всей группе (не сумма строк); оборот – прирост (конец минус начало).
/// </summary>
[Collection("Настройки программы")]
public sealed class NameCountTests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private void Add(string name, DateTime at, int? qty, double? mass = null, string? place = null)
    {
        _db.Repo.StageDefaultPlace(place);
        try
        {
            _db.Repo.AddObjectsWithMerge(_db.Me, null, at, new[] { new ObjectAddData(CatalogRef(name), at, qty, mass, null) },
                NoValues, NoValues);
        }
        finally
        {
            _db.Repo.StageDefaultPlace(null);
        }
    }

    private List<(string Label, Dictionary<string, string> Cells)> Report(DateTime from, DateTime to,
        params CharacteristicKey[] levels)
    {
        var result = new List<(string, Dictionary<string, string>)>();
        UiThread.Run(() =>
        {
            var report = new BalanceReportViewModel(_db.Repo, new MainHost.ShellStub(), new MainHost.DialogStub(),
                new BalanceReportParams(new List<int>(), from, to,
                    UseQty: true, UseMass: false, UseSum: false,
                    UseOpening: true, UseTurnover: true, UseClosing: true,
                    TurnoverNet: true, ShowIncome: true, ShowExpense: true,
                    levels, FilterPlanned: null, UseCost: false, UseNameCount: true));
            foreach (var r in report.Rows)
            {
                result.Add((r.Label.Trim(), r.Cells.ToDictionary(c => c.Key, c => c.Value.Trim())));
            }
        });
        return result;
    }

    private static decimal Num(string s) => s.Length == 0 ? 0m : decimal.Parse(s.Replace(" ", string.Empty).Replace(" ", string.Empty));

    [Fact]
    public void а_Одно_название_один_объект_у_группы_различные_названия()
    {
        var t0 = DateTime.Now.AddDays(-20);
        t0 = new DateTime(t0.Year, t0.Month, t0.Day, 10, 0, 0);
        Add("Стол", t0, 3, place: "Склад");   // две кучи одного названия в разных местах – один объект
        Add("Стол", t0, 2);
        Add("Сахар", t0, null, 5d);
        Assert.Equal(3, _db.LiveObjectIds().Count);

        var byName = Report(t0.AddDays(-1), t0.AddDays(10), new CharacteristicKey("Объект", "Название"));
        var table = byName.Single(r => r.Label == "Стол").Cells;
        Assert.Equal(1m, Num(table["close_names"]));
        Assert.Equal(5m, Num(table["close_qty"]));   // количество – как прежде

        // Итог группы (один субъект) – различные названия всей группы, а не сумма куч.
        var bySubject = Report(t0.AddDays(-1), t0.AddDays(10), new CharacteristicKey("Субъект", "Имя"));
        var me = Assert.Single(bySubject).Cells;
        Assert.Equal(0m, Num(me["open_names"]));
        Assert.Equal(2m, Num(me["close_names"]));
        Assert.Equal(2m, Num(me["turn_names"]));   // прирост: 2 на конец минус 0 на начало
    }

    [Fact]
    public void б_Оборот_прирост_числа_названий()
    {
        var t0 = DateTime.Now.AddDays(-30);
        t0 = new DateTime(t0.Year, t0.Month, t0.Day, 10, 0, 0);
        Add("Стол", t0, 1);                  // до периода
        Add("Стол", t0.AddDays(10), 4);      // в периоде, то же название – число не растёт
        Add("Шкаф", t0.AddDays(12), 1);      // в периоде, новое название

        var rows = Report(t0.AddDays(5), t0.AddDays(20), new CharacteristicKey("Субъект", "Имя"));
        var me = Assert.Single(rows).Cells;
        Assert.Equal(1m, Num(me["open_names"]));
        Assert.Equal(2m, Num(me["close_names"]));
        Assert.Equal(1m, Num(me["turn_names"]));
    }
}
