using System.Data.OleDb;
using System.Globalization;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 122 (этап 6 «новых измерителей», 02.10.2026). «Остатки и обороты» – поля «Объём», «Длина»,
/// «Площадь» наравне с массой:
/// а) остатки и обороты по объёму и длине – суммы движений; поле, не отмеченное в настройке, не
///    выводится; ключи ячеек vol, len, area;
/// б) масса объёмного заполняется переводом по «М↔О» (8 × 0,75 = 6); объём штучного – нет: коэффициенты с
///    количеством с 13.10.2026 у пар названий, отчёт количество не переводит;
/// в) стоимость объёмного – объём × цена (прежде считалась нулём: цена на объём не умножалась);
/// г) сохранённый отчёт несёт отметки «Объём», «Длина», «Площадь» (прежние читаются без них).
/// </summary>
[Collection("Настройки программы")]
public sealed class BalanceReportMeasuresTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private static readonly DateTime PeriodEnd = new(2026, 3, 1, 0, 0, 0);
    private int _step;

    public BalanceReportMeasuresTests(ITestOutputHelper output)
    {
        _out = output;
        AppClock.UseSystemTime = true;
    }

    public void Dispose() => _db.Dispose();

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private sealed class Dialog : IDialogService
    {
        public void ShowMessage(string message, string title = "AL") { }
        public void ShowError(string message, string title = "Ошибка") { }
        public bool Confirm(string message, string title = "Подтверждение") => true;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private sealed class Shell : IShellHost
    {
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) => true;
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Add(string name, Measure measure, decimal value)
    {
        var moment = _t0.AddDays(++_step);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, null, null, null, 0d, Values: Amounts.Single(measure, value)) },
            NoValues, NoValues);
        return _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
               ?? throw new InvalidOperationException($"объекта «{name}» нет");
    }

    private void SetPrice(string name, decimal price)
    {
        using (var conn = new OleDbConnection(_db.ConnectionString))
        {
            conn.Open();
            using var cmd = new OleDbCommand(
                $"UPDATE [{PriceCatalog.OwnerTable}] SET [{PriceCatalog.Price}] = ? WHERE [ID] = ?", conn);
            cmd.Parameters.Add("?", OleDbType.Currency).Value = price;
            cmd.Parameters.Add("?", OleDbType.Integer).Value = CatalogRef(name);
            cmd.ExecuteNonQuery();
        }

        _db.Repo.ArchivePrice(name, price, FactorValues.Empty, _t0);
    }

    private static readonly CharacteristicKey ByName = new("Объект", "Название");

    private BalanceReportViewModel Report(bool factors = false, bool cost = false, bool area = true)
        => new(_db.Repo, new Shell(), new Dialog(),
            new BalanceReportParams(new List<int>(), new DateTime(2026, 1, 1), PeriodEnd,
                UseQty: true, UseMass: true, UseSum: false,
                UseOpening: false, UseTurnover: true, UseClosing: true,
                TurnoverNet: true, ShowIncome: true, ShowExpense: true,
                new[] { ByName },
                UseCost: cost, PriceAtPeriodEnd: false,
                UseFactors: factors, FactorAtPeriodEnd: false, FilterPlanned: null,
                UseVolume: true, UseLength: true, UseArea: area));

    private double? Cell(BalanceReportViewModel report, string name, string key)
    {
        var row = report.Rows.FirstOrDefault(r => r.Label == name);
        Assert.True(row is not null, $"в отчёте нет строки «{name}»");
        var text = row!.Cells.TryGetValue(key, out var v) ? v.Trim() : string.Empty;
        _out.WriteLine($"{name}: {key} = «{text}»");
        return text.Length == 0 || text == "×"
            ? null
            : double.Parse(text.Replace(" ", string.Empty).Replace(" ", string.Empty), CultureInfo.CurrentCulture);
    }

    [Fact]
    public void а_Остатки_и_обороты_по_объёму_и_длине()
    {
        Add("Бензин", Measures.Volume, 5);
        Add("Бензин", Measures.Volume, 3);
        Add("Провод", Measures.Length, 10);

        var report = Report();
        Assert.Equal(8d, Cell(report, "Бензин", "close_vol"));
        Assert.Equal(8d, Cell(report, "Бензин", "turn_vol"));
        Assert.Equal(10d, Cell(report, "Провод", "close_len"));
        Assert.Equal(0d, Cell(report, "Бензин", "close_len") ?? 0d);
        Assert.Equal(0d, Cell(report, "Бензин", "close_mass") ?? 0d);   // без коэффициентов не переводится

        report = Report(area: false);
        var row = report.Rows.First(r => r.Label == "Бензин");
        Assert.DoesNotContain("close_area", row.Cells.Keys);
        Assert.Contains("close_vol", row.Cells.Keys);
    }

    [Fact]
    public void б_Перевод_коэффициентами_в_объём_и_из_объёма()
    {
        Add("Стол", Measures.Qty, 2);
        var fuel = Add("Бензин", Measures.Volume, 8);
        Assert.True(_db.Repo.SetObjectFactor(fuel, Factors.MassVolume, 0.75));

        // (13.10.2026: коэффициенты с количеством – у пар, отчёт количество не переводит.) Даже при паре «Стол → Бензин»
        // вида «К↔О» объём стола остаётся пустым: пара – не свойство названия.
        Assert.Null(_db.Repo.SavePairFactor(null, Factors.QtyVolume, "Стол", "Бензин", 0.5));

        var report = Report(factors: true);
        Assert.Equal(0d, Cell(report, "Стол", "close_vol") ?? 0d);
        Assert.Equal(2d, Cell(report, "Стол", "close_qty"));
        Assert.Equal(8d, Cell(report, "Бензин", "close_vol"));
        Assert.Equal(6d, Cell(report, "Бензин", "close_mass"));
        Assert.Equal(0d, Cell(report, "Бензин", "close_len") ?? 0d);     // О и Д между собой не переводятся
    }

    [Fact]
    public void в_Стоимость_объёмного_по_цене_за_единицу_объёма()
    {
        Add("Бензин", Measures.Volume, 8);
        SetPrice("Бензин", 50m);

        var report = Report(cost: true);
        Assert.Equal(400d, Cell(report, "Бензин", "close_cost"));
    }

    [Fact]
    public void г_Сохранённый_отчёт_несёт_новые_поля()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new SavedReport { UseVolume = true, UseArea = true });
        var back = System.Text.Json.JsonSerializer.Deserialize<SavedReport>(json)!;
        Assert.True(back.UseVolume);
        Assert.False(back.UseLength);
        Assert.True(back.UseArea);

        var old = System.Text.Json.JsonSerializer.Deserialize<SavedReport>("{\"UseQuantity\":true}")!;
        Assert.False(old.UseVolume);
    }
}
