using System.Globalization;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// «ОСТАТКИ И ОБОРОТЫ» – ЧИСЛОВОЕ ПОЛЕ «ИЗНОС» (тест 105, решения пользователя, 01.10.2026).
/// Износ считается у фактических объектов, зарезервированных необязательством (будущее «Удалить»),
/// на момент остатка: P1 / (P1 + P2), P1 – от поступления партии до момента, P2 – от момента до
/// срока необязательства; срок прошёл – 100 %. Куча – среднее по партиям с тильдой, если
/// значения разные; одна партия – точное число. Обороты, свободные объекты и остаток до
/// резервирования – крестик.
/// </summary>
[Collection("Настройки программы")]
public sealed class BalanceReportWearTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly bool _wasReserve = UserSettings.Current.ReserveEnabled;

    public BalanceReportWearTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        AppClock.UseSystemTime = true;
        UserSettings.Current.ReserveEnabled = true;
    }

    public void Dispose()
    {
        UserSettings.Current.ReserveEnabled = _wasReserve;
        _db.Dispose();
    }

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

    /// <summary>Плановое «Удалить» целиком: необязательство со сроком <paramref name="term"/> резервирует вещь.</summary>
    private void DeleteLater(int id, DateTime registered, DateTime term)
        => _db.Repo.DeleteObjectParts(new[] { new MergePartInput(id, true, null, null, null) },
            registered, term, null, NoValues, NoValues);

    private static readonly DateTime From = new(2025, 1, 1);
    private static readonly DateTime To = new(2025, 10, 1);

    private BalanceReportViewModel Report(bool wear = true)
        => new(_db.Repo, new Shell(), new Dialog(),
            new BalanceReportParams(new List<int>(), From, To,
                UseQty: true, UseMass: false, UseSum: false,
                UseOpening: true, UseTurnover: true, UseClosing: true,
                TurnoverNet: false, ShowIncome: true, ShowExpense: true,
                new List<CharacteristicKey> { new("Объект", "Название") },
                FilterPlanned: CurrentObjectsViewModel.PlannedActual,
                TreeAllExpanded: true,
                UseWear: wear));

    private static double Share(DateTime arrival, DateTime due, DateTime at)
        => (at - arrival).TotalSeconds / (due - arrival).TotalSeconds;

    private static string Percent(double share, bool approx)
        => (approx ? "~ " : string.Empty)
           + Math.Round((decimal)share * 100m, 1, MidpointRounding.AwayFromZero).ToString("0.0", CultureInfo.CurrentCulture)
           + " %";

    [Fact]
    public void Износ_по_партиям_со_сроком_необязательства()
    {
        // «Кирпич»: куча из двух партий (6 шт. в январе, 4 шт. в июле), зарезервирована целиком
        // со сроком 01.01.2026 – среднее по партиям, значения разные – с тильдой.
        Add("Кирпич", new DateTime(2025, 1, 1), 6);
        var bricks = Add("Кирпич", new DateTime(2025, 7, 1), 4);
        var brickDue = new DateTime(2026, 1, 1);
        DeleteLater(bricks, new DateTime(2025, 7, 2), brickDue);

        // «Доска»: одна партия – точное число без тильды.
        var board = Add("Доска", new DateTime(2025, 4, 1), 2);
        var boardDue = new DateTime(2025, 12, 1);
        DeleteLater(board, new DateTime(2025, 4, 2), boardDue);

        // «Плита»: срок прошёл до момента отчёта – 100 %.
        var plate = Add("Плита", new DateTime(2025, 2, 1), 1);
        DeleteLater(plate, new DateTime(2025, 2, 2), new DateTime(2025, 9, 1));

        // «Гвоздь»: свободен – крестик.
        Add("Гвоздь", new DateTime(2025, 3, 1), 5);

        var report = Report();
        foreach (var r in report.Rows)
        {
            _out.WriteLine($"[{r.Label}] " + string.Join(" ", r.Cells.OrderBy(c => c.Key).Select(c => $"{c.Key}={c.Value}")));
        }

        var cells = report.Rows.ToDictionary(r => r.Label.Trim(), r => r.Cells);

        var brickShare = (6 * Share(new DateTime(2025, 1, 1), brickDue, To)
                          + 4 * Share(new DateTime(2025, 7, 1), brickDue, To)) / 10;
        Assert.Equal(Percent(brickShare, approx: true), cells["Кирпич"]["close_wear"]);
        Assert.Equal(Percent(Share(new DateTime(2025, 4, 1), boardDue, To), approx: false), cells["Доска"]["close_wear"]);
        Assert.Equal(Percent(1d, approx: false), cells["Плита"]["close_wear"]);
        Assert.Equal("×", cells["Гвоздь"]["close_wear"]);

        // На начало периода резерва ещё нет – крестик. ОБОРОТ – ПРИРОСТ ПРОЦЕНТА (решение пользователя, 11.10.2026; прежде крестик):
        // на начало износа не было (ноль) – в приходе весь износ на конец, в расходе ноль; свободный – крестик.
        Assert.Equal("×", cells["Кирпич"]["open_wear"]);
        Assert.Equal(Percent(brickShare, approx: true), cells["Кирпич"]["turnin_wear"]);
        Assert.Equal(Percent(0d, approx: true), cells["Кирпич"]["turnout_wear"]);
        Assert.Equal(Percent(Share(new DateTime(2025, 4, 1), boardDue, To), approx: false), cells["Доска"]["turnin_wear"]);
        Assert.Equal("×", cells["Гвоздь"]["turnin_wear"]);

        // Без галочки столбца нет.
        Assert.DoesNotContain(Report(wear: false).Columns, c => c.Key.EndsWith("_wear", StringComparison.Ordinal));
    }

    [Fact]
    public void Среднее_по_группе_с_весом_количества_и_без_тильды_при_совпадении()
    {
        var at = new DateTime(2025, 6, 1);
        var due = new DateTime(2025, 12, 1);
        var early = new DateTime(2025, 1, 1);
        var late = new DateTime(2025, 5, 1);

        // Совпавшие значения – без тильды.
        var same = WearRule.Average(new[]
        {
            new WearInfo(due, 3m, new[] { (early, 3m) }),
            new WearInfo(due, 1m, new[] { (early, 5m) })
        }, at);
        Assert.Equal((Math.Round((decimal)Share(early, due, at) * 100m, 1, MidpointRounding.AwayFromZero), false), same);

        // Штучный весит количеством (3), весовой – единицей: (3·a + 1·b) / 4, с тильдой.
        var mixed = WearRule.Average(new[]
        {
            new WearInfo(due, 3m, new[] { (early, 3m) }),
            new WearInfo(due, 1m, new[] { (late, 250m) })
        }, at);
        var expected = (3 * Share(early, due, at) + Share(late, due, at)) / 4;
        Assert.Equal((Math.Round((decimal)expected * 100m, 1, MidpointRounding.AwayFromZero), true), mixed);

        // Срок прошёл – 100 %; объектов нет – null (крестик).
        Assert.Equal((100m, false), WearRule.Average(new[] { new WearInfo(at.AddDays(-1), 1m, new[] { (early, 1m) }) }, at));
        Assert.Null(WearRule.Average(Array.Empty<WearInfo>(), at));
    }

    /// <summary>
    /// ТЕСТ 225 (решение пользователя, 11.10.2026): оборот износа – прирост процента за период: износ на конец минус износ на начало.
    /// </summary>
    [Fact]
    public void Тест225_оборот_износа_прирост_процента()
    {
        var board = Add("Доска", new DateTime(2025, 4, 1), 2);
        var due = new DateTime(2025, 12, 1);
        DeleteLater(board, new DateTime(2025, 4, 2), due);

        var from = new DateTime(2025, 6, 1);
        var report = new BalanceReportViewModel(_db.Repo, new Shell(), new Dialog(),
            new BalanceReportParams(new List<int>(), from, To,
                UseQty: true, UseMass: false, UseSum: false,
                UseOpening: true, UseTurnover: true, UseClosing: true,
                TurnoverNet: true, ShowIncome: true, ShowExpense: true,
                new List<CharacteristicKey> { new("Объект", "Название") },
                FilterPlanned: CurrentObjectsViewModel.PlannedActual,
                TreeAllExpanded: true,
                UseWear: true));
        var cells = report.Rows.Single(r => r.Label.Trim() == "Доска").Cells;
        var start = Math.Round((decimal)Share(new DateTime(2025, 4, 1), due, from) * 100m, 1, MidpointRounding.AwayFromZero);
        var end = Math.Round((decimal)Share(new DateTime(2025, 4, 1), due, To) * 100m, 1, MidpointRounding.AwayFromZero);
        Assert.Equal(Percent(Share(new DateTime(2025, 4, 1), due, from), false), cells["open_wear"]);
        var turn = decimal.Parse(cells["turn_wear"].Replace(" %", string.Empty), CultureInfo.CurrentCulture);
        Assert.InRange(turn, end - start - 0.1m, end - start + 0.1m);
    }
}
