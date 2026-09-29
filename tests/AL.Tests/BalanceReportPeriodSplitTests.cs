using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// «ОСТАТКИ И ОБОРОТЫ» — РАЗБИВКА ПО ПЕРИОДАМ (тесты пользователя № 55–56, 17.09.2026).
/// № 55: штучные, весовые и денежные объекты добавляются в течение года — каждый месяц, кроме двух.
///       Отчёт за год по К, М и Н с разбивкой по месяцам сверяется с отчётами БЕЗ разбивки, у которых
///       концом периода стоит окончание каждого месяца.
/// № 56: то же за месяц — с разбивкой по дням и концом периода в окончание каждого дня.
///
/// Что значит «совпадают». Начало у отчёта без разбивки — начало всего периода (меняется только
/// конец), поэтому:
/// • остаток на конец промежутка разбивки = остаток на конец отчёта, оканчивающегося тем же моментом;
/// • остаток на начало первого промежутка = остаток на начало любого такого отчёта;
/// • обороты отчёта, оканчивающегося концом N-го промежутка, = сумма оборотов первых N промежутков.
/// </summary>
public sealed class BalanceReportPeriodSplitTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;

    public BalanceReportPeriodSplitTests(ITestOutputHelper output)
    {
        _db = new TestBase();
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

    /// <summary>«Добавить» фактический объект: регистрация и операция в один момент.</summary>
    private void Add(string name, DateTime moment, int qty = 0, double? mass = null, decimal? sum = null)
        => _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, mass, sum) }, NoValues, NoValues);

    private static readonly string[] Names = { "Болт", "Песок", "Рубль" };
    private static readonly string[] Fields = { "qty", "mass", "sum" };

    /// <summary>
    /// Штучный «Болт», весовой «Песок» и денежный «Рубль» — в каждом промежутке, кроме пропущенных;
    /// величины разные от промежутка к промежутку. Первый «Рубль» и первый «Болт» — ещё до начала
    /// периода: остаток на начало не нулевой.
    /// </summary>
    private void Fill(IReadOnlyList<DateTime> starts, ISet<int> skipped, DateTime beforePeriod)
    {
        Add("Болт", beforePeriod, qty: 7);
        Add("Рубль", beforePeriod, sum: 1000m);

        for (var i = 0; i < starts.Count; i++)
        {
            if (skipped.Contains(i))
            {
                continue;
            }

            var at = starts[i].AddHours(10);
            Add("Болт", at, qty: i + 1);
            Add("Песок", at.AddMinutes(1), mass: 0.5d * (i + 1));
            Add("Рубль", at.AddMinutes(2), sum: 10m * (i + 1));
        }
    }

    private BalanceReportViewModel Report(DateTime from, DateTime to, string? period)
    {
        var hierarchy = new List<CharacteristicKey>();
        if (period is not null)
        {
            hierarchy.Add(new CharacteristicKey(CharacteristicKey.PeriodCategory, period));
        }

        hierarchy.Add(new CharacteristicKey("Объект", "Название"));

        return new BalanceReportViewModel(_db.Repo, new Shell(), new Dialog(),
            new BalanceReportParams(new List<int>(), from, to,
                UseQty: true, UseMass: true, UseSum: true,
                UseOpening: true, UseTurnover: true, UseClosing: true,
                TurnoverNet: true, ShowIncome: true, ShowExpense: true,
                hierarchy,
                FilterPlanned: CurrentObjectsViewModel.PlannedActual,
                ExpandRows: true));
    }

    private static double Number(IReadOnlyDictionary<string, string> cells, string key)
    {
        var text = cells.TryGetValue(key, out var v) ? v.Trim() : string.Empty;
        text = text.Replace(" ", string.Empty).Replace(" ", string.Empty);
        return text.Length == 0 || text == "×" ? 0d : double.Parse(text, CultureInfo.CurrentCulture);
    }

    private void Dump(string title, BalanceReportViewModel report)
    {
        _out.WriteLine(title);
        foreach (var r in report.Rows)
        {
            _out.WriteLine($"  [{r.Label}] " + string.Join(" ", r.Cells.OrderBy(c => c.Key).Select(c => $"{c.Key}={c.Value}")));
        }
    }

    /// <summary>Значения (остаток на начало, обороты, остаток на конец) по названию и полю.</summary>
    private sealed record Figures(double Open, double Turn, double Close);

    /// <summary>
    /// Строки развёрнутого отчёта с разбивкой: строка промежутка, под ней — строки названий.
    /// Ключ — (подпись промежутка, название).
    /// </summary>
    private static Dictionary<(string Period, string Name, string Field), Figures> ReadSplit(
        BalanceReportViewModel report, IReadOnlyCollection<string> periodLabels)
    {
        var map = new Dictionary<(string, string, string), Figures>();
        string? period = null;
        foreach (var r in report.Rows)
        {
            var label = r.Label.Trim();   // вложенные строки развёрнутого отчёта — с отступом
            if (periodLabels.Contains(label))
            {
                period = label;
                continue;
            }

            if (period is null || !Names.Contains(label))
            {
                continue;
            }

            foreach (var f in Fields)
            {
                map[(period, label, f)] = new Figures(
                    Number(r.Cells, $"open_{f}"), Number(r.Cells, $"turn_{f}"), Number(r.Cells, $"close_{f}"));
            }
        }

        return map;
    }

    private static Dictionary<(string Name, string Field), Figures> ReadPlain(BalanceReportViewModel report)
    {
        var map = new Dictionary<(string, string), Figures>();
        foreach (var r in report.Rows.Where(r => Names.Contains(r.Label.Trim())))
        {
            foreach (var f in Fields)
            {
                map[(r.Label.Trim(), f)] = new Figures(
                    Number(r.Cells, $"open_{f}"), Number(r.Cells, $"turn_{f}"), Number(r.Cells, $"close_{f}"));
            }
        }

        return map;
    }

    /// <summary>Общая сверка: промежутки [starts[i], starts[i+1]) внутри [from, to].</summary>
    private void Check(string period, IReadOnlyList<DateTime> starts, DateTime to)
    {
        var from = starts[0];
        var labels = starts.Select(s => CharacteristicKey.PeriodLabel(period, s)).ToList();

        var splitReport = Report(from, to, period);
        Dump($"С разбивкой «{period}»:", splitReport);
        var split = ReadSplit(splitReport, labels);

        var mismatches = new List<string>();
        var turnSoFar = Names.SelectMany(n => Fields.Select(f => (n, f))).ToDictionary(k => k, _ => 0d);

        for (var i = 0; i < starts.Count; i++)
        {
            var end = i + 1 < starts.Count ? starts[i + 1].AddTicks(-TimeSpan.TicksPerSecond) : to;
            var plainReport = Report(from, end, null);
            Dump($"Без разбивки, конец {end:dd-MM-yyyy HH:mm:ss}:", plainReport);
            var plain = ReadPlain(plainReport);

            foreach (var n in Names)
            {
                foreach (var f in Fields)
                {
                    var s = split.TryGetValue((labels[i], n, f), out var sv) ? sv : new Figures(double.NaN, double.NaN, double.NaN);
                    var p = plain.TryGetValue((n, f), out var pv) ? pv : new Figures(0d, 0d, 0d);
                    turnSoFar[(n, f)] += double.IsNaN(s.Turn) ? 0d : s.Turn;

                    void Compare(string what, double expected, double actual)
                    {
                        if (double.IsNaN(expected) || Math.Abs(expected - actual) > 1e-6)
                        {
                            mismatches.Add($"{labels[i]} «{n}» {f} {what}: с разбивкой {expected}, без разбивки {actual}");
                        }
                    }

                    Compare("остаток на конец", s.Close, p.Close);
                    Compare("обороты нарастающим итогом", turnSoFar[(n, f)], p.Turn);
                    if (i == 0)
                    {
                        Compare("остаток на начало", s.Open, p.Open);
                    }
                }
            }
        }

        foreach (var m in mismatches)
        {
            _out.WriteLine("РАСХОЖДЕНИЕ: " + m);
        }

        Assert.Empty(mismatches);
    }

    // ================= Тест 55: год по месяцам =================

    [Fact]
    public void Тест55_год_по_месяцам_совпадает_с_отчётами_на_конец_каждого_месяца()
    {
        var starts = Enumerable.Range(1, 12).Select(m => new DateTime(2025, m, 1)).ToList();
        Fill(starts, skipped: new HashSet<int> { 3, 8 }, beforePeriod: new DateTime(2024, 12, 20, 9, 0, 0));   // апрель и сентябрь пусты

        Check("Месяц", starts, new DateTime(2025, 12, 31, 23, 59, 59));
    }

    // ================= Тест 56: месяц по дням =================

    [Fact]
    public void Тест56_месяц_по_дням_совпадает_с_отчётами_на_конец_каждого_дня()
    {
        var starts = Enumerable.Range(1, 30).Select(d => new DateTime(2025, 6, d)).ToList();
        Fill(starts, skipped: new HashSet<int> { 6, 19 }, beforePeriod: new DateTime(2025, 5, 28, 9, 0, 0));   // 7-е и 20-е пусты

        Check("День", starts, new DateTime(2025, 6, 30, 23, 59, 59));
    }
}
