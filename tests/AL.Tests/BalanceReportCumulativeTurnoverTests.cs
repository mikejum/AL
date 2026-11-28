using System.Globalization;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// «ОСТАТКИ И ОБОРОТЫ» — ОБОРОТЫ НАРАСТАЮЩИМ ИТОГОМ (тест 71, решение пользователя, 21.09.2026).
/// С галочкой «Считать обороты нарастающим итогом» оборот промежутка считается с начала отчётного
/// периода по конец промежутка: в январе – за январь, в феврале – за январь и февраль. Значит,
/// оборот N-го месяца = оборот отчёта без разбивки с тем же началом и концом в конце N-го месяца.
/// Остатки галочка не трогает. Проверяются промежутки в строках и в заголовке (перекрёстный отчёт),
/// и строка без движений в промежутке, живущая одним прежним оборотом («не показывать нулевые»).
/// </summary>
public sealed class BalanceReportCumulativeTurnoverTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;

    public BalanceReportCumulativeTurnoverTests(ITestOutputHelper output)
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

    private int Add(string name, DateTime moment, int qty)
    {
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null) }, NoValues, NoValues);
        return _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name).Max(i => i.Id);
    }

    private void Delete(int id, DateTime moment, int? qty = null)
        => _db.Repo.DeleteObjectParts(new[] { new MergePartInput(id, qty is null, qty, null, null) },
            moment, moment, null, NoValues, NoValues);

    private static readonly string[] Names = { "Болт", "Гайка" };
    private static readonly DateTime From = new(2025, 1, 1);
    private static readonly DateTime To = new(2025, 6, 30, 23, 59, 59);
    private static readonly List<DateTime> Months = Enumerable.Range(1, 6).Select(m => new DateTime(2025, m, 1)).ToList();

    /// <summary>
    /// «Болт»: 7 шт. ещё до периода (в нарастающий оборот не входят), затем приход в январе, марте,
    /// апреле и мае, в апреле же 2 шт. списаны. «Гайка»: пришла и целиком выбыла в феврале – дальше ни движений,
    /// ни остатка, а нарастающий оборот (+4 / −4) есть в каждом следующем месяце.
    /// </summary>
    private void Fill()
    {
        Add("Болт", new DateTime(2024, 12, 20, 9, 0, 0), 7);
        Add("Болт", new DateTime(2025, 1, 10, 10, 0, 0), 5);
        Add("Болт", new DateTime(2025, 3, 10, 10, 0, 0), 3);
        var bolts = Add("Болт", new DateTime(2025, 4, 5, 10, 0, 0), 2);   // авто-соединение: одна куча
        Delete(bolts, new DateTime(2025, 4, 15, 10, 0, 0), qty: 2);
        Add("Болт", new DateTime(2025, 5, 10, 10, 0, 0), 1);

        var nut = Add("Гайка", new DateTime(2025, 2, 10, 10, 0, 0), 4);
        Delete(nut, new DateTime(2025, 2, 20, 10, 0, 0));
    }

    private BalanceReportViewModel Report(DateTime to, bool cumulative, bool periodRows, bool periodColumns,
        bool hideZero)
    {
        var rows = new List<CharacteristicKey>();
        if (periodRows)
        {
            rows.Add(new CharacteristicKey(CharacteristicKey.PeriodCategory, "Месяц"));
        }

        rows.Add(new CharacteristicKey("Объект", "Название"));

        return new BalanceReportViewModel(_db.Repo, new Shell(), new Dialog(),
            new BalanceReportParams(new List<int>(), From, to,
                UseQty: true, UseMass: false, UseSum: false,
                UseOpening: true, UseTurnover: true, UseClosing: true,
                TurnoverNet: false, ShowIncome: true, ShowExpense: true,
                rows,
                HideZeroRows: hideZero,
                FilterPlanned: CurrentObjectsViewModel.PlannedActual,
                TreeAllExpanded: true,
                ColumnHierarchy: periodColumns
                    ? new List<CharacteristicKey> { new(CharacteristicKey.PeriodCategory, "Месяц") }
                    : null,
                TurnoverCumulative: cumulative));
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

    private sealed record Figures(double Open, double In, double Out, double Close);

    private static Figures Read(IReadOnlyDictionary<string, string> cells, string prefix = "")
        => new(Number(cells, $"{prefix}open_qty"), Number(cells, $"{prefix}turnin_qty"),
            Number(cells, $"{prefix}turnout_qty"), Number(cells, $"{prefix}close_qty"));

    /// <summary>Промежутки в строках: (подпись месяца, название) → числа.</summary>
    private static Dictionary<(string Month, string Name), Figures> ReadRows(BalanceReportViewModel report)
    {
        var labels = Months.Select(m => CharacteristicKey.PeriodLabel("Месяц", m)).ToHashSet();
        var map = new Dictionary<(string, string), Figures>();
        string? month = null;
        foreach (var r in report.Rows)
        {
            var label = r.Label.Trim();
            if (labels.Contains(label))
            {
                month = label;
            }
            else if (month is not null && Names.Contains(label))
            {
                map[(month, label)] = Read(r.Cells);
            }
        }

        return map;
    }

    /// <summary>Промежутки в заголовке: (подпись месяца, название) → числа по префиксу группы столбцов.</summary>
    private static Dictionary<(string Month, string Name), Figures> ReadCross(BalanceReportViewModel report)
    {
        var prefixes = report.Columns
            .Where(c => !string.IsNullOrEmpty(c.ComboLine) && c.Key.StartsWith("x", StringComparison.Ordinal))
            .GroupBy(c => c.ComboLine.Trim())
            .ToDictionary(g => g.Key, g => g.First().Key[..(g.First().Key.IndexOf('_') + 1)]);
        var map = new Dictionary<(string, string), Figures>();
        foreach (var r in report.Rows.Where(r => Names.Contains(r.Label.Trim())))
        {
            foreach (var (month, prefix) in prefixes)
            {
                map[(month, r.Label.Trim())] = Read(r.Cells, prefix);
            }
        }

        return map;
    }

    /// <summary>Отчёт без разбивки с концом в конце месяца: (название) → числа.</summary>
    private Dictionary<string, Figures> Plain(DateTime end)
        => Report(end, cumulative: false, periodRows: false, periodColumns: false, hideZero: false).Rows
            .Where(r => Names.Contains(r.Label.Trim()))
            .ToDictionary(r => r.Label.Trim(), r => Read(r.Cells));

    private static DateTime EndOf(int i) => i + 1 < Months.Count ? Months[i + 1].AddSeconds(-1) : To;

    /// <summary>Общая сверка: нарастающий оборот = оборот отчёта без разбивки, остатки = отчёт без галочки.</summary>
    private void Check(Dictionary<(string Month, string Name), Figures> cumulative,
        Dictionary<(string Month, string Name), Figures> ordinary, bool everyMonth)
    {
        var mismatches = new List<string>();
        for (var i = 0; i < Months.Count; i++)
        {
            var label = CharacteristicKey.PeriodLabel("Месяц", Months[i]);
            var plain = Plain(EndOf(i));
            foreach (var n in Names)
            {
                var p = plain.TryGetValue(n, out var pv) ? pv : new Figures(0, 0, 0, 0);
                if (!cumulative.TryGetValue((label, n), out var c))
                {
                    // Без движений в промежутке столбца перекрёстного отчёта может не быть вовсе.
                    if (everyMonth && (p.In != 0 || p.Out != 0))
                    {
                        mismatches.Add($"{label} «{n}»: строки нет, а оборот +{p.In} / −{p.Out}");
                    }

                    continue;
                }

                if (c.In != p.In || c.Out != p.Out)
                {
                    mismatches.Add($"{label} «{n}»: нарастающий оборот +{c.In} / −{c.Out}, ожидался +{p.In} / −{p.Out}");
                }

                var o = ordinary.TryGetValue((label, n), out var ov) ? ov : new Figures(0, 0, 0, 0);
                if (c.Open != o.Open || c.Close != o.Close)
                {
                    mismatches.Add($"{label} «{n}»: остатки {c.Open}/{c.Close}, без галочки {o.Open}/{o.Close}");
                }
            }
        }

        foreach (var m in mismatches)
        {
            _out.WriteLine("РАСХОЖДЕНИЕ: " + m);
        }

        Assert.Empty(mismatches);
    }

    [Fact]
    public void Тест71_промежутки_в_строках_обороты_с_начала_периода()
    {
        Fill();

        var cumulative = Report(To, cumulative: true, periodRows: true, periodColumns: false, hideZero: true);
        var ordinary = Report(To, cumulative: false, periodRows: true, periodColumns: false, hideZero: false);
        Dump("Нарастающим итогом:", cumulative);
        Dump("Обычный:", ordinary);

        var cum = ReadRows(cumulative);
        Check(cum, ReadRows(ordinary), everyMonth: true);

        // «Гайка» в июне: ни движений, ни остатка – а строка есть, с февральским оборотом.
        var june = CharacteristicKey.PeriodLabel("Месяц", Months[5]);
        Assert.Equal(new Figures(0, 4, 4, 0), cum[(june, "Гайка")]);

        // Без галочки июньская «Гайка» пуста и «не показывать нулевые» её убирает.
        var ordinaryHidden = ReadRows(Report(To, cumulative: false, periodRows: true, periodColumns: false, hideZero: true));
        Assert.False(ordinaryHidden.ContainsKey((june, "Гайка")));
    }

    [Fact]
    public void Тест71_промежутки_в_заголовке_обороты_с_начала_периода()
    {
        Fill();

        var cumulative = Report(To, cumulative: true, periodRows: false, periodColumns: true, hideZero: false);
        var ordinary = Report(To, cumulative: false, periodRows: false, periodColumns: true, hideZero: false);
        Dump("Нарастающим итогом:", cumulative);

        var cum = ReadCross(cumulative);
        Check(cum, ReadCross(ordinary), everyMonth: false);

        // Столбцы месяцев с движениями найдены по подписям – сверка шла не вхолостую. Май: «Гайка»
        // в мае не двигалась, а в столбце мая у неё февральский оборот.
        var may = CharacteristicKey.PeriodLabel("Месяц", Months[4]);
        Assert.Equal(new Figures(0, 4, 4, 0), cum[(may, "Гайка")]);
        Assert.Equal(11d, cum[(may, "Болт")].In);   // 5 + 3 + 2 + 1, без 7 шт. до периода
        Assert.Equal(2d, cum[(may, "Болт")].Out);
    }

    [Fact]
    public void Тест71_без_промежутков_галочка_ни_на_что_не_влияет()
        => UiThread.Run(() =>
        {
            Fill();

            var with = Report(To, cumulative: true, periodRows: false, periodColumns: false, hideZero: false);
            var without = Report(To, cumulative: false, periodRows: false, periodColumns: false, hideZero: false);
            foreach (var n in Names)
            {
                Assert.Equal(Read(without.Rows.Single(r => r.Label.Trim() == n).Cells),
                    Read(with.Rows.Single(r => r.Label.Trim() == n).Cells));
            }
        });
}
