using System.Data.OleDb;
using System.Globalization;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// «ОСТАТКИ И ОБОРОТЫ» – СТОИМОСТЬ С УЧЁТОМ ИЗНОСА И «АМОРТИЗАЦИЯ» (тест 107, решения пользователя,
/// 01.10.2026). Стоимость объекта под необязательством уменьшается на износ на момент остатка;
/// амортизация = (износ на конец − износ на начало промежутка) × стоимость без износа, только в
/// оборотах (у раздельных – в расходе), по группе – сумма. Объект, зарезервированный внутри
/// промежутка, амортизируется с начала промежутка. Сходится: остаток на начало − амортизация =
/// остаток на конец; амортизации месяцев в сумме – амортизация всего периода.
/// С 09.10.2026 (решение пользователя) поле «Амортизация» – Ов без объектов-субъектов (тест 195); износ здесь проверяется
/// через «Стоимость с учётом износа», доля амортизации – расчётом.
/// </summary>
[Collection("Настройки программы")]
public sealed class BalanceReportAmortTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly bool _wasReserve = UserSettings.Current.ReserveEnabled;
    private readonly bool _wasAutoPrice = UserSettings.Current.AutoPrice;

    public BalanceReportAmortTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        AppClock.UseSystemTime = true;
        UserSettings.Current.ReserveEnabled = true;
        UserSettings.Current.AutoPrice = false;
    }

    public void Dispose()
    {
        UserSettings.Current.ReserveEnabled = _wasReserve;
        UserSettings.Current.AutoPrice = _wasAutoPrice;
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

    private void SetPrice(string name, decimal price, DateTime moment)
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

        _db.Repo.ArchivePrice(name, price, FactorValues.Empty, moment);
    }

    private int Add(string name, DateTime moment, int qty)
    {
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null) }, NoValues, NoValues);
        return _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name).Max(i => i.Id);
    }

    private void DeleteLater(int id, DateTime registered, DateTime term)
        => _db.Repo.DeleteObjectParts(new[] { new MergePartInput(id, true, null, null, null) },
            registered, term, null, NoValues, NoValues);

    private static readonly DateTime From = new(2025, 1, 1);
    private static readonly DateTime To = new(2025, 10, 1);
    private static readonly DateTime Arrival = new(2025, 1, 1);
    private static readonly DateTime Due = new(2026, 1, 1);

    /// <summary>«Станок» 1 шт. по 1000 с 01.01.2025, зарезервирован 01.07.2025 до 01.01.2026; «Гвоздь» свободен.</summary>
    private void Fill()
    {
        var machine = Add("Станок", Arrival, 1);
        SetPrice("Станок", 1000m, Arrival);
        DeleteLater(machine, new DateTime(2025, 7, 1), Due);
        Add("Гвоздь", new DateTime(2025, 2, 1), 5);
        SetPrice("Гвоздь", 10m, Arrival);
    }

    private BalanceReportViewModel Report(bool costWear, bool net = true, bool months = false)
    {
        var rows = new List<CharacteristicKey>();
        if (months)
        {
            rows.Add(new CharacteristicKey(CharacteristicKey.PeriodCategory, "Месяц"));
        }

        rows.Add(new CharacteristicKey("Объект", "Название"));
        return new BalanceReportViewModel(_db.Repo, new Shell(), new Dialog(),
            new BalanceReportParams(new List<int>(), From, To,
                UseQty: false, UseMass: false, UseSum: false,
                UseOpening: true, UseTurnover: true, UseClosing: true,
                TurnoverNet: net, ShowIncome: true, ShowExpense: true,
                rows,
                UseCost: true,
                PriceAtPeriodEnd: true,
                FilterPlanned: CurrentObjectsViewModel.PlannedActual,
                TreeAllExpanded: true,
                UseCostWear: costWear));
    }

    private void Dump(BalanceReportViewModel report)
    {
        foreach (var r in report.Rows)
        {
            _out.WriteLine($"[{r.Label}] " + string.Join(" ", r.Cells.OrderBy(c => c.Key).Select(c => $"{c.Key}={c.Value}")));
        }
    }

    private static decimal Number(IReadOnlyDictionary<string, string> cells, string key)
    {
        var text = cells[key].Replace(" ", string.Empty).Replace(" ", string.Empty);
        return decimal.Parse(text, CultureInfo.CurrentCulture);
    }

    private static decimal Share(DateTime at) => (decimal)((at - Arrival).TotalSeconds / (Due - Arrival).TotalSeconds);

    [Fact]
    public void Стоимость_с_износом_и_амортизация_за_период()
    {
        Fill();

        var report = Report(costWear: true);
        Dump(report);
        var machine = report.Rows.Single(r => r.Label.Trim() == "Станок").Cells;
        var nail = report.Rows.Single(r => r.Label.Trim() == "Гвоздь").Cells;

        var amort = Math.Round(1000m * Share(To), 2);
        // Зарезервирован в июле, а амортизация – с начала периода: весь износ к концу периода.
        Assert.Equal(Math.Round(1000m * (1m - Share(To)), 2), Number(machine, "close_cost"));
        // На начало периода резерва ещё нет – стоимость полная; сходится: начало − амортизация = конец.
        Assert.Equal(1000m, Number(machine, "open_cost"));
        Assert.Equal(Number(machine, "open_cost") - amort, Number(machine, "close_cost"));

        // Свободный – стоимость не уменьшается.
        Assert.Equal(50m, Number(nail, "close_cost"));

        // Без галочки стоимость полная.
        var plain = Report(costWear: false).Rows.Single(r => r.Label.Trim() == "Станок").Cells;
        Assert.Equal(1000m, Number(plain, "close_cost"));
    }

    [Fact]
    public void Поступивший_до_периода_отдаёт_весь_накопленный_износ_при_резервировании()
    {
        // «Пресс» поступил 01.07.2024, зарезервирован 01.07.2025 со сроком 01.07.2026: к 01.10.2025
        // износ 15/24 мес. – весь он в амортизации периода, и остатки по стоимости сходятся.
        var arrival = new DateTime(2024, 7, 1);
        var due = new DateTime(2026, 7, 1);
        var press = Add("Пресс", arrival, 1);
        SetPrice("Пресс", 1000m, arrival);
        DeleteLater(press, new DateTime(2025, 7, 1), due);

        var cells = Report(costWear: true).Rows.Single(r => r.Label.Trim() == "Пресс").Cells;
        var share = (decimal)((To - arrival).TotalSeconds / (due - arrival).TotalSeconds);
        Assert.Equal(1000m, Number(cells, "open_cost"));
        Assert.Equal(Number(cells, "open_cost") - Math.Round(1000m * share, 2), Number(cells, "close_cost"));
    }

    [Fact]
    public void Историческая_цена_не_нашлась_цена_неизвестна()
    {
        // ТЕСТ 276. Решение пользователя (15.10.2026; 01.10–15.10.2026 бралась самая ранняя): цену внесли позже конца периода – на
        // конец периода её не было, стоимость неизвестна («?»).
        Add("Верстак", Arrival, 2);
        SetPrice("Верстак", 300m, new DateTime(2025, 12, 1));
        SetPrice("Верстак", 500m, new DateTime(2026, 2, 1));

        var cells = Report(costWear: false).Rows.Single(r => r.Label.Trim() == "Верстак").Cells;
        Assert.Contains("?", cells["close_cost"]);
    }

    /// <summary>
    /// ТЕСТ 185 (ошибки, найденные 08.10.2026, решение пользователя): после «Выполнить работу» орудие пересоздаётся служебным
    /// «Изменить» (Ов), и а) прежняя его версия теряла резерв – износ/амортизация до перехода пропадали («×»); б) прибавка Ов
    /// служебным шагом не шла в обороты – остаток на конец не сходился с началом и оборотами.
    /// </summary>
    [Fact]
    public void Тест185_прежняя_версия_орудия_и_обороты_Ов()
    {
        try
        {
            Fill();
            var detail = Add("Деталь", new DateTime(2025, 2, 1), 1);
            var machine = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == "Станок" && !i.Planned).Id;
            var at = new DateTime(2025, 10, 1, 12, 0, 0);
            _db.Repo.PerformWork(new WorkDoneInput(_db.Me, new[] { new WorkToolInput(machine, 5d) },
                    new[] { detail }, Array.Empty<WorkPayment>(), new ExchangeSideInput(at, at, null, NoValues, NoValues, NoValues), at),
                new[] { 5d });

            BalanceReportViewModel Build(DateTime to) => new(_db.Repo, new Shell(), new Dialog(),
                new BalanceReportParams(new List<int>(), From, to,
                    UseQty: false, UseMass: false, UseSum: false,
                    UseOpening: true, UseTurnover: true, UseClosing: true,
                    TurnoverNet: false, ShowIncome: true, ShowExpense: true,
                    new List<CharacteristicKey> { new("Объект", "Название") }, UseCost: true, PriceAtPeriodEnd: true,
                    FilterPlanned: CurrentObjectsViewModel.PlannedActual, TreeAllExpanded: true,
                    UseWorkTime: true));

            // а) отчёт по моменту записи работы: станок ещё прежний – стоимость на конец есть, а не «×».
            var before = Build(To);
            Dump(before);
            var row = before.Rows.Single(r => r.Label.Trim() == "Станок");
            Assert.NotEqual("×", row.Cells["close_cost"]);

            // б) после записи: Труд орудия на конец (минус 5) = начало + приход − расход.
            var after = Build(new DateTime(2025, 10, 2));
            Dump(after);
            var r2 = after.Rows.Single(r => r.Label.Trim() == "Станок");
            Assert.Equal(-5m, Number(r2.Cells, "close_work"));
            Assert.Equal(Number(r2.Cells, "close_work"),
                Number(r2.Cells, "open_work") + Number(r2.Cells, "turnin_work") - Number(r2.Cells, "turnout_work"));
        }
        finally
        {
        }
    }
}
